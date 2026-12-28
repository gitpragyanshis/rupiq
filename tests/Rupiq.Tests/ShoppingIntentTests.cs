using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Xunit;

public class ShoppingIntentTests
{
    private sealed class Provider(object input, object args) : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("https://api.sarvam.ai/v2/chat/completions", request.RequestUri!.AbsoluteUri);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("sarvam-105b", body.GetProperty("model").GetString());
            Assert.Equal("required", body.GetProperty("tool_choice").GetString());
            var messages = body.GetProperty("messages");
            Assert.Equal(2, messages.GetArrayLength());
            Assert.Equal("user", messages[1].GetProperty("role").GetString());
            Assert.Equal(JsonSerializer.Serialize(input), messages[1].GetProperty("content").GetString());
            var tool = Assert.Single(body.GetProperty("tools").EnumerateArray());
            var name = input is DiscoveryRequest ? "discover" : "shopping_intent";
            Assert.Equal(name, tool.GetProperty("function").GetProperty("name").GetString());
            var function = new
            {
                name,
                arguments = JsonSerializer.Serialize(args)
            };
            var message = new
            {
                tool_calls = new[] { new { id = "one", function } }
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

    [Theory]
    [InlineData("digital piano", "en-IN", "How many keys?", "61 keys", "88 keys")]
    [InlineData("tent", "ta-IN", "எத்தனை பேருக்கு?", "2 person", "4 person")]
    [InlineData("Samsung washing machine new model", "auto", "Which capacity?", "7 kg", "8 kg")]
    public async Task DynamicChoices(string product, string language, string question, string first, string second)
    {
        var input = new DiscoveryRequest(product, language);
        var provider = new Provider(input, new
        {
            action = "ask",
            question,
            options = first + "|" + second
        });
        using var client = new HttpClient(provider) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        var plan = await new ShoppingIntentResolver(client).Plan(input, default);
        var prompt = new ShoppingPrompt(product, " under ₹30000") { Plan = plan };
        Assert.Equal(question, prompt.Question);
        Assert.Equal(ShoppingPrompt.SearchTerms(product) + " " + second + " available models under ₹30000", prompt.Resolve("2"));
        Assert.Equal(prompt.Resolve(second), prompt.Resolve("2"));
        Assert.Equal(ShoppingPrompt.SearchTerms(product) + " available models under ₹30000", prompt.Resolve(ShoppingPrompt.Browse));
    }

    [Theory]
    [InlineData("exact", "", "exact")]
    [InlineData("browse", "", "browse")]
    [InlineData("ask", "₹2000|₹3000", "unavailable")]
    [InlineData("ask", "small|small", "unavailable")]
    public async Task DiscoveryRoutes(string action, string options, string expected)
    {
        var input = new DiscoveryRequest("backpack", "auto");
        var provider = new Provider(input, new
        {
            action,
            question = "Which size?",
            options
        });
        using var client = new HttpClient(provider) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        var plan = await new ShoppingIntentResolver(client).Plan(input, default);
        Assert.Equal(expected, plan.Action);
        Assert.Empty(plan.Options);
    }

    [Fact]
    public async Task ContextualChoiceUsesOnlyOfferedFeatures()
    {
        var input = new ShoppingReply("tent", "दो लोगों के लिए", "hi-IN",
            new("ask", "How many people?", ["2 person", "4 person"]));
        Assert.Equal("tent 2 person available models", (await Route(input, new
        {
            action = "choose",
            detail = "2 person"
        })).Product);
        Assert.Equal("clarify", (await Route(input, new
        {
            action = "choose",
            detail = "8 person"
        })).Action);
    }

    private static async Task<ShoppingIntent> Route(ShoppingReply input, object args)
    {
        var provider = new Provider(input, args);
        using var client = new HttpClient(provider) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        var result = await new ShoppingIntentResolver(client).Resolve(input, default);
        Assert.Equal(1, provider.Calls);
        return result;
    }

    [Fact]
    public async Task EveryChatLanguageAndAutoCanSelectThePendingEdition()
    {
        var replies = new Dictionary<string, string>
        {
            ["as-IN"] = "ANC থকা মডেলটো",
            ["bn-IN"] = "ANC সহ মডেলটা",
            ["brx-IN"] = "ANC गोनां मोडेल",
            ["doi-IN"] = "ANC आह्ला",
            ["en-IN"] = "the one that cancels outside noise",
            ["gu-IN"] = "ANC વાળું",
            ["hi-IN"] = "ANC वाला चाहिए",
            ["kn-IN"] = "ANC ಇರುವ ಮಾದರಿ",
            ["ks-IN"] = "ANC وول",
            ["kok-IN"] = "ANC आशिल्लें",
            ["mai-IN"] = "ANC बला",
            ["ml-IN"] = "ANC ഉള്ളത്",
            ["mni-IN"] = "ANC ꯂꯩꯕ",
            ["mr-IN"] = "ANC असलेलं",
            ["ne-IN"] = "ANC भएको",
            ["od-IN"] = "ANC ଥିବାଟା",
            ["pa-IN"] = "ANC ਵਾਲਾ",
            ["sa-IN"] = "ANC सहितम्",
            ["sat-IN"] = "ANC ᱥᱟᱶ",
            ["sd-IN"] = "ANC وارو",
            ["ta-IN"] = "ANC உள்ள மாடல்",
            ["te-IN"] = "ANC ఉన్నది",
            ["ur-IN"] = "ANC والا",
            ["auto"] = "noise cancel karne wala"
        };
        foreach (var language in ChatLanguages.All.Keys.Append("auto"))
        {
            var result = await Route(new("Headphones", replies[language], language, new("ask", "Which feature?", ["ANC", "Open back"])), new
            {
                action = "choose",
                detail = "ANC"
            });
            Assert.Equal(new ShoppingIntent("search", "Headphones ANC available models"), result);
        }
    }

    [Fact]
    public async Task RegionalDigitsAreGroundedAndModelCannotChangeFinancialTerms()
    {
        var input = new ShoppingReply("iPhone", "୧୬ ପ୍ରୋ ଦରକାର", "od-IN");
        Assert.Equal("iPhone 16 Pro", (await Route(input, new
        {
            action = "refine",
            detail = "16 Pro"
        })).Product);
        Assert.Equal("clarify", (await Route(input, new
        {
            action = "refine",
            detail = "17 Pro"
        })).Action);
        Assert.Equal("clarify", (await Route(input, new
        {
            action = "refine",
            detail = "16 under 1000"
        })).Action);
        Assert.Equal("clarify", (await Route(input, new
        {
            action = "refine",
            detail = "16",
            price = 999
        })).Action);
        Assert.Equal("clarify", (await Route(input, new
        {
            action = "anc",
            detail = ""
        })).Action);
        Assert.Equal("clarify", (await Route(input, new
        {
            action = "order",
            detail = ""
        })).Action);
    }

    [Fact]
    public async Task MissingCredentialsKeepTheClarificationOpen()
    {
        var input = new ShoppingReply("AirPods 4", "the quieter ones", "auto");
        var provider = new Provider(input, new
        {
        });
        using var client = new HttpClient(provider) { BaseAddress = SarvamBills.Endpoint };
        var result = await new ShoppingIntentResolver(client).Resolve(input, default);
        Assert.Equal("clarify", result.Action);
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData("ಹೌದು ಅದೇ", "kn-IN", "confirm")]
    [InlineData("এটা চাই না", "bn-IN", "cancel")]
    [InlineData("கடந்த மாதம் எவ்வளவு செலவு செய்தேன்?", "ta-IN", "other")]
    public async Task ReturnsOnlyAllowedActions(string reply, string language, string action)
    {
        Assert.Equal(new ShoppingIntent(action), await Route(new("AirPods 4", reply, language), new
        {
            action,
            detail = ""
        }));
    }
}
