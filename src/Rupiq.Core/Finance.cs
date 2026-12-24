using Rupiq.Core.Bills;

namespace Rupiq.Core;

public sealed class User
{
    public Guid Id { get; set; }
    public required string DisplayName { get; set; }
}

public sealed class Category
{
    public int Id { get; set; }
    public required string Name { get; set; }
}

public sealed class Bill
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public required string BlobName { get; set; }
    public BillStage Stage { get; set; } = BillStage.Uploaded;
}

public sealed class Expense
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? BillId { get; set; }
    public int CategoryId { get; set; }
    public required string Merchant { get; set; }
    public DateOnly SpentOn { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "INR";
}
