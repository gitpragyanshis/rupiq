using System.Text.Json;
using Orleans.Runtime;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Grains.Conversations;
using Xunit;

public class ConversationGrainTests
{
    private sealed class Storage : IPersistentState<ConversationState>
    {
        public ConversationState State { get; set; } = new();
        public string Etag => "1";
        public bool RecordExists
        {
            get; private set;
        }
        public Task ReadStateAsync() => Task.CompletedTask;
        public Task WriteStateAsync()
        {
            RecordExists = true;
            return Task.CompletedTask;
        }
        public Task ClearStateAsync()
        {
            State = new();
            RecordExists = false;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task CompletedTurnSurvivesReactivationAndPreservesInternalFilters()
    {
        var storage = new Storage();
        var grain = new ConversationGrain(storage);
        var turn = Guid.NewGuid();
        Assert.Equal("{}", await grain.TryBegin(turn));
        Assert.Null(await grain.TryBegin(Guid.NewGuid()));
        var today = new DateOnly(2026, 12, 26);
        var memory = new SpendingContext
        {
            Filter = new("items", today, today, "Dining", "Cafe", 20),
            ItemLabels = ["Masala dosa"],
            LastLanguage = "od-IN",
            PendingQuestion = new("Which?", "Dosa?", "od-IN"),
            Goal = new("Camera", 50000, 3, 1000),
            Shopping = new("Camera", " under ₹5000") { Models = ["Camera Z50"] },
            PendingReads = new([ReadPlan.Products], "Camera", "")
        };
        await using (var lease = new ConversationTurn(memory, snapshot => grain.Finish(turn, snapshot)))
        {
            await lease.Commit();
        }
        var restored = new ConversationGrain(storage);
        var json = await restored.TryBegin(Guid.NewGuid());
        var actual = JsonSerializer.Deserialize<SpendingContext>(json!)!;
        Assert.Equal(memory.Filter, actual.Filter);
        Assert.Equal(memory.ItemLabels, actual.ItemLabels);
        Assert.Equal(memory.LastLanguage, actual.LastLanguage);
        Assert.Equal(memory.Goal, actual.Goal);
        Assert.Equal(memory.PendingQuestion, actual.PendingQuestion);
        Assert.Equal(memory.Shopping.Models, actual.Shopping!.Models);
        Assert.Equal(memory.PendingReads.Names, actual.PendingReads!.Names);
    }

    [Fact]
    public async Task AbortedAndStaleTurnsCannotReplaceLastCompletedSnapshot()
    {
        var storage = new Storage();
        var grain = new ConversationGrain(storage);
        var first = Guid.NewGuid();
        await grain.TryBegin(first);
        await grain.Finish(first, "saved");
        var second = Guid.NewGuid();
        Assert.Equal("saved", await grain.TryBegin(second));
        await Assert.ThrowsAsync<InvalidOperationException>(() => grain.Finish(first, "stale"));
        await using (var abandoned = new ConversationTurn(new(), data => grain.Finish(second, data)))
        {
            abandoned.Memory.LastLanguage = "hi-IN";
        }
        Assert.Equal("saved", storage.State.Snapshot);
        storage.State.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        Assert.Equal("{}", await grain.TryBegin(Guid.NewGuid()));
        Assert.False(storage.RecordExists);
    }
}
