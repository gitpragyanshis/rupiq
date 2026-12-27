using Rupiq.Contracts;
using Rupiq.Core;

// Handlers only choose an outcome. The caller owns the transaction and all writes.
internal static class ReconciliationChain
{
    internal enum Outcome
    {
        Link, Review, InvalidChoice, Create
    }
    internal sealed record Resolution(Outcome Action, ExpenseItem? Existing = null);
    private sealed record Context(TransactionSource Source, ExpenseItem[] Matches, Guid? UniqueReferenceId, Guid? Choice);
    private delegate Resolution? Handler(Context context);

    // First decision wins. Null passes responsibility to the next handler.
    private static readonly Handler[] Handlers = [ExactReference, ExplicitChoice, PossibleDuplicate];

    internal static Resolution Resolve(TransactionSource source, ExpenseItem[] matches, Guid? uniqueReferenceId, Guid? choice)
    {
        var context = new Context(source, matches, uniqueReferenceId, choice);
        foreach (var handle in Handlers)
        {
            if (handle(context) is { } result)
            {
                return result;
            }
        }
        return new(Outcome.Create);
    }

    private static Resolution? ExactReference(Context context)
    {
        var source = context.Source;
        if (source.Reference is null || context.UniqueReferenceId is not Guid id)
        {
            return null;
        }
        var match = context.Matches.SingleOrDefault(m => m.Id == id);
        if (match is null || match.AmountMinor != source.AmountMinor || match.SpentOn != source.SpentOn ||
            !TransactionMatch.SameReferenceDetails(source.Merchant, match.Merchant))
        {
            return null;
        }
        return new(Outcome.Link, match);
    }

    private static Resolution? ExplicitChoice(Context context)
    {
        if (context.Choice is not Guid id)
        {
            return null;
        }
        if (id == Guid.Empty)
        {
            return new(Outcome.Create);
        }
        // A stale or foreign selection must never fall through to creation.
        var match = context.Matches.SingleOrDefault(m => m.Id == id);
        return match is null ? new(Outcome.InvalidChoice) : new(Outcome.Link, match);
    }

    private static Resolution? PossibleDuplicate(Context context) =>
        context.Matches.Length > 0 ? new(Outcome.Review) : null;
}
