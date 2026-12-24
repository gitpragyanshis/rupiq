namespace Rupiq.Contracts;

public sealed record ExpenseItem(Guid Id, string Merchant, string Category, decimal Amount, DateOnly SpentOn);
public sealed record ExpenseDashboard(bool Sample, DateOnly Today, string[] Categories, ExpenseItem[] Expenses);

public sealed record CreateExpense(string Merchant, string Category, decimal Amount, DateOnly SpentOn)
{
    public bool IsValid(DateOnly today) =>
        !string.IsNullOrWhiteSpace(Merchant) && Merchant.Length <= 60 && !Merchant.Contains('\0') &&
        !string.IsNullOrWhiteSpace(Category) && !Category.Contains('\0') &&
        Amount is > 0 and <= 99999999 && decimal.Round(Amount, 2) == Amount &&
        SpentOn > DateOnly.MinValue && SpentOn <= today;
}
