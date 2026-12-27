using Microsoft.Extensions.AI;
using Rupiq.Contracts;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rupiq.AI.Workflows;

public sealed class ExpenseDrafts(HttpClient client)
{
    private sealed record Entry(string Merchant, string Category, decimal Rupees);

    internal static long[] Amounts(string input)
    {
        var text = InboxText.NormalizeDigits(input);
        if (Regex.IsMatch(text, @"[−+%-]|[.][0-9]+[.]\d|(?<!\d)\.\d"))
        {
            throw new InvalidDataException();
        }
        var matches = Regex.Matches(text, @"\d+(?:[.,]\d+)*");
        if (matches.Count is < 1 or > 8)
        {
            throw new InvalidDataException();
        }
        return matches.Select(m =>
        {
            if (!Regex.IsMatch(m.Value, @"^(?:\d+|\d{1,3}(?:,\d{2})*,\d{3}|\d{1,3}(?:,\d{3})+)(?:\.\d{1,2})?$") ||
                !decimal.TryParse(m.Value.Replace(",", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rupees) ||
                !Inr.TryToPaise(rupees, out var minor))
            {
                throw new InvalidDataException();
            }
            return minor;
        }).ToArray();
    }

    // Saaras can alternate between an explicit and implicit final Odia halant.
    // Keep medial marks and require a unique match even after normalization.
    private static string CorrectionKey(string text) =>
        Regex.Replace(text.Normalize(), @"(?<=[\u0B15-\u0B39])\u0B4D(?![\p{L}\p{M}])", "");

    public async Task<CreateExpense[]> Parse(ExpenseCommand command, string[] categories, DateOnly today, CancellationToken ct)
    {
        var amounts = Amounts(command.Text);
        if (!new LanguageService(client).Enabled)
        {
            throw new InvalidDataException();
        }
        // Corrections never go back through a model. Require one exact, unique label and one amount.
        if (command.Pending.Length > 0)
        {
            var correction = CorrectionKey(command.Text);
            var matches = command.Pending.Where(x => Regex.IsMatch(correction,
                @"(?<![\p{L}\p{M}\p{N}])" + Regex.Escape(CorrectionKey(x.Merchant)) + @"(?![\p{L}\p{M}\p{N}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray();
            if (matches.Length != 1 || amounts.Length != 1 ||
                command.Pending.Any(x => x.SpentOn != today || !categories.Contains(x.Category) || x.MatchId != null))
            {
                throw new InvalidDataException();
            }
            return command.Pending.Select(x => ReferenceEquals(matches[0], x) ? x with { AmountMinor = amounts[0] } : x).ToArray();
        }
        using var router = new SarvamToolClient(client, "sarvam-105b");
        var options = new ChatOptions
        {
            Tools = [AIFunctionFactory.Create((string entries) => entries, "preview_expenses",
                "entries is a JSON array encoded as a string. Each object has Merchant, Category, Rupees (number).")]
        };
        var result = await router.GetResponseAsync([
            new(ChatRole.System, $"""
                Draft only today's actual INR expenses dictated in any Indian language. Keep merchant or item labels verbatim.
                Choose Category exactly from {JsonSerializer.Serialize(categories)}. Use numeric rupees.
                Keep input order. Classify each purchase independently. Travel includes fuel and transport. Dining includes prepared food and drinks.
                For other dates, ambiguity, unrelated, cancelled or hypothetical requests return [].
                """),
            new(ChatRole.User, command.Text)], options, ct);
        var call = result.Messages.Single().Contents.OfType<FunctionCallContent>().Single();
        var rows = JsonSerializer.Deserialize<Entry[]>(call.Arguments!["entries"]!.ToString()!, JsonSerializerOptions.Web);
        if (rows is not { Length: >= 1 and <= 8 } || rows.Length != amounts.Length)
        {
            throw new InvalidDataException();
        }
        var source = command.Text.Normalize();
        var nextLabel = 0;
        var output = new List<CreateExpense>();
        foreach (var row in rows)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Merchant) || !categories.Contains(row.Category) ||
                !Inr.TryToPaise(row.Rupees, out var minor))
            {
                throw new InvalidDataException();
            }
            var label = row.Merchant.Normalize();
            var position = source.IndexOf(label, nextLabel, StringComparison.OrdinalIgnoreCase);
            if (amounts[output.Count] != minor || position < 0)
            {
                throw new InvalidDataException();
            }
            nextLabel = position + label.Length;
            var item = new CreateExpense(row.Merchant, row.Category, minor, today);
            output.Add(item.IsValid(today) ? item : throw new InvalidDataException());
        }
        return output.ToArray();
    }
}
