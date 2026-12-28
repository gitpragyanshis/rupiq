using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.RegularExpressions;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Infrastructure.Data;

internal record ConversationAnswer(string Language, IAsyncEnumerable<string> Stream, bool Shopping = false, ShoppingPrompt? Prompt = null);

internal sealed class ConversationFlow(ConversationPlanner planner, ShoppingIntentResolver discovery, SpendingChat spending,
    LanguageService languages, IConversationStore store, Ledger ledger, RupiqDbContext db, DealFinder finder,
    IDbContextFactory<RupiqDbContext> factory)
{
    // Public taxonomy only. No saved coupons or email bodies are needed for intent resolution.
    internal static readonly IReadOnlyDictionary<string, string> CouponStores =
        CouponStore.Merchants.ToDictionary(m => m.Name, m => m.Category);

    public async Task<ConversationAnswer> Answer(ChatRequest request, ReceiptFacts? receipt, CancellationToken ct,
        Action<string, DealFinder.Listing[], DateTimeOffset>? capture = null, Func<string, CancellationToken, Task>? preview = null,
        string? voiceLanguage = null)
    {
        var turn = await store.Begin(ledger.Id, request.ThreadId, ct);
        try
        {
            var memory = turn.Memory;
            if (voiceLanguage != null && request.Language == "auto")
            {
                request = request with
                {
                    Language = ChatLanguages.VoiceLanguage(request.Question, voiceLanguage, memory.LastLanguage)
                };
            }
            var answer = await Run(request, receipt, memory, ct, capture, preview);
            return answer with
            {
                Stream = Complete(answer.Stream, turn, ct)
            };
        }
        catch
        {
            await turn.DisposeAsync();
            throw;
        }
    }

    private static async IAsyncEnumerable<string> Complete(IAsyncEnumerable<string> stream, ConversationTurn turn,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await using (turn)
        {
            await foreach (var chunk in stream.WithCancellation(ct))
            {
                yield return chunk;
            }
            ct.ThrowIfCancellationRequested();
            await turn.Commit();
        }
    }

    private Task<ConversationAnswer> Run(ChatRequest request, ReceiptFacts? receipt, SpendingContext memory, CancellationToken ct,
        Action<string, DealFinder.Listing[], DateTimeOffset>? capture, Func<string, CancellationToken, Task>? preview)
    {
        var tools = new ReadTools(ledger.Id, ledger.Sample, factory, finder, DateOnly.FromDateTime(DateTime.Today));
        return WorkflowTrace.Measure("workflow.conversation", () => ConversationWorkflow.Run(request,
            (input, token) => Route(input, receipt, memory, token),
            // Spending can stream after the workflow executor has disposed its token.
            (input, _) => Spend(input, receipt, memory, ct),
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
        if (memory.Shopping == null && memory.PendingReceipt == request.ReceiptId &&
            memory.PendingQuestion is { } clarification && ConversationPlanner.ConfirmsEcho(clarification, request.Question))
        {
            memory.PendingQuestion = null;
            return new ConversationRoute(request with
            {
                Question = clarification.Question,
                Language = request.Language == "auto" ? clarification.Language : request.Language
            });
        }
        memory.PendingQuestion = null;
        memory.PendingReceipt = request.ReceiptId;
        var text = request.Question.Trim();
        if (request.Language == "auto" && (memory.HasItemLabels || memory.Shopping != null) &&
            ChatLanguages.DominantScriptLanguage(text) is { } detected)
        {
            request = request with
            {
                Language = detected
            };
        }
        var previous = receipt == null ? memory.Shopping : null;
        var language = request.Language == "auto" ? ChatLanguages.FollowUpLanguage(text, memory.LastLanguage) ?? "auto" : request.Language;
        var prompt = receipt == null ? ShoppingPrompt.Parse(text) : null;
        var direct = false;
        ReadPlan? reads = null;
        var pendingReads = memory.PendingReads;
        memory.PendingReads = null;
        if (receipt == null && previous == null && memory.IsGoalRequest(text))
        {
            memory.ClearItemLabels();
            memory.LastKnownCost = null;
            return new ConversationRoute(request with
            {
                Language = request.Language == "auto" ? "en-IN" : request.Language
            });
        }
        if (prompt != null)
        {
            memory.ClearItemLabels();
        }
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
            if (decision.Action == "item")
            {
                return new ConversationRoute(request with
                {
                    Language = language
                }, SelectedItem: decision.Detail);
            }
            if (decision.Action != "ask")
            {
                memory.ClearItemLabels();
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
                var followUp = await planner.FollowUp(text, language, false, ct);
                return new ConversationAnswer(language == "auto" ? "en-IN" : language,
                    new[] { followUp ?? "Request could not be verified." }.ToAsyncEnumerable());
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
                    return await Refine(previous, language, ct);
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
                memory.PendingReads = pendingReads;
                return await Refine(previous, language, ct);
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
            if (plan.Action == "ask")
            {
                var asking = prompt with
                {
                    Plan = plan
                };
                memory.PendingReads = reads;
                memory.Shopping = asking;
                memory.LastKnownCost = null;
                return new ConversationAnswer(language, new[] { plan.Question }.ToAsyncEnumerable(), true, asking);
            }
            // A short family name can be misclassified as exact. Explicit model selections bypass this step.
            var family = prompt.NeedsDetails && !prompt.Product.Any(char.IsDigit) &&
                !ShoppingPrompt.WantsLatest(prompt.Product) && prompt.Product.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 2;
            if (plan.Action == "browse" || prompt.Explore || family || (plan.Action == "unavailable" && prompt.NeedsDetails))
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
        var result = await spending.Localized(route.Request!, tools, ct, route.SelectedItem);
        return new(result.Language, result.Stream);
    }

    private async Task<ConversationAnswer> Finish(ConversationRoute route, SpendingContext memory, ReadTools tools, CancellationToken ct)
    {
        var language = route.Request!.Language;
        var prompt = route.Prompt;
        var reads = route.Reads!;
        var output = tools.Combine(reads, route.Request.Question.Trim(), prompt);
        return await Present(reads, output, prompt, memory, language, ct);
    }

    internal async Task<ConversationAnswer> Present(ReadPlan reads, ReadTools.Result output, ShoppingPrompt? prompt,
        SpendingContext memory, string language, CancellationToken ct)
    {
        if (output.OfferBrowse && prompt != null &&
            await planner.FollowUp(prompt.Product, "en-IN", true, ct) is { } question)
        {
            output = output with
            {
                Summary = output.Summary + " " + question
            };
        }
        memory.LastKnownCost = output.Cost;
        memory.Shopping = prompt == null ? null : prompt with
        {
            Models = output.Models,
            Plan = output.OfferBrowse ? new("offer_browse", output.Summary.Split('\n')[0], []) : null
        };
        memory.PendingReads = output.Refine ? reads : null;
        var followUp = output.Refine ? memory.Shopping : null;
        if (reads.Names is [ReadPlan.Coupons])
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
                if (!LanguageService.SameFigures(summary, translated) && summary.Split('\n') is { Length: > 1 and <= 5 } sections)
                {
                    var localized = await Task.WhenAll(sections.Select(section =>
                        languages.Translate(section, "en-IN", language, ct)));
                    if (sections.Zip(localized).All(pair => LanguageService.SameFigures(pair.First, pair.Second)))
                    {
                        translated = string.Join("\n", localized);
                    }
                }
                if (LanguageService.SameFigures(summary, translated))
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

    private async Task<ConversationAnswer> Refine(ShoppingPrompt previous, string language, CancellationToken ct)
    {
        var locale = language == "auto" ? "en-IN" : language;
        var question = previous.Plan?.Question ??
            await planner.FollowUp(previous.Product, locale, false, ct) ?? "Product selection required.";
        return new(locale, new[] { question }.ToAsyncEnumerable(), true, previous);
    }

    private async Task<ConversationAnswer> Reply(string text, string language, ShoppingPrompt? prompt, CancellationToken ct)
    {
        // Translate only prose. Keep merchant evidence, prices, links and conditions verbatim.
        var headline = text.Split('\n')[0];
        if (language is not ("auto" or "en-IN") && languages.Enabled)
        {
            var facts = headline.Any(char.IsDigit) || headline.Contains('₹') || headline.Contains("http");
            if (facts)
            {
                return new("en-IN", new[] { text }.ToAsyncEnumerable(), true, prompt);
            }
            try
            {
                var translated = await languages.Translate(headline, "en-IN", language, ct);
                if (!LanguageService.SameFigures(headline, translated))
                {
                    throw new InvalidDataException();
                }
                text = translated + text[headline.Length..];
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
