using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Xunit;

public class ItemLookupTests
{
    private const string Question = "ଆଉ କାଫେରେ କେତେ ଖର୍ଚ୍ଚ ହେଇଛି ଦୋସାରେ?";
    private static readonly DateOnly Today = new(2026, 12, 26);

    private sealed class Reader : ISpendingReader
    {
        public Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct) =>
            Task.FromResult<ExpenseItem[]>(from <= Today && Today <= through ?
            [
                new(Guid.NewGuid(), "Mango Leaf Cafe", "Dining", 28925, Today,
                    [new("Masala dosa", 22925), new("Filter coffee", 6000)]),
                new(Guid.NewGuid(), "Other shop", "Dining", 9900, Today, [new("Steak", 9900)])
            ] : []);
    }

    [Theory]
    [InlineData("ଆଉ ଟୋଲ ପାଇଁ କେତେ ଖର୍ଚ୍ଚ ହେଲା?", "od-IN")]
    [InlineData("और लस्सी पर कितना खर्च हुआ?", null)]
    [InlineData("How much for ଟୋଲ?", null)]
    public void OnlyDistinctDominantScriptsOverrideModelDetection(string text, string? expected)
    {
        Assert.Equal(expected, ChatLanguages.DominantScriptLanguage(text));
    }

    [Fact]
    public async Task EnglishPurchaseQuestionRespectsExplicitLanguageOverAutoDetection()
    {
        using var client = new HttpClient();
        var planner = new ConversationPlanner(client);
        var context = new SpendingContext { LastLanguage = "hi-IN" };
        var request = new ChatRequest("What did I buy at Uber this month?", []);
        Assert.Equal("en-IN", (await planner.Decide(request, context, default)).Language);
        Assert.Equal("hi-IN", (await planner.Decide(request with
        {
            Language = "hi-IN"
        }, context, default)).Language);
    }

    [Theory]
    [InlineData("cafe")]
    [InlineData("Mango Cafe")]
    [InlineData("Mango Leaf Cafe")]
    public async Task NamedItemUsesOnlyMatchingLines(string merchant)
    {
        using var client = new HttpClient();
        var request = new ChatRequest($"How much did I spend on dosa at {merchant}?", [], Language: "en-IN");
        Assert.Equal("proceed", (await new ConversationPlanner(client).Decide(request, new(), default)).Action);
        var reply = await new SpendingChat(client).Localized(request, new(new Reader(), Today, null), default);
        var answer = await reply.Stream.SingleAsync();
        var spoken = SpeechRequest.FromReply(answer, reply.Language).Text;
        Assert.Contains("Masala dosa", spoken);
        Assert.Contains("₹229.25", spoken);
        Assert.Contains("Mango Leaf Cafe", spoken);
        Assert.DoesNotContain("₹289.25", answer);
        Assert.DoesNotContain("coffee", answer);
    }

    [Fact]
    public async Task WholeWordsOnly()
    {
        var tools = new SpendingTools(new Reader(), Today, null);
        var answer = await tools.Report("items", "2026-12-01", "2026-12-26", "", "", 10, default, "tea");
        Assert.DoesNotContain("₹99", answer);
    }

    [Fact]
    public void ConfirmationOnlyResumesAnEcho()
    {
        var pending = new ChatTurn(Question, Question.Split(' ', 2)[1], "od-IN");
        Assert.True(ConversationPlanner.ConfirmsEcho(pending, "Han."));
        Assert.False(ConversationPlanner.ConfirmsEcho(pending, "My coupons"));
        Assert.False(ConversationPlanner.ConfirmsEcho(pending with
        {
            SmartBuy = true
        }, "yes"));
        Assert.False(ConversationPlanner.ConfirmsEcho(pending with
        {
            Answer = "Which month?"
        }, "yes"));
    }

    [Fact]
    public async Task AllLocalesSelectFromDisplayedLabelsWithoutSendingAmounts()
    {
        foreach (var locale in ChatLanguages.All.Keys)
        {
            using var provider = new ConversationFlowTests.Provider();
            using var client = ConversationFlowTests.Client(provider);
            var memory = new SpendingContext();
            var tools = new SpendingTools(new Reader(), Today, null, memory);
            await tools.Report("items", "2026-12-01", "2026-12-26", "", "Cafe", 10, default);
            provider.Responses.Enqueue(("select_item", new
            {
                index = "1",
                language = locale
            }));
            var request = new ChatRequest("And the dosa?", [], Language: locale);
            var choice = await new ConversationPlanner(client).Decide(request, memory, default);
            Assert.Equal("item", choice.Action);
            Assert.Equal("Masala dosa", choice.Detail);
            Assert.Equal(locale, choice.Language);
            var input = Assert.Single(provider.Inputs);
            Assert.DoesNotContain("22925", input.ToString());
            Assert.DoesNotContain("Steak", input.ToString());
            if (ChatLanguages.CanSpeak(locale))
            {
                var response = await new SpendingChat(client).Localized(request, tools, default, choice.Detail);
                var speech = SpeechRequest.FromReply(await response.Stream.SingleAsync(), locale);
                Assert.Contains("₹229.25", speech.Text);
                Assert.DoesNotContain("₹289.25", speech.Text);
            }
        }
    }

    private sealed class VariantsReader : ISpendingReader
    {
        public Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct) =>
            Task.FromResult<ExpenseItem[]>([new(Guid.NewGuid(), "Shop", "Shopping", 30000, Today,
                [new("Cotton socks", 10000), new("Ankle socks", 20000)])]);
    }

    [Fact]
    public async Task AmbiguousVariantNeedsClarificationAndInvalidIndexCannotSelect()
    {
        using var provider = new ConversationFlowTests.Provider();
        using var client = ConversationFlowTests.Client(provider);
        var memory = new SpendingContext();
        var tools = new SpendingTools(new VariantsReader(), Today, null, memory);
        await tools.Report("items", "2026-12-01", "2026-12-26", "", "Shop", 10, default);
        var planner = new ConversationPlanner(client);
        provider.Responses.Enqueue(("select_item", new
        {
            index = "1",
            language = "en-IN"
        }));
        var choice = await planner.Decide(new("How much for socks?", []), memory, default);
        Assert.Equal("ask", choice.Action);
        Assert.Contains("Cotton socks", choice.Detail);
        Assert.Contains("Ankle socks", choice.Detail);
        provider.Responses.Enqueue(("select_item", new
        {
            index = "3",
            language = "en-IN"
        }));
        provider.Responses.Enqueue(("next_turn", new
        {
            action = "proceed",
            detail = "",
            language = "en-IN"
        }));
        Assert.Equal("proceed", (await planner.Decide(new("Last month?", []), memory, default)).Action);
    }
}
