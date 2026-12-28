using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Xunit;

public class SpendingChatTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);
    private static readonly ChatRequest Request = new("Can I cut expenses?", [new("Where?", "Dining")]);

    private sealed class Reader : ISpendingReader
    {
        public Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct)
        {
            ExpenseItem[] rows = [
                new(Guid.NewGuid(), "Coffee", "Dining", 9999, Today),
                new(Guid.NewGuid(), "Coffee", "Dining", 12345, Today.AddMonths(-1)),
                new(Guid.NewGuid(), "Shop", "Shopping", 20000, Today.AddMonths(-1))
            ];
            return Task.FromResult(rows.Where(x => x.SpentOn >= from && x.SpentOn <= through).ToArray());
        }
    }

    private static SpendingTools Tools => new(new Reader(), Today, null);
    private sealed class FakeProvider(string function = "coach", string arguments = "{}") : HttpMessageHandler
    {
        public List<JsonElement> Bodies { get; } = [];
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
            Bodies.Add(JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(ct)));
            var call = new
            {
                id = "call_1",
                type = "function",
                function = new
                {
                    name = function,
                    arguments
                }
            };
            var json = JsonSerializer.Serialize(new
            {
                choices = new[] { new { message = new { tool_calls = new[] { call } } } }
            });
            return new HttpResponseMessage
            {
                Content = new StringContent(Bodies.Count == 1 ? json : """
                    data: {"choices":[{"delta":{"reasoning_content":"private"}}]}

                    data: {"choices":[{"delta":{"content":"Try "}}]}

                    data: {"choices":[{"delta":{"content":"cooking."}}]}

                    data: [DONE]
                    """)
            };
        }
    }

    private static HttpClient Client(FakeProvider handler)
    {
        var http = new HttpClient(handler) { BaseAddress = SarvamBills.Endpoint };
        http.DefaultRequestHeaders.Add("api-subscription-key", "test");
        return http;
    }

    [Fact]
    public async Task AgentCallsLocalToolAndReturnsExactAmountWithoutSecondRequest()
    {
        using var handler = new FakeProvider("spending", """
            {"view":"total","period":"since November","category":"","merchant":"coffee","limit":10}
            """);
        using var http = Client(handler);
        var request = new ChatRequest("How much at Coffee since November?", []);
        var result = await new SpendingChat(http).Reply(request, Tools, default).ToListAsync();
        Assert.Contains("₹223.44", Assert.Single(result));
        var body = Assert.Single(handler.Bodies);
        Assert.Equal("sarvam-105b", body.GetProperty("model").GetString());
        Assert.DoesNotContain("userid", body.GetProperty("tools").ToString().ToLowerInvariant());
        Assert.DoesNotContain("₹", body.ToString());
    }

    [Theory]
    [InlineData("compare", """{"period":"last month","otherPeriod":"this month","category":"","merchant":"Coffee"}""", "₹23.46 less")]
    [InlineData("receipt", "{}", "Unverified draft · Store · ₹17.05")]
    [InlineData("delete", "{}", SpendingTools.Clarify)]
    [InlineData("spending", "{}", SpendingTools.Clarify)]
    public async Task AgentRestrictsToolsAndReturnsLocalFacts(string name, string arguments, string expected)
    {
        using var handler = new FakeProvider(name, arguments);
        using var http = Client(handler);
        var tools = new SpendingTools(new Reader(), Today, new("Store", Today, 1705, "Shopping", false));
        var result = await new SpendingChat(http).Reply(new("Check my spending", []), tools, default).ToListAsync();
        Assert.Contains(expected, Assert.Single(result));
        var sent = Assert.Single(handler.Bodies).ToString();
        Assert.DoesNotContain("1705", sent);
        Assert.DoesNotContain("Store", sent);
    }

    [Theory]
    [InlineData("goal", """{"name":"camera","price":"60000","months":"12","saved":"12000"}""", "₹4,000.00")]
    [InlineData("budget", """{"rupees":"120","category":"Dining","merchant":""}""", "₹20.01")]
    [InlineData("savings", """{"percent":"20","category":"Dining","merchant":"","scope":"month"}""", "₹79.99")]
    [InlineData("equivalent", "{}", "₹223.46 less")]
    [InlineData("spending", """{"view":"recent","period":"this month","category":"","merchant":"","limit":10}""", "Coffee")]
    [InlineData("goal", """{"name":"camera","price":"60000","months":"12","saved":"12000","userId":"another"}""", SpendingTools.Clarify)]
    public async Task PlanningToolRouting(string name, string args, string expected)
    {
        using var handler = new FakeProvider(name, args);
        using var client = Client(handler);
        var result = await new SpendingChat(client).Reply(new("Show my plan 60000 12 12000 120 20", []), Tools, default).SingleAsync();
        Assert.Contains(expected, result);
        Assert.Equal("sarvam-105b", Assert.Single(handler.Bodies).GetProperty("model").GetString());
    }

    [Theory]
    [InlineData("How much did I spend?", "₹423.44")]
    [InlineData("How much did I spend this month?", "₹99.99")]
    [InlineData("How much did I spend at Coffee?", "₹223.44")]
    [InlineData("How much did I spend at Coffee last month?", "₹123.45")]
    [InlineData("How much did I spend on dining?", "₹223.44")]
    [InlineData("Biggest purchase", "₹200.00")]
    public async Task DefaultWindowAndExplicitDates(string question, string expected)
    {
        using var client = new HttpClient();
        var reply = await new SpendingChat(client).Reply(new(question, []), Tools, default).SingleAsync();
        Assert.Contains(expected, reply);
    }

    [Fact]
    public async Task AgentUsesSameDefaultWindow()
    {
        using var handler = new FakeProvider("spending", """{"view":"total","period":"default","category":"","merchant":"Coffee","limit":10}""");
        using var client = Client(handler);
        var result = await new SpendingChat(client).Reply(new("Coffee spend?", []), Tools, default).SingleAsync();
        Assert.Contains("₹223.44", result);
    }

    [Fact]
    public async Task AgentCannotBackdateRelativePurchaseQuestions()
    {
        using var handler = new FakeProvider("purchases", """{"period":"November 2025","merchant":"Coffee","item":"","limit":10}""");
        using var client = Client(handler);
        var result = await new SpendingChat(client).Reply(new("List Coffee receipts from last month", []), Tools, default).SingleAsync();
        Assert.Contains("Nov 2026", result);
        Assert.DoesNotContain("2025", result);
        Assert.Contains("₹123.45", result);
    }

    [Fact]
    public async Task MerchantTransliterationsMustMatchStoredNames()
    {
        using var handler = new FakeProvider("spellings", """{"names":"Coffee|कॉफी"}""");
        using var client = Client(handler);
        var result = await new SpendingChat(client).Reply(new("How much did I spend at कॉफी?", []), Tools, default).SingleAsync();
        Assert.Contains("₹223.44", result);
        var body = Assert.Single(handler.Bodies);
        Assert.Equal("sarvam-105b", body.GetProperty("model").GetString());
        Assert.DoesNotContain("Coffee", body.GetProperty("messages").ToString());
    }

    [Fact]
    public async Task RejectsAnInventedBudget()
    {
        using var handler = new FakeProvider("budget", """{"rupees":"50000","category":"Dining","merchant":""}""");
        using var http = Client(handler);
        var answer = await new SpendingChat(http).Reply(new("Show my plan", []), Tools, default).SingleAsync();
        Assert.Equal(SpendingTools.Clarify, answer);
    }

    [Fact]
    public async Task RefusesModelSuppliedOwner()
    {
        using var handler = new FakeProvider("receipt", """{"userId":"someone-else"}""");
        using var http = Client(handler);
        var result = await new SpendingChat(http).Reply(Request, Tools, default).ToListAsync();
        Assert.Equal(SpendingTools.Clarify, Assert.Single(result));
    }

    [Fact]
    public async Task SendsTextHistoryAndStreamsOnlyCoachingContent()
    {
        using var handler = new FakeProvider();
        using var client = Client(handler);
        var chunks = await new SpendingChat(client).Reply(Request, Tools, default).ToListAsync();
        Assert.Equal(new[] { "Try ", "cooking." }, chunks);
        var messages = handler.Bodies[0].GetProperty("messages");
        Assert.Equal("Where?", messages[1].GetProperty("content").GetString());
        Assert.Equal("Dining", messages[2].GetProperty("content").GetString());
        var body = handler.Bodies[1];
        Assert.Equal("sarvam-105b-conversations", body.GetProperty("model").GetString());
        Assert.True(body.GetProperty("stream").GetBoolean());
        Assert.Contains("Dining", body.ToString());
    }

    [Theory]
    [InlineData("https://api.sarvam.ai/", false)]
    [InlineData("https://example.invalid/", true)]
    public async Task UnconfiguredOrUnexpectedProviderGetsNoMessages(string url, bool key)
    {
        using var handler = new FakeProvider();
        using var client = new HttpClient(handler) { BaseAddress = new Uri(url) };
        if (key)
        {
            client.DefaultRequestHeaders.Add("api-subscription-key", "test");
        }

        Assert.Single(await new SpendingChat(client).Reply(Request, Tools, default).ToListAsync());
        Assert.Empty(handler.Bodies);
    }

    [Theory]
    [InlineData("What was my biggest purchase?", "What about last month?", "₹200.00 at Shop")]
    [InlineData("Where did my money go?", "And last month?", "Shopping · ₹200.00")]
    [InlineData("How much did I spend on dining?", "What about last month?", "₹123.45")]
    [InlineData("How much did I spend at Coffee?", "What about last month?", "₹123.45")]
    [InlineData("Hello", "How much did I spend last month?", "₹323.45")]
    [InlineData("Hello", "How much did I spend in November?", "₹323.45")]
    public async Task CommonQueriesStayLocal(string prior, string question, string expected)
    {
        using var handler = new FakeProvider();
        using var http = Client(handler);
        var answer = await new SpendingChat(http).Reply(new(question, [new(prior, "prior")]), Tools, default).ToListAsync();
        Assert.Contains(expected, Assert.Single(answer));
        Assert.Empty(handler.Bodies);
    }

    [Fact]
    public async Task ComparesFilteredAmountsAndDetectsRepeatedMerchants()
    {
        var diff = await Tools.Compare("2026-11-01", "2026-11-30", "2026-12-01", "2026-12-31", "Dining", "", default);
        Assert.Contains("₹23.46 less", diff);
        var repeated = await Tools.Report("recurring", "2026-11-01", "2026-12-24", "", "", 5, default);
        Assert.Contains("Coffee", repeated);
        Assert.DoesNotContain("Shop", repeated);
        Assert.Equal(SpendingTools.Clarify, await Tools.Report("total", "bad", "", "", "", 1, default));
    }

    [Fact]
    public void RequiresTextAndBoundsHistory()
    {
        Assert.True(Request.IsValid());
        Assert.False((Request with
        {
            Question = " "
        }).IsValid());
        Assert.False((Request with
        {
            Question = new string('a', 2001)
        }).IsValid());
        Assert.False((Request with
        {
            History = Enumerable.Repeat(Request.History[0], 7).ToArray()
        }).IsValid());
    }

    [Fact]
    public async Task OdiaCoachingUsesOriginalQuestionAndLocalSpeechInstructions()
    {
        var handler = new FakeProvider();
        using var client = Client(handler);
        var tools = Tools;
        var chat = new SpendingChat(client);
        tools.ReplyLanguage = "od-IN";
        await chat.Reply(Request, tools, default, "କେମିତି ସଞ୍ଚୟ କରିବି?").ToListAsync();
        var messages = handler.Bodies.Last().GetProperty("messages");
        var system = messages[0].GetProperty("content").GetString();
        Assert.Contains("everyday Odia", system);
        Assert.Contains("No figures", system);
        var data = JsonSerializer.Deserialize<JsonElement>(messages[1].GetProperty("content").GetString()!);
        Assert.Equal("କେମିତି ସଞ୍ଚୟ କରିବି?", data.GetProperty("Question").GetString());
    }

    [Fact]
    public async Task FirstRomanizedOdiaTurnRoutesOriginalTextAndReturnsOdia()
    {
        const string question = "Mun ehi masare kete kharchha karichhi?";
        var handler = new FakeProvider("spending", """
            {"view":"total","period":"this month","category":"","merchant":"","limit":10}
            """);
        using var client = Client(handler);
        var reply = await new SpendingChat(client).Localized(new(question, [], Language: "od-IN"), Tools, default);
        Assert.Equal("od-IN", reply.Language);
        var answer = Assert.Single(await reply.Stream.ToListAsync());
        Assert.Contains("ଏ ମାସରେ", answer);
        Assert.Contains("₹99.99", answer);
        var messages = Assert.Single(handler.Bodies).GetProperty("messages");
        Assert.Contains("Romanized Odia", messages[0].GetProperty("content").GetString());
        Assert.Equal(question, messages[1].GetProperty("content").GetString());
    }
}
