using Rupiq.Core.Bills;

namespace Rupiq.Core;

public sealed class Bill : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public required string BlobName { get; set; }
    public BillStage Stage { get; set; } = BillStage.Uploaded;
}
