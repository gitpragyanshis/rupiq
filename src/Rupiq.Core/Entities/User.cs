namespace Rupiq.Core;

public sealed class User : AuditedEntity
{
    public DateTimeOffset? GuestExpiresAt
    {
        get; set;
    }
    public int InboxBatches
    {
        get; set;
    }
    public Guid Id
    {
        get; set;
    }
    public required string DisplayName
    {
        get; set;
    }
}
