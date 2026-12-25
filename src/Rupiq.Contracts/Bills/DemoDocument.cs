namespace Rupiq.Contracts.Bills;

public sealed record DemoDocument(string Title, DateOnly Date, bool Handwritten, byte[] Image);

public sealed record DemoBatch(bool CanScan, DemoDocument[] Documents);
