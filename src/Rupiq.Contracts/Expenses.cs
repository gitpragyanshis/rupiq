namespace Rupiq.Contracts;

public sealed record ExpenseItem(Guid Id, string Merchant, string Category, long AmountMinor, DateOnly SpentOn, ReceiptLine[]? Items = null);
public sealed record ExpenseDashboard(bool Sample, DateOnly Today, string[] Categories, ExpenseItem[] Expenses, bool HasHistory = false, int DefaultEmailCount = 50);

public sealed record CreateExpense(string Merchant, string Category, long AmountMinor, DateOnly SpentOn, Guid? MatchId = null)
{
    public bool IsValid(DateOnly today) =>
        !string.IsNullOrWhiteSpace(Merchant) && Merchant.Length <= 60 && !Merchant.Contains('\0') &&
        !string.IsNullOrWhiteSpace(Category) && !Category.Contains('\0') &&
        AmountMinor is > 0 and <= Inr.MaxExpenseMinor &&
        SpentOn > DateOnly.MinValue && SpentOn <= today;
}

public sealed record HistoryRequest(int Months, int MonthlyRupees, int[] Percentages)
{
    public bool IsValid() => Months is 3 or 6 && MonthlyRupees is >= 1000 and <= 1000000 &&
        Percentages is { Length: 5 } && Percentages.All(p => p is >= 0 and <= 100) && Percentages.Sum() == 100;
}

public sealed record CouponProgress(int Pending, int Review);
