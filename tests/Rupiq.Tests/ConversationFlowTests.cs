using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Infrastructure.Data;
using Xunit;

public class ConversationFlowTests
{
    internal sealed class Provider : HttpMessageHandler
    {
        public Queue<(string Name, object Args)> Responses { get; } = [];
        public List<object> ExtraCalls { get; } = [];
        public List<JsonElement> Inputs { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsoluteUri == "https://api.sarvam.ai/translate")
            {
                var label = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
                Assert.Equal("sarvam-translate:v1", label.GetProperty("model").GetString());
                Assert.DoesNotContain("₹", label.GetProperty("input").GetString());
                return new HttpResponseMessage { Content = JsonContent.Create(new { translated_text = "ଏ ମାସରେ ଖର୍ଚ୍ଚ" }) };
            }
            Assert.Equal("https://api.sarvam.ai/v2/chat/completions", request.RequestUri!.AbsoluteUri);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("sarvam-105b", body.GetProperty("model").GetString());
            Assert.Equal("required", body.GetProperty("tool_choice").GetString());
            var (name, args) = Responses.Dequeue();
            var tools = body.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString()).ToArray();
            Assert.Contains(name, tools);
            if (tools.Contains("next_turn"))
            {
                var receipt = JsonSerializer.Deserialize<JsonElement>(body.GetProperty("messages")[1].GetProperty("content").GetString()!).GetProperty("Receipt").GetBoolean();
                Assert.Equal(receipt ? ["next_turn"] : new[] { "next_turn", "search_products", "search_coupons", "get_wishlist", "compare_offers", "get_spending_insights" }, tools);
            }
            Inputs.Add(JsonSerializer.Deserialize<JsonElement>(body.GetProperty("messages")[1].GetProperty("content").GetString()!));
            var function = new
            {
                name,
                arguments = JsonSerializer.Serialize(args)
            };
            var message = new
            {
                tool_calls = new object[] { new { id = "call", function } }.Concat(ExtraCalls)
            };
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    choices = new[] { new { message } }
                })
            };
        }
    }

    internal static HttpClient Client(Provider provider)
    {
        var client = new HttpClient(provider) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        return client;
    }

    private sealed class FailingFactory : IDbContextFactory<RupiqDbContext>
    {
        public int Calls;
        public RupiqDbContext CreateDbContext()
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("Read failed");
        }
    }

    [Fact]
    public async Task FailedReadStopsBeforeCompositionAndSkipsUnrequestedTools()
    {
        using var http = new HttpClient();
        var factory = new FailingFactory();
        var tools = new ReadTools(Guid.NewGuid(), false, factory, new(http, new ConfigurationBuilder().Build()), DateOnly.FromDateTime(DateTime.Today));
        var composed = false;
        await Assert.ThrowsAnyAsync<Exception>(() => ConversationWorkflow.Run(new("Spending insights", []),
            (request, _) => Task.FromResult(new ConversationRoute(request, new([ReadPlan.Insights], "", ""))),
            (_, _) => throw new InvalidOperationException("Unexpected spending route"),
            (_, _) =>
            {
                composed = true;
                throw new InvalidOperationException("Unexpected composition");
            }, tools, null, default));
        Assert.Equal(1, factory.Calls);
        Assert.False(composed);
    }

    [Fact]
    public async Task EveryLocaleCanPlanSeveralReadTools()
    {
        using var provider = new Provider();
        using var client = Client(provider);
        var planner = new ConversationPlanner(client);
        foreach (var language in ChatLanguages.All.Keys)
        {
            provider.Responses.Enqueue(("compare_offers", new
            {
                product = "AirPods 4",
                stores = "Croma, Amazon",
                also = "search_coupons,get_spending_insights",
                language
            }));
            var decision = await planner.Decide(new("AirPods 4 की कीमत और कूपन बताएं", []),
                new(), default, ConversationFlow.CouponStores);
            Assert.Equal(language, decision.Language);
            Assert.Equal(new[] { "compare_offers", "search_coupons", "get_spending_insights" }, decision.Reads!.Names);
        }
    }

    [Fact]
    public async Task NativeReadsMergeAcrossLocalesWithoutExecutingAnEmptyClarification()
    {
        foreach (var language in ChatLanguages.All.Keys)
        {
            using var provider = new Provider();
            using var client = Client(provider);
            provider.Responses.Enqueue(("get_wishlist", new
            {
                product = "",
                stores = "",
                also = "coupons",
                language
            }));
            provider.ExtraCalls.Add(new
            {
                id = "b",
                function = new
                {
                    name = "get_spending_insights",
                    arguments = JsonSerializer.Serialize(new
                    {
                        product = "",
                        stores = "",
                        also = "",
                        language
                    })
                }
            });
            provider.ExtraCalls.Add(new
            {
                id = "c",
                function = new
                {
                    name = "next_turn",
                    arguments = JsonSerializer.Serialize(new
                    {
                        action = "ask",
                        detail = "",
                        language
                    })
                }
            });
            var decision = await new ConversationPlanner(client).Decide(new("Wishlist, coupons and spending", [], Language: language), new(), default);
            Assert.Equal(new[] { ReadPlan.Wishes, ReadPlan.Coupons, ReadPlan.Insights }, decision.Reads!.Names);
            Assert.Equal(language, decision.Language);
        }
    }

    [Theory]
    [InlineData("get_wishlist", "")]
    [InlineData("delete_wishlist", "")]
    [InlineData("search_products", "invented")]
    [InlineData("compare_offers", "")]
    public async Task RejectUnsafeOrDuplicatePlanBeforeRunningReads(string also, string product)
    {
        using var provider = new Provider();
        using var client = Client(provider);
        provider.Responses.Enqueue(("get_wishlist", new
        {
            product,
            stores = "",
            also,
            language = "en-IN"
        }));
        var decision = await new ConversationPlanner(client).Decide(new("show wishlist", []), new(), default);
        Assert.Equal("invalid", decision.Action);
    }

    [Fact]
    public void OnlyConfirmedCostsAffectThisMonthsProjection()
    {
        var today = new DateOnly(2026, 12, 10);
        ExpenseItem[] items = [new(Guid.NewGuid(), "Cafe", "Dining", 10000, today),
            new(Guid.NewGuid(), "Cafe", "Dining", 45000, today.AddMonths(-1))];
        var report = ReadTools.Insights(items, today, true, 299.99m);
        Assert.Contains("₹399.99", report);
        Assert.Contains("₹10.", report);
        Assert.Contains("couldn’t verify", ReadTools.Insights(items, today, true, null));
        Assert.True(LanguageService.SameFigures("₹399.99", "₹३९९.९९"));
        Assert.False(LanguageService.SameFigures("₹399.99", "₹399"));
    }

    [Fact]
    public async Task AllLocalesCanAskAndKeepContextWithoutSendingThreadOrReceiptIds()
    {
        using var provider = new Provider();
        using var client = Client(provider);
        var planner = new ConversationPlanner(client);
        foreach (var language in ChatLanguages.All.Keys)
        {
            provider.Responses.Enqueue(("next_turn", new
            {
                action = "ask",
                detail = "Which item?",
                language
            }));
            var request = new ChatRequest("Which one?", [new("Show my receipt", "Which receipt?")],
                Guid.NewGuid(), language, Guid.NewGuid());
            var decision = await planner.Decide(request, new(), default);
            Assert.Equal(new NextTurn("ask", "Which item?", language), decision);
            var input = provider.Inputs.Last();
            Assert.True(input.GetProperty("Receipt").GetBoolean());
            Assert.Equal("Which receipt?", input.GetProperty("History")[0].GetProperty("Answer").GetString());
            Assert.False(input.TryGetProperty("ReceiptId", out _));
            Assert.False(input.TryGetProperty("ThreadId", out _));
        }
    }

    [Fact]
    public async Task CouponSearchUsesOnlyCatalogStoresAndLocalAmountsAcrossLocales()
    {
        using var provider = new Provider();
        using var client = Client(provider);
        var planner = new ConversationPlanner(client);
        var card = new CouponCard(Guid.NewGuid(), "Croma", "Shopping", "AUDIO", 20, 50000, 10000,
            new DateOnly(2030, 1, 1), false, false, "", 0, "private email");
        CouponCard[] cards = [card, card with { Merchant = "Myntra", Code = "FASHION" },
            card with { Merchant = "Amazon", Code = "OLD", Expired = true },
            card with { Merchant = "Amazon", Code = "USED", Redeemed = true },
            card with { Merchant = "Amazon", Code = "HIGH", MinimumMinor = 90000 }];
        foreach (var language in ChatLanguages.All.Keys)
        {
            provider.Responses.Enqueue(("next_turn", new
            {
                action = "coupons",
                detail = "Amazon, Croma",
                language
            }));
            var request = new ChatRequest("₹८०० के इयरफ़ोन के लिए कोई कूपन?", [], Language: language);
            var decision = await planner.Decide(request, new(), default, ConversationFlow.CouponStores);
            Assert.Equal("coupons", decision.Action);
            Assert.Equal(language, decision.Language);
            Assert.Equal("Shopping", provider.Inputs.Last().GetProperty("CouponStores").GetProperty("Croma").GetString());
            var result = SmartBuy.SearchCoupons(cards, request.Question, true, decision.Detail);
            Assert.Contains("AUDIO", result);
            Assert.Contains("Save ₹100. Pay ₹700", result);
            Assert.DoesNotContain("Myntra", result);
            Assert.DoesNotContain("Amazon", result);
        }
        Assert.Contains("No eligible", SmartBuy.SearchCoupons(cards, "offers", true, "NONE"));
    }

    [Theory]
    [InlineData("coupons", "Croma, invented")]
    [InlineData("ask", "You spent ₹5000. Correct?")]
    [InlineData("ask", "Enter your password?")]
    [InlineData("shop", "invented product")]
    [InlineData("choose", "100")]
    [InlineData("execute", "")]
    public async Task RejectInvalidDecisions(string action, string detail)
    {
        using var provider = new Provider();
        using var client = Client(provider);
        provider.Responses.Enqueue(("next_turn", new
        {
            action,
            detail,
            language = "en-IN"
        }));
        var decision = await new ConversationPlanner(client).Decide(new("help", []), new(), default);
        Assert.Equal("unavailable", decision.Action);
    }

    [Fact]
    public async Task SwitchChannelsKeepBudgetAndLeaveShoppingForReceipt()
    {
        using var provider = new Provider();
        using var client = Client(provider);
        using var store = new TestConversationStore();
        var ledger = new Ledger();
        await using var db = new RupiqDbContext(new DbContextOptionsBuilder<RupiqDbContext>().Options);
        ConversationFlow Channel() => new(new(client), new(client), new(client), new(client), store,
            ledger, db, new(client, new ConfigurationBuilder().Build()), new InboxExtractionTests.Factory(new DbContextOptionsBuilder<RupiqDbContext>().Options));
        var id = Guid.NewGuid();
        provider.Responses.Enqueue(("next_turn", new
        {
            action = "shop",
            detail = "tent",
            language = "en-IN"
        }));
        provider.Responses.Enqueue(("discover", new
        {
            action = "ask",
            question = "How many people?",
            options = "2 person|4 person"
        }));
        var first = await Channel().Answer(new("I want to buy a tent under ₹5000", [], ThreadId: id), null, default);
        Assert.Equal("How many people?", await first.Stream.SingleAsync());
        var prior = store.Get(ledger.Id, id).Shopping!;
        Assert.Equal(" under ₹5000", prior.Limit);
        Assert.Equal("tent 4 person available models", ConversationFlow.Continue(prior, new("choose", "2"), null)!.Product);
        Assert.Null(store.Get(Guid.NewGuid(), id).Shopping);
        Assert.Null(store.Get(ledger.Id, Guid.NewGuid()).Shopping);
        provider.Responses.Enqueue(("next_turn", new
        {
            action = "ask",
            detail = "कितने लोगों के लिए?",
            language = "hi-IN"
        }));
        var follow = await Channel().Answer(new("हाँ", [], Language: "hi-IN", ThreadId: id), null, default);
        Assert.Equal("कितने लोगों के लिए?", await follow.Stream.SingleAsync());
        Assert.Equal("tent", provider.Inputs.Last().GetProperty("Shopping").GetProperty("Product").GetString());
        provider.Responses.Enqueue(("next_turn", new
        {
            action = "proceed",
            detail = "",
            language = "en-IN"
        }));
        var receipt = await Channel().Answer(new("show receipt", [], Guid.NewGuid(), "en-IN", id),
            new("Market", new(2026, 12, 3), 12345, "Dining", true), default);
        Assert.Contains("123.45", await receipt.Stream.SingleAsync());
        Assert.Null(store.Get(ledger.Id, id).Shopping);
    }

    [Fact]
    public async Task ClarificationSurvivesAShortReplyWithoutReplayingClientHistory()
    {
        using var provider = new Provider();
        using var client = Client(provider);
        using var store = new TestConversationStore();
        await using var db = new RupiqDbContext(new DbContextOptionsBuilder<RupiqDbContext>().Options);
        var flow = new ConversationFlow(new(client), new(client), new(client), new(client), store,
            new Ledger(), db, new(client, new ConfigurationBuilder().Build()), new InboxExtractionTests.Factory(new DbContextOptionsBuilder<RupiqDbContext>().Options));
        var id = Guid.NewGuid();
        provider.Responses.Enqueue(("next_turn", new
        {
            action = "ask",
            detail = "Are you saving for a purchase?",
            language = "en-IN"
        }));
        await flow.Answer(new("Help me save", [], ThreadId: id), null, default);
        provider.Responses.Enqueue(("next_turn", new
        {
            action = "ask",
            detail = "What are you saving for?",
            language = "en-IN"
        }));
        var follow = await flow.Answer(new("yes", [], ThreadId: id), null, default);
        Assert.Equal("What are you saving for?", await follow.Stream.SingleAsync());
        var history = provider.Inputs.Last().GetProperty("History");
        Assert.Equal("Help me save", history[0].GetProperty("Question").GetString());
        Assert.Equal("Are you saving for a purchase?", history[0].GetProperty("Answer").GetString());
    }

    [Fact]
    public void CheaperUsesOnlyKnownCostAndModelSelectionKeepsBudget()
    {
        var previous = new ShoppingPrompt("tent available models", " under ₹5000") { Models = ["Tent Alpine", "Tent Peak"] };
        Assert.Null(ConversationFlow.Continue(previous, new("cheaper"), null));
        Assert.Equal(" under ₹2499.99", ConversationFlow.Continue(previous, new("cheaper"), 2500)!.Limit);
        var selected = ConversationFlow.Continue(previous, new("choose", "2"), null)!;
        Assert.Equal("Tent Peak", selected.Product);
        Assert.Equal(previous.Limit, selected.Limit);
    }

    [Theory]
    [InlineData("What kind of equipment are you comparing?", true)]
    [InlineData("Would you pay ₹420?", false)]
    [InlineData("Send your PIN?", false)]
    [InlineData("Visit https://example.com", false)]
    public async Task FollowUpsCannotSupplyPricesOrCollectSecrets(string question, bool safe)
    {
        using var provider = new Provider();
        provider.Responses.Enqueue(("follow_up", new
        {
            question
        }));
        using var client = new HttpClient(provider) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        var result = await new ConversationPlanner(client).FollowUp("equipment", "en-IN", true, default);
        Assert.Equal(safe ? question : null, result);
        Assert.Equal("equipment", Assert.Single(provider.Inputs).GetProperty("input").GetString());
    }

    [Theory]
    [InlineData("How many months are left?", true)]
    [InlineData("What is the target amount?", false)]
    [InlineData("What price and how many months?", false)]
    public async Task GeneratedQuestionCannotReplaceKnownGoalFields(string question, bool valid)
    {
        using var provider = new Provider();
        provider.Responses.Enqueue(("follow_up", new
        {
            question
        }));
        using var client = Client(provider);
        var result = await ConversationQuestions.Ask(client, "months to save", "en-IN", false, default, fields: true);
        Assert.Equal(valid ? question : null, result);
    }

    [Fact]
    public async Task SingleSearchSpeaksTheHeadlineAndOffersScopedBrowsing()
    {
        using var client = new HttpClient();
        using var store = new TestConversationStore();
        var options = new DbContextOptionsBuilder<RupiqDbContext>().Options;
        await using var db = new RupiqDbContext(options);
        var flow = new ConversationFlow(new(client), new(client), new(client), new(client), store,
            new Ledger(), db, new(client, new ConfigurationBuilder().Build()), new InboxExtractionTests.Factory(options));
        var memory = new SpendingContext();
        var prompt = new ShoppingPrompt("Samsung TV", " under ₹30000");
        var plan = new ReadPlan([ReadPlan.Products], prompt.Product, "");
        var report = SmartBuy.CompareOffers([], [], default).Split('\n', 2);
        var result = await flow.Present(plan, new(report[0], report[1], null, true, [], true), prompt, memory, "en-IN", default);
        var answer = await result.Stream.SingleAsync();
        Assert.Contains("No verified local price", SpeechRequest.FromReply(answer, result.Language).Text);
        Assert.Equal(2, answer.Split("Bengaluru").Length);
        Assert.Contains(ShoppingPrompt.Browse, result.Prompt!.Options);
        foreach (var yes in new[] { "Yes", "हाँ", "ହଁ", "ಹೌದು", "ஆம்", "అవును", "ہاں", "হ্যাঁ" })
        {
            var turn = await new ConversationPlanner(client).Decide(new(yes, []), memory, default);
            Assert.Equal("browse", turn.Action);
            var next = ConversationFlow.Continue(memory.Shopping!, turn, null);
            Assert.Equal("Samsung TV available models", next!.Product);
            Assert.Equal(prompt.Limit, next.Limit);
        }
        var unavailable = await flow.Present(plan, new("Search unavailable", "", null, false, []), prompt, memory, "en-IN", default);
        Assert.Equal("Search unavailable", await unavailable.Stream.SingleAsync());
        Assert.Null(memory.Shopping!.Plan);
    }
}
