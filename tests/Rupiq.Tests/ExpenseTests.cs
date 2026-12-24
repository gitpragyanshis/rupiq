using Rupiq.Contracts;
using Xunit;

public class ExpenseTests
{
    [Theory]
    [InlineData("Cafe", "Dining", 12525L, 0, true)]
    [InlineData("Cafe", "Dining", 10_000_000_000L, 0, false)]
    [InlineData("Cafe", "Dining", 0, 0, false)]
    [InlineData("Cafe", "Dining", -1, 0, false)]
    [InlineData(" ", "Dining", 10, 0, false)]
    [InlineData("Cafe", "", 10, 0, false)]
    [InlineData("Cafe", "Dining", 10, 1, false)]
    public void ValidatesInput(string merchant, string category, long amount, int days, bool expected)
    {
        var today = new DateOnly(2026, 12, 24);
        var input = new CreateExpense(merchant, category, amount, today.AddDays(days));
        Assert.Equal(expected, input.IsValid(today));
    }
}
