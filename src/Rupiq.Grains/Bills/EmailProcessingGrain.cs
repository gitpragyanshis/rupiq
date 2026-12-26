using Orleans;

namespace Rupiq.Grains.Bills;

public interface IEmailProcessingGrain : IGrainWithGuidKey
{
    Task ProcessAsync();
}

public interface IEmailProcessor
{
    Task Process(Guid emailId, CancellationToken ct);
}

public sealed class EmailProcessingGrain(IEmailProcessor processor) : Grain, IEmailProcessingGrain
{
    public async Task ProcessAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await processor.Process(this.GetPrimaryKey(), timeout.Token);
    }
}
