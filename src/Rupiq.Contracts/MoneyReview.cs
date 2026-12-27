namespace Rupiq.Contracts;

public sealed record CategoryReview(string Name, ExpenseItem[] Current, ExpenseItem[] Previous, int ComparisonDays)
{
    public long Total => Current.Sum(x => x.AmountMinor);
    public long PriorTotal => Previous.Sum(x => x.AmountMinor);
    public long Change => Current.Where(x => x.SpentOn.Day <= ComparisonDays).Sum(x => x.AmountMinor) - PriorTotal;

    public long Reduction(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);
        return (long)decimal.Floor((decimal)Total * percent / 100);
    }
}

public sealed record PurchasePlan(long Available, long AfterPurchase)
{
    public static PurchasePlan? Check(decimal? balance, decimal? bills, decimal? essentials, decimal? savings, decimal? price)
    {
        decimal?[] inputs = [balance, bills, essentials, savings, price];
        if (inputs.Any(x => x is null || x != 0 && !Inr.TryToPaise(x.Value, out _)) || price == 0)
        {
            return null;
        }
        var available = (long)((balance - bills - essentials - savings)!.Value * Inr.PaisePerRupee);
        return new(available, available - (long)(price!.Value * Inr.PaisePerRupee));
    }
}

public static class MoneyReview
{
    public static CategoryReview[] Compare(IEnumerable<ExpenseItem> expenses, DateOnly through)
    {
        var start = new DateOnly(through.Year, through.Month, 1);
        var prior = start.AddMonths(-1);
        var days = Math.Min(through.Day, start.DayNumber - prior.DayNumber);
        return expenses.Where(x => x.SpentOn >= prior && x.SpentOn <= through && (x.SpentOn >= start || x.SpentOn.Day <= days))
            .GroupBy(x => x.Category)
            .Select(g => new CategoryReview(g.Key, g.Where(x => x.SpentOn >= start).ToArray(),
                g.Where(x => x.SpentOn < start).ToArray(), days))
            .OrderByDescending(x => x.Total).ThenBy(x => x.Name, StringComparer.Ordinal).ToArray();
    }
}

public sealed record ExpenseCommand(string Text, CreateExpense[] Pending);
