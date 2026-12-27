using System.Globalization;
using System.Text;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

public record Purchase(CreateExpense Expense, string Reference, ReceiptLine[]? Items = null);

public static class InboxText
{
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

    internal static ReceiptLine ParseLine(string line)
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
