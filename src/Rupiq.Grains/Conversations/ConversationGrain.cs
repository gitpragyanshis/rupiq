using Orleans;
using Orleans.Runtime;

namespace Rupiq.Grains.Conversations;

public interface IConversationGrain : IGrainWithStringKey
{
    Task<string?> TryBegin(Guid turn);
    Task Finish(Guid turn, string? snapshot);
    Task Expire();
}

[GenerateSerializer]
public sealed class ConversationState
{
    [Id(0)] public string Snapshot { get; set; } = "{}";
    [Id(1)]
    public DateTimeOffset ExpiresAt
    {
        get; set;
    }
}

// The API streams directly to the caller. A short-lived turn lease serializes that work
// across channels without holding a grain call open during model inference.
public sealed class ConversationGrain(
    [PersistentState("conversation", "Postgres")] IPersistentState<ConversationState> state)
    : Grain, IConversationGrain
{
    private Guid active;
    private DateTimeOffset deadline;

    public async Task<string?> TryBegin(Guid turn)
    {
        if (active != Guid.Empty && deadline > DateTimeOffset.UtcNow)
        {
            return null;
        }
        await Expire();
        active = turn;
        deadline = DateTimeOffset.UtcNow.AddMinutes(3);
        return state.State.Snapshot;
    }

    public async Task Finish(Guid turn, string? snapshot)
    {
        if (turn != active || turn == Guid.Empty)
        {
            throw new InvalidOperationException("Conversation turn was superseded.");
        }
        active = Guid.Empty;
        if (snapshot == null)
        {
            return;
        }
        state.State = new ConversationState
        {
            Snapshot = snapshot,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30)
        };
        try
        {
            await state.WriteStateAsync();
        }
        catch
        {
            DeactivateOnIdle();
            throw;
        }
    }

    public async Task Expire()
    {
        if (state.RecordExists && state.State.ExpiresAt <= DateTimeOffset.UtcNow &&
            (active == Guid.Empty || deadline <= DateTimeOffset.UtcNow))
        {
            await state.ClearStateAsync();
        }
    }
}
