using Rupiq.AI.Workflows;

internal sealed class TestConversationStore : IConversationStore, IDisposable
{
    private readonly Dictionary<(Guid, Guid), SpendingContext> threads = [];

    public SpendingContext Get(Guid user, Guid thread)
    {
        if (thread == Guid.Empty)
        {
            return new();
        }
        if (!threads.TryGetValue((user, thread), out var memory))
        {
            memory = new();
            threads.Add((user, thread), memory);
        }
        return memory;
    }

    public Task<ConversationTurn> Begin(Guid user, Guid thread, CancellationToken ct) =>
        Task.FromResult(new ConversationTurn(Get(user, thread)));

    public void Dispose() => threads.Clear();
}
