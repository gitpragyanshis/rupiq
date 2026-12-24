using Rupiq.Contracts;
using Rupiq.Core;

internal static class ExpenseMappings
{
    public static Expense ToExpense(this CreateExpense request, Guid userId, int categoryId) => new()
    {
        UserId = userId,
        CategoryId = categoryId,
        Merchant = request.Merchant.Trim(),
        AmountMinor = request.AmountMinor,
        SpentOn = request.SpentOn
    };

    public static ExpenseItem ToItem(this Expense expense, string categoryName) =>
        new(expense.Id, expense.Merchant, categoryName, expense.AmountMinor, expense.SpentOn);
}
