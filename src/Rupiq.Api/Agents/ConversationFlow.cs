using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.RegularExpressions;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Infrastructure.Data;

internal record ConversationAnswer(string Language, IAsyncEnumerable<string> Stream, bool Shopping = false, ShoppingPrompt? Prompt = null);

internal sealed class ConversationFlow(ConversationPlanner planner, ShoppingIntentResolver discovery, SpendingChat spending,
    LanguageService languages, ConversationStore store, Ledger ledger, RupiqDbContext db, DealFinder finder,
    IDbContextFactory<RupiqDbContext> factory)
{
    // Public taxonomy only. No saved coupons or email bodies are needed for intent resolution.
    internal static readonly IReadOnlyDictionary<string, string> CouponStores =
        CouponStore.Merchants.ToDictionary(m => m.Name, m => m.Category);

    public Task<ConversationAnswer> Answer(ChatRequest request, ReceiptFacts? receipt, CancellationToken ct,
        Action<string, DealFinder.Listing[], DateTimeOffset>? capture = null, Func<string, CancellationToken, Task>? preview = null)
    {
        var memory = store.Get(ledger.Id, request.ThreadId);
        var tools = new ReadTools(ledger.Id, ledger.Sample, factory, finder, DateOnly.FromDateTime(DateTime.Today));
        return WorkflowTrace.Measure("workflow.conversation", () => ConversationWorkflow.Run(request,
            (input, token) => Route(input, receipt, memory, token),
            (input, token) => Spend(input, receipt, memory, token),
            (input, token) => Finish(input, memory, tools, token), tools, capture, ct, preview == null ? null : async (route, token) =>
            {
                var local = tools.Combine(route.Reads!, route.Request!.Question, route.Prompt, preview: true);
                var partial = await Summary(local with
                {
                    Summary = local.Summary + "\nChecking local prices…"
                },
                    route.Request.Language, null, true, token);
                await preview(await partial.Stream.SingleAsync(token), token);
            }));
    }

    private async Task<ConversationRoute> Route(ChatRequest request, ReceiptFacts? receipt, SpendingContext memory, CancellationToken ct)
    {
        if (memory.PendingQuestion is { } pending && memory.PendingReceipt == request.ReceiptId &&
            request.History.LastOrDefault()?.Answer != pending.Answer)
        {
            request = request with
            {
                History = request.History.Append(pending).TakeLast(6).ToArray()
            };
        }
        memory.PendingQuestion = null;
        memory.PendingReceipt = request.ReceiptId;
        var text = request.Question.Trim();
        var previous = receipt == null ? memory.Shopping : null;
        var language = request.Language == "auto" ? ChatLanguages.FollowUpLanguage(text, memory.LastLanguage) ?? "auto" : request.Language;
        var prompt = receipt == null ? ShoppingPrompt.Parse(text) : null;
        var direct = false;
        ReadPlan? reads = null;
        var pendingReads = memory.PendingReads;
        memory.PendingReads = null;
        if (prompt == null)
        {
            var choice = previous?.Options.FirstOrDefault(x => x.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (choice == null && previous != null && int.TryParse(InboxText.NormalizeDigits(text), out var number)
                && number > 0 && number <= previous.Options.Length)
            {
                choice = previous.Options[number - 1];
            }
            var decision = choice != null ? new NextTurn("choose", choice, language)
                : previous != null && text.Equals("cancel", StringComparison.OrdinalIgnoreCase) ? new NextTurn("cancel", "", language)
                : await WorkflowTrace.Measure("agent.conversation_planner", () => planner.Decide(request, memory, ct, CouponStores));
            if (decision.Language != "auto")
            {
                language = decision.Language;
            }
            if (decision.Action == "ask")
            {
                memory.LastLanguage = language;
                memory.PendingReads = pendingReads;
                memory.PendingQuestion = new(text, decision.Detail, language, previous != null);
                return new ConversationAnswer(language, new[] { decision.Detail }.ToAsyncEnumerable(), previous != null, previous);
            }
            if (decision.Action == "cancel")
            {
                memory.Shopping = null;
                memory.LastKnownCost = null;
                return await Reply("Cancelled.", language, null, ct);
            }
            if (decision.Action == "invalid")
            {
                return await Reply("Please rephrase the request. I couldn’t validate the requested tools.", language, null, ct);
            }
            if (decision.Reads is { } requested)
            {
                reads = requested;
                if (reads.NeedsSearch)
                {
                    prompt = ShoppingPrompt.Parse(SmartBuy.Prefix + " " + reads.Product);
                }
            }
            else if (decision.Action == "shop")
            {
                var (_, budget) = SmartBuy.ProductQuery(text);
                prompt = ShoppingPrompt.Parse("Smart Buy: " + decision.Detail);
                if (prompt != null && budget.HasValue)
                {
                    prompt = prompt with
                    {
                        Limit = Limit(budget.Value)
                    };
                }
            }
            else if (previous != null && decision.Action is "choose" or "refine" or "browse" or "retry" or "cheaper")
            {
                prompt = Continue(previous, decision, memory.LastKnownCost);
                if (prompt == null)
                {
                    memory.PendingReads = pendingReads;
                    return await Reply("Which model or price limit should I use?", language, previous, ct);
                }
                reads = pendingReads;
                direct = true;
            }
            else if (decision.Action == "coupons")
            {
                reads = new([ReadPlan.Coupons], "", decision.Detail);
            }
            else if (receipt == null && decision.Action == "unavailable" && SmartBuy.Handles(text))
            {
                var (product, budget) = SmartBuy.ProductQuery(text);
                var coupons = Regex.IsMatch(text, @"(?i)\b(coupons?|offers?|deals?)\b");
                reads = coupons ? new([ReadPlan.Coupons], "", "") : null;
                prompt = coupons ? null : new ShoppingPrompt(product, budget.HasValue ? Limit(budget.Value) : "");
            }
            else if (previous != null && decision.Action == "unavailable")
            {
                return await Reply("I couldn’t interpret that reply. Select a model or start a new search.", language, previous, ct);
            }
        }
        if (prompt == null && reads == null)
        {
            memory.Shopping = null;
            memory.LastKnownCost = null;
            return new ConversationRoute(request with
            {
                Language = language
            });
        }
        if (language == "auto")
        {
            language = memory.LastLanguage ?? "en-IN";
            if (languages.Enabled && text.Any(c => char.IsLetter(c) && !char.IsAsciiLetter(c)))
            {
                language = await languages.Detect(text, ct);
            }
        }
        memory.LastLanguage = language;
        if (prompt != null && !direct && !prompt.Product.EndsWith(" available models", StringComparison.OrdinalIgnoreCase))
        {
            var plan = await WorkflowTrace.Measure("agent.product_discovery", () => discovery.Plan(new(prompt.Product, language), ct));
            if (plan.Action == "ask" || (plan.Action == "unavailable" && prompt.NeedsDetails))
            {
                var asking = prompt with
                {
                    Plan = plan.Action == "ask" ? plan : new("ask", "Which features matter most?", [])
                };
                memory.PendingReads = reads;
                memory.Shopping = asking;
                memory.LastKnownCost = null;
                if (plan.Action == "unavailable")
                {
                    return await Reply(asking.Question, language, asking, ct);
                }
                return new ConversationAnswer(language, new[] { asking.Question }.ToAsyncEnumerable(), true, asking);
            }
            if (plan.Action == "browse" || prompt.Explore)
            {
                prompt = ShoppingPrompt.Parse("Smart Buy: " + prompt.BrowseQuery()) ?? prompt;
            }
        }
        reads ??= new([ReadPlan.Products], prompt!.Product, "");
        return new ConversationRoute(request with
        {
            Language = language
        }, reads, prompt);
    }

    private async Task<ConversationAnswer> Spend(ConversationRoute route, ReceiptFacts? receipt, SpendingContext memory, CancellationToken ct)
    {
        var tools = new SpendingTools(new ChatEndpoints.LedgerReader(db, ledger.Id), DateOnly.FromDateTime(DateTime.Today), receipt, memory);
        var result = await spending.Localized(route.Request!, tools, ct);
        return new(result.Language, result.Stream);
    }

    private async Task<ConversationAnswer> Finish(ConversationRoute route, SpendingContext memory, ReadTools tools, CancellationToken ct)
    {
        var language = route.Request!.Language;
        var prompt = route.Prompt;
        var reads = route.Reads!;
        var output = tools.Combine(reads, route.Request.Question.Trim(), prompt);
        memory.LastKnownCost = output.Cost;
        memory.Shopping = prompt == null ? null : prompt with
        {
            Models = output.Models
        };
        memory.PendingReads = output.Refine ? reads : null;
        var followUp = output.Refine ? memory.Shopping : null;
        if (reads.Names.Length == 1 && !reads.Names.Contains(ReadPlan.Insights) && !reads.Names.Contains(ReadPlan.Wishes))
        {
            return await Reply(output.Details, language, followUp, ct);
        }
        return await Summary(output, language, followUp, prompt != null, ct);
    }

    private async Task<ConversationAnswer> Summary(ReadTools.Result output, string language,
        ShoppingPrompt? prompt, bool shopping, CancellationToken ct)
    {
        var summary = output.Summary;
        if (language != "en-IN" && languages.Enabled)
        {
            try
            {
                var translated = await languages.Translate(summary, "en-IN", language, ct);
                // Translation can drop a whole line of a compound answer. Retry each
                // section independently, retaining the original if any figures change.
                if (!SameFigures(summary, translated) && summary.Split('\n') is { Length: > 1 and <= 5 } sections)
                {
                    var localized = await Task.WhenAll(sections.Select(section =>
                        languages.Translate(section, "en-IN", language, ct)));
                    if (sections.Zip(localized).All(pair => SameFigures(pair.First, pair.Second)))
                    {
                        translated = string.Join("\n", localized);
                    }
                }
                if (SameFigures(summary, translated))
                {
                    summary = translated;
                }
                else
                {
                    language = "en-IN";
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or InvalidDataException or
                System.Text.Json.JsonException or OperationCanceledException)
            {
                language = "en-IN";
            }
        }
        // Speak the concise summary only. Source links and conditional terms remain verbatim in the transcript.
        var answer = output.Details.Length == 0 ? summary : SpeechRequest.WithEvidence(summary, output.Details);
        return new(language, new[] { answer }.ToAsyncEnumerable(), shopping, prompt);
    }

    internal static bool SameFigures(string original, string translated)
    {
        static IEnumerable<string> Figures(string value) =>
            Regex.Matches(InboxText.NormalizeDigits(value), @"[0-9]+(?:[.,][0-9]+)*").Select(m => m.Value);
        return Figures(original).SequenceEqual(Figures(translated));
    }

    private static string Limit(decimal value) => " under ₹" + value.ToString("0.##", CultureInfo.InvariantCulture);

    internal static ShoppingPrompt? Continue(ShoppingPrompt previous, NextTurn decision, decimal? cost)
    {
        if (decision.Action == "choose" && int.TryParse(decision.Detail, out var index) &&
            index > 0 && index <= previous.Options.Length)
        {
            decision = decision with
            {
                Detail = previous.Options[index - 1]
            };
        }
        var query = decision.Action switch
        {
            "choose" => previous.Resolve(decision.Detail),
            "browse" => previous.BrowseQuery(),
            "refine" => previous.BrowseQuery(decision.Detail),
            "retry" => previous.Product + previous.Limit,
            "cheaper" when cost > 0.01m => previous.Product + Limit(cost.Value - 0.01m),
            _ => null
        };
        return query == null ? null : ShoppingPrompt.Parse("Smart Buy: " + query);
    }

    private async Task<ConversationAnswer> Reply(string text, string language, ShoppingPrompt? prompt, CancellationToken ct)
    {
        // Translate only prose. Keep merchant evidence, prices, links and conditions verbatim.
        var headline = text.Split('\n')[0];
        if (language is not ("auto" or "en-IN") && languages.Enabled)
        {
            var facts = headline.Any(char.IsDigit) || headline.Contains('₹') || headline.Contains("http");
            var intro = facts ? "Here are the results. Check the details below." : headline;
            try
            {
                var translated = await languages.Translate(intro, "en-IN", language, ct);
                text = translated + (facts ? "\n" + text : text[headline.Length..]);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException or OperationCanceledException)
            {
                language = "en-IN";
            }
        }
        else
        {
            language = "en-IN";
        }
        return new(language, new[] { text }.ToAsyncEnumerable(), true, prompt);
    }
}
