using Rupiq.Core;

namespace Rupiq.AI.Workflows;

public interface IBillIngestionWorkflow
{
    bool IsConfigured
    {
        get;
    }
    Task<string?> CategorizeAsync(string merchant, string? description, CancellationToken ct);
    Task<string> StartAsync(Bill bill, byte[] document, CancellationToken ct);
    Task<ExtractedBill?> PollAsync(string jobId, CancellationToken ct);
}

public sealed record ExtractedBill(string? Merchant, DateOnly? Date, long? TotalMinor,
    string? Currency, bool NeedsReview, string DocumentType, bool Handwritten, string? Description, string? Reference = null, Rupiq.Contracts.ReceiptLine[]? Items = null);
