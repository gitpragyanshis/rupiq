namespace Rupiq.Core;

public static class TransactionMatch
{
    // A bank narration may bear little resemblance to the shop's trading name.
    // Never auto-link on date, amount or a fuzzy name alone.
    public static bool Candidate(TransactionSource source, Expense expense) =>
        source.UserId == expense.UserId && source.AmountMinor == expense.AmountMinor &&
        (source.SpentOn == expense.SpentOn ||
        (Math.Abs(source.SpentOn.DayNumber - expense.SpentOn.DayNumber) <= 3 &&
        SameMerchant(source.Merchant, expense.Merchant)));

    public static bool SameReferenceDetails(string merchant, string other) =>
        string.Equals(merchant.Normalize().Trim(), other.Normalize().Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool SameMerchant(string first, string second)
    {
        static string Normalize(string name) => string.Concat(name.Normalize().Where(c => !char.IsPunctuation(c) && !char.IsWhiteSpace(c))).ToUpperInvariant();
        var a = Normalize(first);
        var b = Normalize(second);
        return a.Length > 0 && (a == b || Math.Min(a.Length, b.Length) >= 4 && (a.Contains(b) || b.Contains(a)));
    }
}
