namespace Rupiq.AI.Workflows;

public enum ScanDecision
{
    Review, Scan, Reject
}

public interface IReceiptScreening
{
    Task<ScanDecision> DecideAsync(byte[] document, CancellationToken ct);
}

public sealed class DirectScan : IReceiptScreening
{
    public Task<ScanDecision> DecideAsync(byte[] document, CancellationToken ct)
        => Task.FromResult(ScanDecision.Scan);
}
