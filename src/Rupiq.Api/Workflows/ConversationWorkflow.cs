using Microsoft.Agents.AI.Workflows;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;

internal sealed record ConversationRoute(ChatRequest? Request, ReadPlan? Reads = null, ShoppingPrompt? Prompt = null,
    ConversationAnswer? Immediate = null, string? SelectedItem = null)
{
    public static implicit operator ConversationRoute(ConversationAnswer answer) => new(null, Immediate: answer);
}

internal static class ConversationWorkflow
{
    // Bind per turn. No shared branch state, DbContexts, chat messages or persisted checkpoints.
    internal static async Task<ConversationAnswer> Run(ChatRequest request,
        Func<ChatRequest, CancellationToken, Task<ConversationRoute>> route,
        Func<ConversationRoute, CancellationToken, Task<ConversationAnswer>> spend,
        Func<ConversationRoute, CancellationToken, Task<ConversationAnswer>> finish,
        ReadTools tools, Action<string, DealFinder.Listing[], DateTimeOffset>? capture, CancellationToken ct, Func<ConversationRoute, CancellationToken, Task>? preview = null)
    {
        ct.ThrowIfCancellationRequested();
        // Defer the HTTP response header and workspace cache update until the whole turn succeeds.
        (string Product, DealFinder.Listing[] Listings, DateTimeOffset CheckedAt)? pending = null;
        var start = Step<ChatRequest, ConversationRoute>("Route", "workflow.route", route);
        Func<ConversationRoute, ConversationAnswer> immediate = input => input.Immediate!;
        var reply = immediate.BindAsExecutor("Reply");
        var spending = Step<ConversationRoute, ConversationAnswer>("Spending", "agent.spending", spend);
        Func<ConversationRoute, ConversationRoute> dispatch = input => input;
        var reads = dispatch.BindAsExecutor("Reads");
        var compose = Step<ConversationRoute, ConversationAnswer>("Compose", "workflow.compose", finish);

        // A graph barrier waits for the slowest branch. Publish local evidence from the last
        // local reader instead, before that barrier, without observing the mutable search slot.
        int localRemaining = 3;
        async Task LocalFinished(ConversationRoute route, CancellationToken token)
        {
            if (Interlocked.Decrement(ref localRemaining) == 0 && preview != null && route.Prompt != null &&
                route.Reads!.Names.Any(n => n is ReadPlan.Coupons or ReadPlan.Insights or ReadPlan.Wishes))
            {
                await preview(route, token);
            }
        }

        // All four branches acknowledge the barrier. Unneeded branches do no I/O.
        ExecutorBinding[] branches =
        [
            Branch("Products", "tool.search_products", r => r.Prompt != null,
                (r, token) => tools.Search(r.Prompt!, (name, results, at) => pending = (name, results, at), token)),
            Branch("Coupons", "tool.search_coupons", NeedsCoupons, (_, token) => tools.Coupons(token), LocalFinished),
            Branch("Wishlist", "tool.get_wishlist", r => r.Reads!.Names.Contains(ReadPlan.Wishes),
                (_, token) => tools.Wishes(token), LocalFinished),
            Branch("History", "tool.spending_history", r => NeedsCoupons(r) || r.Reads!.Names.Contains(ReadPlan.Insights),
                (_, token) => tools.History(token), LocalFinished)
        ];
        // The framework forwards one message per predecessor after the barrier opens.
        var remaining = branches.Length;
        Func<ConversationRoute, ConversationRoute?> join = input =>
            Interlocked.Decrement(ref remaining) == 0 ? input : null;
        var joined = join.BindAsExecutor("Join");
        var workflow = new WorkflowBuilder(start)
            .AddEdge<ConversationRoute>(start, reply, r => r!.Immediate != null)
            .AddEdge<ConversationRoute>(start, spending, r => r!.Immediate == null && r.Reads == null)
            .AddEdge<ConversationRoute>(start, reads, r => r!.Reads != null)
            .AddFanOutEdge(reads, branches)
            .AddFanInBarrierEdge(branches, joined)
            .AddEdge(joined, compose)
            .WithOutputFrom(reply, spending, compose)
            .Build();

        await using var run = await InProcessExecution.Default.RunAsync(workflow, request, cancellationToken: ct);
        ct.ThrowIfCancellationRequested();
        var events = run.NewEvents;
        if (events.OfType<WorkflowErrorEvent>().FirstOrDefault() is { } failure)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure.Exception ?? new InvalidOperationException("Conversation workflow failed.")).Throw();
        }
        var answer = events.OfType<WorkflowOutputEvent>().Select(e => e.Data).OfType<ConversationAnswer>().Single();
        if (pending is { } verified)
        {
            capture?.Invoke(verified.Product, verified.Listings, verified.CheckedAt);
        }
        return answer;
    }

    private static bool NeedsCoupons(ConversationRoute route) =>
        route.Prompt != null || route.Reads!.Names.Any(n => n is ReadPlan.Coupons or ReadPlan.Wishes);

    private static ExecutorBinding Branch(string id, string operation, Func<ConversationRoute, bool> needed,
        Func<ConversationRoute, CancellationToken, Task> read,
        Func<ConversationRoute, CancellationToken, Task>? finished = null)
    {
        Func<ConversationRoute, CancellationToken, ValueTask<ConversationRoute>> handler = async (input, token) =>
        {
            if (needed(input))
            {
                await WorkflowTrace.Measure(operation, async () =>
                {
                    await read(input, token);
                    return input;
                });
            }
            if (finished != null)
            {
                await finished(input, token);
            }
            return input;
        };
        return handler.BindAsExecutor(id);
    }

    private static ExecutorBinding Step<T, TResult>(string id, string operation, Func<T, CancellationToken, Task<TResult>> step)
        where T : notnull where TResult : notnull
    {
        Func<T, CancellationToken, ValueTask<TResult>> handler = (input, token) =>
            new(WorkflowTrace.Measure(operation, () => step(input, token)));
        return handler.BindAsExecutor(id);
    }
}
