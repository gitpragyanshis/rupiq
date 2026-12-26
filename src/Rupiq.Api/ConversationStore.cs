using Microsoft.Extensions.Caching.Memory;
using Rupiq.AI.Workflows;

internal sealed class ConversationStore : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 2048 });

    public SpendingContext Get(Guid user, Guid thread)
    {
        if (thread == Guid.Empty)
        {
            return new();
        }
        return cache.GetOrCreate((user, thread), entry =>
        {
            entry.SetSize(1).SetSlidingExpiration(TimeSpan.FromMinutes(30));
            return new SpendingContext();
        })!;
    }

    public void Dispose() => cache.Dispose();
}
