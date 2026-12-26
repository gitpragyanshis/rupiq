using System.Globalization;
using System.Text;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

public record Purchase(CreateExpense Expense, string Reference, ReceiptLine[]? Items = null);

// Only parse the simulated bank's statement format and our labelled paid receipts.
// Unrecognised layouts are never interpreted as purchases.
public static class InboxText
{
    public const string Statement = "Date | Description | Type | INR | UTR";
    // Explicit paid-receipt labels for the simulator. Never infer payment from a currency symbol alone.
    private static readonly HashSet<string> Labels = new(new[]
    {
        "Paid", "মাচুল পৰিশোধ", "পৰিশোধ", "পরিশোধ", "भुगतान", "अदायगी", "ચુકવણી", "ಪಾವತಿ",
        "ادائیگی", "ادا", "ادائگي", "भरणा", "भुक्तानी", "भुगतानम्", "दत्तम्", "പണമടച്ചു",
        "পীবা", "ꯄꯤꯕ", "ମୋଟ ଦେୟ", "ਭੁਗਤਾਨ", "ᱴᱟᱠᱟ ᱮᱢ", "செலுத்தியது", "చెల్లింపు"
    }.Select(label => label.Normalize()), StringComparer.OrdinalIgnoreCase);

    public static string NormalizeDigits(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsDigit(rune))
            {
                text.Append((char)('0' + (int)Rune.GetNumericValue(rune)));
            }
            else
            {
                text.Append(rune.ToString());
            }
        }
        return text.ToString();
    }

    public static string Identify(string body)
    {
        if (body.StartsWith(Statement + "\n", StringComparison.Ordinal))
        {
            return "Statement";
        }
        var separator = body.IndexOf('|');
        return separator > 0 && Labels.Contains(body[..separator].Trim().Normalize()) ? "Bill" : "Skip";
    }

    public static string? KnownCategory(string merchant) => merchant switch
    {
        "Mango Leaf Cafe" => "Dining",
        "City Metro" => "Travel",
        "Blue River Power" => "Bills",
        "ସାହୁ ଷ୍ଟୋର" or "அமுதம்" or "Meera Kirana" or "Lotus Market" or
        "ಶ್ರೀ ಅಂಗಡಿ" or "शर्मा किराना" or "లక్ష్మి స్టోర్స్" => "Groceries",
        _ => null
    };

    public static List<Purchase> Extract(string body, DateOnly today)
    {
        var statement = Identify(body) == "Statement";
        List<Purchase> result = [];
        var lines = body.Split('\n');
        foreach (var line in statement ? lines.Skip(1) : lines.Take(1))
        {
            var cells = line.Split('|', StringSplitOptions.TrimEntries);
            if (cells.Length != 5 || (!statement && !Labels.Contains(cells[0].Normalize())))
            {
                throw new InvalidDataException();
            }
            if (statement && cells[2] is "Credit" or "Refund" or "Transfer")
            {
                continue;
            }
            var amount = NormalizeDigits(cells[3]).Replace('٫', '.');
            if (amount.StartsWith('₹'))
            {
                amount = amount[1..].TrimStart();
            }
            var reference = NormalizeDigits(cells[4]);
            if ((statement && cells[2] != "Debit") ||
                !DateOnly.TryParseExact(NormalizeDigits(cells[statement ? 0 : 2]), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                !decimal.TryParse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rupees) ||
                !Inr.TryToPaise(rupees, out var minor) || reference.Length != 12 || !reference.All(char.IsAsciiDigit))
            {
                throw new InvalidDataException();
            }
            var category = KnownCategory(cells[1]) ?? "Groceries";
            var purchase = new CreateExpense(cells[1], category, minor, date);
            if (!purchase.IsValid(today))
            {
                throw new InvalidDataException();
            }
            ReceiptLine[]? items = null;
            if (!statement && lines.Length > 1)
            {
                items = lines.Skip(1).Select(ParseLine).ToArray();
                if (ReceiptLine.Validate(items, minor).Length == 0)
                {
                    throw new InvalidDataException();
                }
            }
            result.Add(new(purchase, reference, items));
        }
        return result;
    }

    private static ReceiptLine ParseLine(string line)
    {
        var parts = line.Split('|', StringSplitOptions.TrimEntries);
        if (!line.StartsWith("+ ", StringComparison.Ordinal) || parts.Length != 2 || parts[0].Length < 3 ||
            !decimal.TryParse(NormalizeDigits(parts[1]).TrimStart('₹'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
            !Inr.TryToPaise(amount, out var minor))
        {
            throw new InvalidDataException();
        }
        var name = parts[0][2..].Split(" / ", 2, StringSplitOptions.TrimEntries);
        return new(name[0], minor, name.Length == 2 ? name[1] : null);
    }
}
