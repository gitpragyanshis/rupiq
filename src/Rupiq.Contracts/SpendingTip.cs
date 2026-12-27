namespace Rupiq.Contracts;

public sealed record SpendingTip(string Category, long AmountMinor)
{
    public long SavingMinor => AmountMinor / 10;
    public static SpendingTip? ForMonth(IEnumerable<ExpenseItem> expenses, DateOnly today) =>
        expenses.Where(e => e.SpentOn >= new DateOnly(today.Year, today.Month, 1) && e.SpentOn <= today)
            .GroupBy(e => e.Category)
            .Select(g => new SpendingTip(g.Key, g.Sum(e => e.AmountMinor)))
            .Where(t => t.SavingMinor > 0)
            .OrderByDescending(t => t.Category is "Dining" or "Shopping")
            .ThenByDescending(t => t.AmountMinor).ThenBy(t => t.Category, StringComparer.Ordinal)
            .FirstOrDefault();
}
