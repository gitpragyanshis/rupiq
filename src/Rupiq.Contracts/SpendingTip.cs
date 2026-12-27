namespace Rupiq.Contracts;

public sealed record SpendingTip(string Category, long AmountMinor)
{
    public long SavingMinor => AmountMinor / 10;
    public string Suggestion => Category switch
    {
        "Dining" => "Try replacing one delivery order a week with a home-cooked meal.",
        "Shopping" => "Move optional purchases to your wishlist and wait for a price drop.",
        "Travel" => "Compare fares on your regular routes before booking your next ride.",
        "Groceries" => "Check what’s already in your kitchen before writing this week’s shopping list.",
        _ => "Review recurring charges for subscriptions you no longer use."
    };

    public static SpendingTip? ForMonth(IEnumerable<ExpenseItem> expenses, DateOnly today) =>
        expenses.Where(e => e.SpentOn >= new DateOnly(today.Year, today.Month, 1) && e.SpentOn <= today)
            .GroupBy(e => e.Category)
            .Select(g => new SpendingTip(g.Key, g.Sum(e => e.AmountMinor)))
            .Where(t => t.SavingMinor > 0)
            .OrderByDescending(t => t.Category is "Dining" or "Shopping")
            .ThenByDescending(t => t.AmountMinor).ThenBy(t => t.Category, StringComparer.Ordinal)
            .FirstOrDefault();
}
