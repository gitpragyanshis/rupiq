namespace Rupiq.AI.Workflows;

public interface IBillIngestionWorkflow
{
    Task<ExtractedBill> ExtractAsync(Stream document, CancellationToken cancellationToken);
}

public sealed record ExtractedBill(string? Merchant, DateOnly? Date, long? TotalMinor, string? Currency);
