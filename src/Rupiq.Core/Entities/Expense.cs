namespace Rupiq.Core;

public sealed class Expense : AuditedEntity
{
    public Guid Id
    {
        get; set;
    }
    public Guid UserId
    {
        get; set;
    }
    public Guid? BillId
    {
        get; set;
    }
    public int CategoryId
    {
        get; set;
    }
    public required string Merchant
    {
        get; set;
    }
    public DateOnly SpentOn
    {
        get; set;
    }
    public long AmountMinor
    {
        get; set;
    }
    public string Currency { get; set; } = "INR";
}
