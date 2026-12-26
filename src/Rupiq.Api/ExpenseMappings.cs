using Rupiq.Contracts;
using Rupiq.Core;

internal static class ExpenseMappings
{
    public static ExpenseItem ToItem(this Expense expense, string categoryName) =>
        new(expense.Id, expense.Merchant, categoryName, expense.AmountMinor, expense.SpentOn);
}
