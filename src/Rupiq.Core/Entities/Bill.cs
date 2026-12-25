using Rupiq.Core.Bills;

namespace Rupiq.Core;

public sealed class Bill : AuditedEntity
{
    public Guid Id
    {
        get; set;
    }
    public Guid UserId
    {
        get; set;
    }
    public required string BlobName
    {
        get; set;
    }
    public string? FileName
    {
        get; set;
    }
    public string? ContentType
    {
        get; set;
    }
    public long FileSize
    {
        get; set;
    }
    public string? ContentHash
    {
        get; set;
    }
    public string? DocumentType
    {
        get; set;
    }
    public string? Source
    {
        get; set;
    }
    public bool Handwritten
    {
        get; set;
    }
    public string? Language
    {
        get; set;
    }
    public string? JobId
    {
        get; set;
    }
    public string? Merchant
    {
        get; set;
    }
    public DateOnly? BillDate
    {
        get; set;
    }
    public long? TotalMinor
    {
        get; set;
    }
    public string? Category
    {
        get; set;
    }
    public string? Notice
    {
        get; set;
    }
    public int PollCount
    {
        get; set;
    }
    public BillStage Stage { get; set; } = BillStage.Uploaded;
}
