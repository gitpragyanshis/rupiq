namespace Rupiq.Core;

public sealed class Wish : AuditedEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId
    {
        get; set;
    }
    public required string Product
    {
        get; set;
    }
    public required string ProductKey
    {
        get; set;
    }
    public long TargetMinor
    {
        get; set;
    }
    public string Listings { get; set; } = "[]";
    public DateTimeOffset? CheckedAt
    {
        get; set;
    }
}
