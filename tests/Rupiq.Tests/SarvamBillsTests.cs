using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Core;
using Xunit;

public class SarvamBillsTests
{
    private sealed class Handler(Func<HttpRequestMessage, Task<string>> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => new()
            {
                Content = new StringContent(await respond(request))
            };
    }

    private static HttpClient Client(Func<HttpRequestMessage, Task<string>> respond)
        => new(new Handler(respond))
        {
            BaseAddress = SarvamBills.Endpoint
        };

    [Theory]
    [InlineData("https://other.invalid/")]
    [InlineData("https://api.sarvam.ai.example.invalid/")]
    [InlineData("http://api.sarvam.ai/")]
    public void RejectsUnapprovedInferenceEndpoints(string address)
    {
        using var http = Client(_ => throw new InvalidOperationException());
        http.BaseAddress = new Uri(address);
        Assert.Throws<InvalidOperationException>(() => new SarvamBills(http, new()));
    }

    [Theory]
    [InlineData("Groceries", 0.92, "Groceries")]
    [InlineData("Travel", 0.4, null)]
    [InlineData("Travel", 0.4, "Travel", 0.4)]
    [InlineData("Unknown", 0.99, null)]
    [InlineData("Invalid", 0.99, null)]
    public async Task OnlyUsesPrismForTextCategories(string choice, double confidence, string? expected, double? minimum = null)
    {
        using var http = Client(async request =>
        {
            Assert.Equal("/v2/systemone", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("sarvam-prism", body.RootElement.GetProperty("model").GetString());
            Assert.False(body.RootElement.TryGetProperty("images", out _));
            Assert.Contains("rice", body.RootElement.GetProperty("state").GetString());
            var probabilities = new Dictionary<string, double> { [choice] = confidence };
            return JsonSerializer.Serialize(new
            {
                answers = new
                {
                    spend = new
                    {
                        choice,
                        probabilities
                    }
                }
            });
        });
        Assert.Equal(expected, await new SarvamBills(http, minimum is null ? new() : new()
        {
            PrismCategory = minimum.Value
        }).CategorizeAsync("Shop", "rice", default));
    }

    [Fact]
    public async Task HandwrittenBillUsesAdvancedModeAndLanguageHint()
    {
        using var http = Client(async request =>
        {
            var form = Assert.IsType<MultipartFormDataContent>(request.Content);
            Task<string> Field(string name) => form.Single(part =>
                part.Headers.ContentDisposition!.Name!.Trim('"') == name).ReadAsStringAsync();
            Assert.Equal("https://api.sarvam.ai/doc-ai/v1/job/extract", request.RequestUri!.AbsoluteUri);
            Assert.Contains("items", await Field("schema"));
            Assert.Equal("image/jpeg", form.Single(x => x.Headers.ContentDisposition!.Name!.Trim('"') == "file").Headers.ContentType!.MediaType);
            Assert.Equal("advanced", await Field("mode"));
            Assert.Equal("hi-IN", await Field("language"));
            return """{"job_id":"receipt-1"}""";
        });
        var bill = new Bill { BlobName = "original.jpg", ContentType = "image/jpeg", Handwritten = true, Language = "hi-IN" };
        Assert.Equal("receipt-1", await new SarvamBills(http, new()).StartAsync(bill, [1], default));
    }

    [Theory]
    [InlineData(80.50, 2)]
    [InlineData(79, 0)]
    [InlineData(80.501, 0)]
    public async Task DocumentLinesRequireExactReconciliation(decimal price, int count)
    {
        using var http = Client(request => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/doc-ai/v1/job/abc/status" => """{"status":"completed"}""",
            "/doc-ai/v1/job/abc/results" => JsonSerializer.Serialize(new
            {
                result = new
                {
                    document_type = "receipt",
                    currency = "INR",
                    total = 530.50m,
                    items = new[] { new { name = "ଚାଉଳ", amount = 450m }, new { name = "କ୍ଷୀର", amount = price } }
                }
            }),
            _ => throw new InvalidOperationException()
        }));
        var bill = await new SarvamBills(http, new()).PollAsync("abc", default);
        Assert.Equal(count, bill!.Items!.Length);
        Assert.Equal(53050, bill.TotalMinor);
    }

    [Theory]
    [InlineData("INR", "252.90", 25290L)]
    [InlineData("USD", "252.90", null)]
    [InlineData("INR", "252.901", null)]
    [InlineData("INR", "null", null)]
    public async Task OnlyPrefillsExactInrAmounts(string currency, string amount, long? expected)
    {
        using var http = Client(request => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/doc-ai/v1/job/abc/status" => """{"status":"completed"}""",
            "/doc-ai/v1/job/abc/results" => $$$"""{"result":{"document_type":"receipt","handwritten":true,"merchant":" Shop ","date":"2024-01-02","currency":"{{{currency}}}","total":{{{amount}}}}}""",
            _ => throw new InvalidOperationException()
        }));
        var result = await new SarvamBills(http, new()).PollAsync("abc", default);
        Assert.NotNull(result);
        Assert.Equal("receipt", result.DocumentType);
        Assert.True(result.Handwritten);
        Assert.Equal(expected, result.TotalMinor);
        Assert.Equal("Shop", result.Merchant);
        Assert.Equal(expected is null, result.NeedsReview);
    }
}
