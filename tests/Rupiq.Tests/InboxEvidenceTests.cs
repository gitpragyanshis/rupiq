using Rupiq.Contracts;
using Xunit;

public class InboxEvidenceTests
{
    [Fact]
    public void OnlyConfirmedSourcesOfSameExpenseAreGrouped()
    {
        var receipt = new InboxLine(Guid.NewGuid(), "Cafe", 28925, new DateOnly(2026, 12, 26),
            "Dining", "Receipt", false, false, [], Guid.NewGuid());
        var payment = receipt with
        {
            Id = Guid.NewGuid(),
            Kind = "UPI",
            Linked = true
        };
        var statement = payment with
        {
            Id = Guid.NewGuid(),
            Kind = "Statement"
        };
        var group = Assert.Single(InboxEvidence.SharedExpenses([
            receipt, payment, statement, receipt with { ExpenseId = Guid.NewGuid() },
            payment with { Pending = true }, payment with { ExpenseId = null }, statement with { ExpenseId = null }
        ]));
        Assert.Equal(3, group.Count());
        Assert.Equal(57850, group.Where(line => line.Linked).Sum(line => line.AmountMinor));
    }
}
