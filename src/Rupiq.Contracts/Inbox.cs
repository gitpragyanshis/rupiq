namespace Rupiq.Contracts;

public record InboxSnapshot(InboxMessage[] Messages, int Remaining, bool Live, int EmailCount, int FinancialEmailCount);
public record InboxMessage(Guid Id, string Sender, string Subject, string Body, DateOnly Received,
    string Status, string? Note, Guid? BillId, bool CanOpen, InboxLine[] Lines);
public record InboxLine(Guid Id, string Merchant, long AmountMinor, DateOnly SpentOn, string Category,
    string Kind, bool Linked, bool Pending, ExpenseItem[] Matches, Guid? ExpenseId = null);

public static class InboxEvidence
{
    public static IEnumerable<IGrouping<Guid, InboxLine>> SharedExpenses(IEnumerable<InboxLine> lines) =>
        lines.Where(line => !line.Pending && line.ExpenseId.HasValue)
            .GroupBy(line => line.ExpenseId!.Value)
            .Where(group => group.Count() > 1)
            .OrderByDescending(group => group.Count());
}
public record MatchDecision(Guid ExpenseId);
