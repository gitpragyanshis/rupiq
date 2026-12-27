namespace Rupiq.Core;

public sealed class Coupon : AuditedEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId
    {
        get; set;
    }
    public Guid EmailId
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
    public required string Code
    {
        get; set;
    }
    public int Percent
    {
        get; set;
    }
    public long MinimumMinor
    {
        get; set;
    }
    public long CapMinor
    {
        get; set;
    }
    public DateOnly Expires
    {
        get; set;
    }
    public bool Redeemed
    {
        get; set;
    }
}
