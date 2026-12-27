using Rupiq.Contracts;
using Rupiq.Core;
using Xunit;
using static ReconciliationChain;

public class ReconciliationChainTests
{
    private readonly TransactionSource source = new()
    {
        Kind = "Statement",
        Merchant = "Café",
        Category = "Dining",
        AmountMinor = 28925,
        SpentOn = new DateOnly(2026, 12, 26),
        Reference = "payment:123"
    };

    private ExpenseItem Match() => new(Guid.NewGuid(), " CAFE\u0301 ", "Dining", source.AmountMinor, source.SpentOn);

    [Fact]
    public void ExactReferenceWinsRegardlessOfCandidateOrderOrChoice()
    {
        var exact = Match();
        var other = Match();
        Assert.Equal(exact, Resolve(source, [other, exact], exact.Id, Guid.Empty).Existing);
        Assert.Equal(exact, Resolve(source, [exact, other], exact.Id, other.Id).Existing);
        Assert.Null(source.ExpenseId);
        Assert.False(source.Linked);
    }

    [Fact]
    public void ConflictingReferenceDetailsAlwaysRequireReview()
    {
        var match = Match();
        foreach (var conflict in new[]
        {
            match with { AmountMinor = match.AmountMinor + 1 },
            match with { SpentOn = match.SpentOn.AddDays(1) },
            match with { Merchant = "Café Store" }
        })
        {
            Assert.Equal(Outcome.Review, Resolve(source, [conflict], match.Id, null).Action);
        }
    }

    [Fact]
    public void AmbiguousMatchRequiresChoiceAndRejectsStaleIds()
    {
        var match = Match();
        Assert.Equal(Outcome.Review, Resolve(source, [match], null, null).Action);
        Assert.Equal(Outcome.Create, Resolve(source, [match], null, Guid.Empty).Action);
        Assert.Equal(match, Resolve(source, [match], null, match.Id).Existing);
        Assert.Equal(Outcome.InvalidChoice, Resolve(source, [match], null, Guid.NewGuid()).Action);
        Assert.Equal(Outcome.InvalidChoice, Resolve(source, [], null, match.Id).Action);
        Assert.Equal(Outcome.Create, Resolve(source, [], null, null).Action);
    }
}
