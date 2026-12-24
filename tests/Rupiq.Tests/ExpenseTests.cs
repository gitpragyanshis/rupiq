using Rupiq.Contracts;
using Xunit;

public class ExpenseTests
{
    [Theory]
    [InlineData("Cafe", "Dining", 125.25, 0, true)]
    [InlineData("Cafe", "Dining", 125.251, 0, false)]
    [InlineData("Cafe", "Dining", 0, 0, false)]
    [InlineData("Cafe", "Dining", -1, 0, false)]
    [InlineData(" ", "Dining", 10, 0, false)]
    [InlineData("Cafe", "", 10, 0, false)]
    [InlineData("Cafe", "Dining", 10, 1, false)]
    public void ValidatesInput(string merchant, string category, double amount, int days, bool expected)
    {
        var today = new DateOnly(2026, 12, 24);
        var input = new CreateExpense(merchant, category, (decimal)amount, today.AddDays(days));
        Assert.Equal(expected, input.IsValid(today));
    }
}
