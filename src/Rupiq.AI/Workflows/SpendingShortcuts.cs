using System.Globalization;
using System.Text.RegularExpressions;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

// Leave ambiguous or complex questions to the agent instead of guessing a total.
internal static class SpendingShortcuts
{
    private sealed record Query(string View, string Category = "", string Merchant = "", int Limit = 10);
    private static readonly string[] Months = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[..12];
    private static readonly Regex Period = new(
        @"(?:^| )(?:in |for )?(this month|last month|" + string.Join("|", Months) + @")(?: ([0-9]{4}))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static async Task<string?> Answer(ChatRequest request, SpendingTools tools, CancellationToken ct)
    {
        var text = Normalize(request.Question);
        if (text is "hello" or "hi" or "hey")
        {
            return tools.Style is { } style ? tools.Say(style.Greeting) :
                "Hi! Ask me about your spending or send a receipt to review.";
        }

        if (tools.HasReceipt && text is "show receipt" or "show this receipt" or "what is on this receipt")
        {
            return tools.ReceiptDetails();
        }

        var today = tools.Today;
        var month = new DateOnly(today.Year, today.Month, 1);
        var period = Period.Match(text);
        if (period.Success)
        {
            var name = period.Groups[1].Value;
            if (name == "last month")
            {
                month = month.AddMonths(-1);
            }
            else if (name != "this month")
            {
                var number = Array.FindIndex(Months, m => m.Equals(name, StringComparison.OrdinalIgnoreCase)) + 1;
                var year = period.Groups[2].Success ? int.Parse(period.Groups[2].Value, CultureInfo.InvariantCulture)
                    : today.Year - (number > today.Month ? 1 : 0);
                if (year is < 1 or > 9998)
                {
                    return SpendingTools.Clarify;
                }

                month = new DateOnly(year, number, 1);
            }
            text = text[..period.Index];
        }

        Query? query;
        if (period.Success && IsFollowUp(text))
        {
            // Skip chained period-only follow-ups, but never replace an unknown
            // prior filter (e.g. an agent query for a merchant) with an overall total.
            query = new Query("total");
            foreach (var turn in request.History.Reverse())
            {
                var prior = Normalize(turn.Question);
                var suffix = Period.Match(prior);
                if (suffix.Success)
                {
                    prior = prior[..suffix.Index];
                }

                if (suffix.Success && IsFollowUp(prior))
                {
                    continue;
                }

                query = Parse(prior);
                break;
            }
        }
        else
        {
            query = Parse(text);
        }

        if (query is null)
        {
            return null;
        }

        return await tools.Report(query.View, month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            month.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            query.Category, query.Merchant, query.Limit, ct);
    }

    private static bool IsFollowUp(string text) => text is "" or "and" or "what about" or "how about";

    private static Query? Parse(string text)
    {
        const string categoryPrefix = "how much did i spend on ";
        const string merchantPrefix = "how much did i spend at ";
        if (text.StartsWith(categoryPrefix, StringComparison.Ordinal))
        {
            var category = text[categoryPrefix.Length..];
            if (category is "groceries" or "dining" or "bills" or "shopping" or "travel")
            {
                return new("total", CultureInfo.InvariantCulture.TextInfo.ToTitleCase(category));
            }
        }
        if (text.StartsWith(merchantPrefix, StringComparison.Ordinal)
            && Regex.IsMatch(text[merchantPrefix.Length..], @"^[\p{L}0-9&.'-]{1,60}$"))
        {
            return new("total", Merchant: text[merchantPrefix.Length..]);
        }

        return text switch
        {
            "how much did i spend" or "total spending" => new("total"),
            "where did my money go" or "show categories" or "top category" => new("categories"),
            "biggest purchase" or "what was my biggest purchase" or "largest purchase" => new("largest", Limit: 1),
            _ => null
        };
    }

    private static string Normalize(string text) => text.Trim().ToLowerInvariant().TrimEnd('?', '.', ' ');
}
