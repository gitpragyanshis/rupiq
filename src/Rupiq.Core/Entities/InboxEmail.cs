namespace Rupiq.Core;

public sealed class InboxEmail : AuditedEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId
    {
        get; set;
    }
    public required string Sender
    {
        get; set;
    }
    public required string Subject
    {
        get; set;
    }
    public required string Body
    {
        get; set;
    }
    public DateOnly Received
    {
        get; set;
    }
    public string Status { get; set; } = "Queued";
    public string? Note
    {
        get; set;
    }
    public Guid? BillId
    {
        get; set;
    }
    public int Attempts
    {
        get; set;
    }
}

// One record per purchase observation, including unresolved statement lines.
public sealed class TransactionSource : AuditedEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId
    {
        get; set;
    }
    public Guid? EmailId
    {
        get; set;
    }
    public Guid? BillId
    {
        get; set;
    }
    public Guid? ExpenseId
    {
        get; set;
    }
    public string? Reference
    {
        get; set;
    }
    public required string Kind
    {
        get; set;
    }
    public required string Merchant
    {
        get; set;
    }
    public required string Category
    {
        get; set;
    }
    public long AmountMinor
    {
        get; set;
    }
    public DateOnly SpentOn
    {
        get; set;
    }
    public bool Linked
    {
        get; set;
    }
}
