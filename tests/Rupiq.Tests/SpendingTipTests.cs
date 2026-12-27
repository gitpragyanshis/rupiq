using Rupiq.Contracts;
using Xunit;

public class SpendingTipTests
{
    [Fact]
    public void UsesCurrentMonthToDateAndPrioritizesFlexibleSpending()
    {
        var today = new DateOnly(2026, 1, 12);
        ExpenseItem Item(string category, long minor, int days) =>
            new(Guid.NewGuid(), "Shop", category, minor, today.AddDays(days));
        var tip = SpendingTip.ForMonth([
            Item("Dining", 101, 0), Item("Dining", 208, -11), Item("Shopping", 300, 0),
            Item("Bills", 50000, 0), Item("Shopping", 60000, -12), Item("Shopping", 70000, 1)], today);
        Assert.Equal("Dining", tip!.Category);
        Assert.Equal(309, tip.AmountMinor);
        Assert.Equal(30, tip.SavingMinor);
        Assert.Null(SpendingTip.ForMonth([], today));
    }
}
