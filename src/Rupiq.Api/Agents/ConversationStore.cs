using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Grains.Conversations;

internal interface IConversationStore
{
    Task<ConversationTurn> Begin(Guid user, Guid thread, CancellationToken ct);
}

internal sealed class ConversationTurn(SpendingContext memory, Func<string?, Task>? finish = null) : IAsyncDisposable
{
    private bool closed;
    public SpendingContext Memory => memory;

    public async Task Commit()
    {
        if (finish != null)
        {
            var snapshot = JsonSerializer.Serialize(memory);
            closed = true;
            await finish(snapshot);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!closed && finish != null)
        {
            closed = true;
            await finish(null);
        }
    }
}

internal sealed class ConversationStore(IGrainFactory grains) : IConversationStore
{
    public async Task<ConversationTurn> Begin(Guid user, Guid thread, CancellationToken ct)
    {
        if (thread == Guid.Empty)
        {
            return new(new());
        }
        var grain = grains.GetGrain<IConversationGrain>($"conversation:{user:N}:{thread:N}");
        var turn = Guid.NewGuid();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (await grain.TryBegin(turn) is { } snapshot)
            {
                try
                {
                    var memory = JsonSerializer.Deserialize<SpendingContext>(snapshot) ?? throw new InvalidDataException();
                    return new(memory, data => grain.Finish(turn, data));
                }
                catch
                {
                    await grain.Finish(turn, null);
                    throw;
                }
            }
            await Task.Delay(150, ct);
        }
    }
}
