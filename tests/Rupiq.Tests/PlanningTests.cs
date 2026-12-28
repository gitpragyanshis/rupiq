using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Xunit;

public class PlanningTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);
    private sealed class Reader : ISpendingReader
    {
        public Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct)
        {
            ExpenseItem[] rows = [
                new(Guid.NewGuid(),"ସାହୁ ଷ୍ଟୋର","Groceries",85050,Today),
                new(Guid.NewGuid(),"ಶ್ರೀ ಅಂಗಡಿ","Groceries",37550,Today.AddDays(-1)),
                new(Guid.NewGuid(),"शर्मा किराना","Groceries",64225,Today.AddDays(-2)),
                new(Guid.NewGuid(),"లక్ష్మి స్టోర్స్","Groceries",28575,Today.AddDays(-3)),
                new(Guid.NewGuid(),"Market","Groceries",793500,Today.AddDays(-4)),
                new(Guid.NewGuid(),"Cafe","Dining",100000,Today.AddMonths(-1)),
                new(Guid.NewGuid(),"Shop","Groceries",322500,Today.AddMonths(-1)),
                new(Guid.NewGuid(),"Other","Groceries",60000,new(2026,11,29))
            ];
            return Task.FromResult(rows.Where(x => x.SpentOn >= from && x.SpentOn <= through).ToArray());
        }
    }

    private static async Task<string> Ask(SpendingContext memory, string text)
    {
        using var client = new HttpClient();
        var chat = new SpendingChat(client);
        return await chat.Reply(new(text, []), new(new Reader(), Today, null, memory), default).SingleAsync();
    }

    [Fact]
    public async Task CalculatorHandoffKeepsModelDigitsSeparateFromPrice()
    {
        var memory = new SpendingContext();
        const string question = "Help me save for Phone 16 Pro costing ₹25000.01";
        Assert.True(memory.IsGoalRequest(question));
        Assert.False(memory.IsGoalRequest(question + " and buy it"));
        await Ask(memory, question);
        Assert.Equal(2500001, memory.Goal!.Price);
        Assert.True(memory.IsGoalRequest("5 months"));
        await Ask(memory, "5 months");
        Assert.Equal(5, memory.Goal.Months);
        Assert.Equal(2500001, memory.Goal.Price);
    }

    [Theory]
    [InlineData("Sahu Store", "ସାହୁ ଷ୍ଟୋର", "850.50")]
    [InlineData("Sri Angadi", "ಶ್ರೀ ಅಂಗಡಿ", "375.50")]
    [InlineData("Sharma Kirana", "शर्मा किराना", "642.25")]
    [InlineData("Lakshmi Stores", "లక్ష్మి స్టోర్స్", "285.75")]
    public async Task Aliases(string merchant, string spelling, string expected)
    {
        using var client = new HttpClient();
        var tools = new SpendingTools(new Reader(), Today, null) { Spellings = (_, _) => Task.FromResult(new[] { spelling }) };
        var result = await new SpendingChat(client).Reply(new("How much did I spend at " + merchant + "?", []), tools, default).SingleAsync();
        Assert.Contains(expected, result);
    }

    [Fact]
    public async Task OdiaBreakdownKeepsNovemberAndSpeaksTheLeadingCategories()
    {
        using var client = new HttpClient(new Translation("Unexpected translation")) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        var chat = new SpendingChat(client);
        var memory = new SpendingContext();
        foreach (var question in new[] { "ଲାଷ୍ଟ ମାସରେ ମୋର କେଉଁଠି କେତେ ଖର୍ଚ୍ଚ ହେଇଛି?", "ବ୍ରେକ୍ ଡାଉନ୍ ଦିଅ କେତେ ଖର୍ଚ୍ଚ ହେଇଛି ।" })
        {
            var reply = await chat.Localized(new(question, [], Language: "od-IN"), new(new Reader(), Today, null, memory), default);
            var text = await reply.Stream.SingleAsync();
            var spoken = SpeechRequest.FromReply(text, reply.Language).Text;
            Assert.Contains("Groceries", spoken);
            Assert.Contains("₹4,825", spoken);
            Assert.Contains("79.3%", spoken);
            Assert.Contains("₹1,000", spoken);
            Assert.Contains("₹3,825.00", text);
            Assert.DoesNotContain("Dec", text);
        }
    }

    [Theory]
    [InlineData("Breakdown")]
    [InlineData("On what I spent?")]
    [InlineData("What did I spend it on?")]
    [InlineData("And on what?")]
    [InlineData("Break that down")]
    public async Task VoiceBreakdownKeepsLastMonthAcrossRequests(string followUp)
    {
        using var store = new TestConversationStore();
        var user = Guid.NewGuid();
        var thread = Guid.NewGuid();
        Assert.Contains("₹4,825.00", await Ask(store.Get(user, thread), "How much I spent last month?"));
        var answer = await Ask(store.Get(user, thread), followUp);
        Assert.Contains("Groceries · ₹3,825.00", answer);
        Assert.Contains("Dining · ₹1,000.00", answer);
        Assert.DoesNotContain("Dec", answer);
        var current = await Ask(store.Get(user, thread), "What about this month?");
        Assert.Contains("Groceries · ₹10,089.00", current);
        Assert.DoesNotContain("Nov", current);
    }

    [Fact]
    public async Task BreakdownKeepsCategoryAndAllowsExplicitPeriod()
    {
        var state = new SpendingContext();
        await Ask(state, "How much did I spend on groceries last month?");
        var filtered = await Ask(state, "On what I spent?");
        Assert.Contains("Shop · ₹3,225.00", filtered);
        Assert.DoesNotContain("Cafe", filtered);
        Assert.Contains("₹10,089.00", await Ask(state, "What did I spend it on this month?"));
    }

    [Fact]
    public async Task ScopedFollowUpsAndBudget()
    {
        using var store = new TestConversationStore();
        var user = Guid.NewGuid();
        var thread = Guid.NewGuid();
        var state = store.Get(user, thread);
        Assert.Contains("10,089", await Ask(state, "How much did I spend on groceries this month?"));
        var answer = await Ask(store.Get(user, thread), "How can I reduce that by 20%?");
        Assert.Contains("2,017.80", answer);
        Assert.Contains("8,071.20", answer);
        Assert.Contains("24,213.60", answer);
        Assert.Contains("category or merchant", await Ask(store.Get(Guid.NewGuid(), thread), "Reduce that by 20%"));
        Assert.Contains("category or merchant", await Ask(store.Get(user, Guid.NewGuid()), "Reduce that by 20%"));
        Assert.Contains("3,225.00", await Ask(state, "How does that compare to last month?"));
        Assert.Contains("3,825.00", await Ask(state, "What about last month?"));
    }

    [Fact]
    public async Task CameraGoalUsesHistoryAndActualDining()
    {
        var state = new SpendingContext();
        Assert.Contains("price", await Ask(state, "Suggest me to how to save money to buy camera"));
        Assert.Contains("months", await Ask(state, "₹60,000"));
        var plan = await Ask(state, "12 months");
        Assert.Contains("camera", plan);
        Assert.Contains("₹5,000.00", plan);
        Assert.Contains("Dining", plan);
        Assert.Contains("₹4,800.00", plan);
        Assert.Contains("₹4,000.00", await Ask(state, "I already saved ₹12,000"));
        Assert.Contains("₹333.34", await Ask(new(), "Help me save for a camera worth ₹1000 in 3 months"));
    }

    [Fact]
    public async Task RecentUsesDatesInsteadOfAmounts()
    {
        var reply = await Ask(new(), "Show me my recent grocery purchases");
        Assert.True(reply.IndexOf("850.50", StringComparison.Ordinal) < reply.IndexOf("7,935", StringComparison.Ordinal));
        Assert.Contains("375.50", reply);
    }

    [Fact]
    public async Task LeapMonthComparisonClipsBothSides()
    {
        using var client = new HttpClient();
        var result = await new SpendingChat(client).Reply(new("Compare with last month", []),
            new(new Reader(), new(2024, 3, 31), null), default).SingleAsync();
        Assert.Contains("29 Feb 2024", result);
        Assert.Contains("29 Mar 2024", result);
    }

    [Fact]
    public async Task BudgetChecksAndRounding()
    {
        var state = new SpendingContext();
        Assert.Contains("₹89.00", await Ask(state, "My grocery budget is ₹10,000"));
        Assert.Contains("₹1,008.90", await Ask(state, "Reduce that by 10%"));
        Assert.Contains("₹333.34", await Ask(state, "Help me save for a camera worth ₹1000 in 3 months"));
        Assert.Contains("₹250.00", await Ask(state, "What about 4 months?"));
    }

    private sealed class Translation(string input) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.sarvam.ai/translate", request.RequestUri!.AbsoluteUri);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            var text = body.GetProperty("input").GetString()!;
            Assert.DoesNotContain("₹", text);
            var translated = body.GetProperty("target_language_code").GetString() == "en-IN" ? input : text;
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    translated_text = translated
                })
            };
        }
    }

    [Fact]
    public async Task BreakdownPreservesAmountsAndPeriodAcrossAllChatLanguages()
    {
        foreach (var language in ChatLanguages.All.Keys)
        {
            var state = new SpendingContext();
            await Ask(state, "How much did I spend last month?");
            using var client = new HttpClient(new Translation("Give me a breakdown of how much I spent")) { BaseAddress = SarvamBills.Endpoint };
            client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
            var query = language == "en-IN" ? "Give me a breakdown of how much I spent" : "विवरण";
            var result = await new SpendingChat(client).Localized(new(query, [], Language: language), new(new Reader(), Today, null, state), default);
            var text = await result.Stream.SingleAsync();
            Assert.Equal(language, result.Language);
            Assert.Contains("₹4,825", text);
            Assert.Contains("Groceries · ₹3,825.00 · 79.3%", text);
            Assert.Contains("Dining · ₹1,000.00 · 20.7%", text);
            Assert.DoesNotContain("Dec", text);
        }
    }

    [Fact]
    public async Task TranslatedFollowUpsKeepFiltersAndLocalFigures()
    {
        var state = new SpendingContext();
        await Ask(state, "How much did I spend on groceries this month?");
        foreach (var language in ChatLanguages.All.Keys.Where(x => x != "en-IN"))
        {
            using var client = new HttpClient(new Translation("Reduce that by 20%")) { BaseAddress = SarvamBills.Endpoint };
            client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
            var result = await new SpendingChat(client).Localized(new("कटौती २०%", [], Language: language), new(new Reader(), Today, null, state), default);
            Assert.Equal(language, result.Language);
            Assert.Contains("2,017.80", await result.Stream.SingleAsync());
        }
        using var http = new HttpClient(new Translation("What about last month?")) { BaseAddress = SarvamBills.Endpoint };
        http.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        var follow = await new SpendingChat(http).Localized(new("ಹಿಂದಿನ ತಿಂಗಳು ಎಷ್ಟು?", [], Language: "kn-IN"), new(new Reader(), Today, null, state), default);
        Assert.Contains("3,825", await follow.Stream.SingleAsync());
    }
}
