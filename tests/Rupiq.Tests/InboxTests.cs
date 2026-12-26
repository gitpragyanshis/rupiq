using System.Net;
using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Core;
using Xunit;

public class InboxTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);

    [Theory]
    [InlineData("ମୋଟ ଦେୟ", "୮୫୦.୫୦", 85050)]
    [InlineData("भुगतान", "१२००", 120000)]
    [InlineData("செலுத்தியது", "450", 45000)]
    [InlineData("পরিশোধ", "৯৭০", 97000)]
    public void RegionalReceiptsPreserveMinorUnits(string label, string amount, long expected)
    {
        var text = $"{label} | Shop | 22/12/2026 | ₹{amount} | 123456789012";
        Assert.Equal("Bill", InboxText.Identify(text));
        Assert.Equal(expected, Assert.Single(InboxText.Extract(text, Today)).Expense.AmountMinor);
    }

    [Theory]
    [InlineData("Save ₹500 on your next purchase")]
    [InlineData("Your OTP is 223344")]
    [InlineData("Paid in full? Get 10% off!")]
    public void IgnoresNonPurchases(string text) => Assert.Equal("Skip", InboxText.Identify(text));

    [Theory]
    [InlineData("Paid | Shop | 26/12/2026 | ₹10 | 123456789012")]
    [InlineData("Paid | Shop | 22/12/2026 | ₹10.009 | 123456789012")]
    [InlineData("Paid | Shop | 22/12/2026 | ₹0 | 123456789012")]
    [InlineData("Paid | Shop | 22/12/2026 | ₹10 | invalid")]
    public void RejectsInvalidReceipts(string text) => Assert.Throws<InvalidDataException>(() => InboxText.Extract(text, Today));

    [Fact]
    public void StatementExcludesNonExpenses()
    {
        var body = InboxText.Statement + "\n" + string.Join("\n", new[] { "Transfer", "Debit", "Credit", "Refund" }
            .Select(kind => $"01/12/2026 | Store | {kind} | 101.20 | 121212121212"));
        var row = Assert.Single(InboxText.Extract(body, Today));
        Assert.Equal(10120, row.Expense.AmountMinor);
        Assert.Equal("121212121212", row.Reference);
    }

    [Fact]
    public void MatchesAreScopedAndSimilarNamesOnlySuggestReview()
    {
        var id = Guid.NewGuid();
        var source = new TransactionSource { UserId = id, Kind = "Statement", Merchant = "UPI/MANGO LEAF", AmountMinor = 45000, SpentOn = Today, Category = "Dining" };
        var expense = new Expense { UserId = id, Merchant = "Mango Leaf", AmountMinor = 45000, SpentOn = Today.AddDays(-1) };
        Assert.True(TransactionMatch.Candidate(source, expense));
        Assert.False(TransactionMatch.SameReferenceDetails(source.Merchant, expense.Merchant));
        expense.Merchant = "Different shop";
        Assert.False(TransactionMatch.Candidate(source, expense));
        expense.SpentOn = Today;
        Assert.True(TransactionMatch.Candidate(source, expense));
        expense.UserId = Guid.NewGuid();
        Assert.False(TransactionMatch.Candidate(source, expense));
        expense.UserId = id;
        expense.AmountMinor++;
        Assert.False(TransactionMatch.Candidate(source, expense));
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<string>> run) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("api.sarvam.ai", request.RequestUri!.Host);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(await run(request)) };
        }
    }

    [Theory]
    [InlineData(0.2, "Review")]
    [InlineData(0.8, "Statement")]
    public async Task PrismReceivesOnlyEmailText(double score, string expected)
    {
        using var client = new HttpClient(new Handler(async request =>
        {
            Assert.Equal("/v2/systemone", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("sarvam-prism", body.RootElement.GetProperty("model").GetString());
            var questions = body.RootElement.GetProperty("questions");
            Assert.True(questions.GetProperty("document").GetProperty("criteria").TryGetProperty("Statement", out _));
            Assert.True(questions.TryGetProperty("spend", out _));
            Assert.False(body.RootElement.TryGetProperty("images", out _));
            var state = body.RootElement.GetProperty("state").GetString();
            Assert.Contains("Statement 12", state);
            Assert.Contains("ସାହୁ 850.50", state);
            var instructions = questions.GetProperty("document").GetProperty("instructions").GetString();
            foreach (var language in Rupiq.Contracts.ChatLanguages.All.Values)
            {
                Assert.Contains(language, instructions);
            }
            return JsonSerializer.Serialize(new
            {
                answers = new
                {
                    document = new
                    {
                        choice = "Statement",
                        probabilities = new
                        {
                            Statement = score
                        }
                    }
                }
            });
        }))
        {
            BaseAddress = SarvamBills.Endpoint
        };
        Assert.Equal(expected, (await new InboxClassifier(client, new(), new()).Classify("Statement १२", "ସାହୁ ୮୫୦.୫୦", default)).Kind);
    }

    [Fact]
    public async Task StatementUsesDocumentAiAndRetainsOnlyDebits()
    {
        using var client = new HttpClient(new Handler(async request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/doc-ai/v1/job/extract", request.RequestUri!.AbsolutePath);
                var form = Assert.IsType<MultipartFormDataContent>(request.Content);
                var file = form.Single(f => f.Headers.ContentDisposition!.Name!.Trim('"') == "file");
                Assert.Equal("application/pdf", file.Headers.ContentType!.MediaType);
                Assert.Equal("%PDF-test", await file.ReadAsStringAsync());
                return """{"job_id":"bank"}""";
            }
            return request.RequestUri!.AbsolutePath switch
            {
                "/doc-ai/v1/job/bank/status" => """{"status":"completed"}""",
                "/doc-ai/v1/job/bank/results" => """
                    {"result":{"rows":[
                    {"date":"23/12/2026","description":"Shop","type":"Debit","amount":100.15,"utr":"123456789012"},
                    {"date":"24/12/2026","description":"Shop","type":"Refund","amount":100.15,"utr":"123456789013"}
                    ]}}
                    """,
                _ => throw new InvalidOperationException()
            };
        }))
        {
            BaseAddress = SarvamBills.Endpoint
        };
        var scanner = new StatementScanner(client);
        var job = await scanner.Start("%PDF-test"u8.ToArray(), default);
        Assert.Equal(10015, Assert.Single((await scanner.Poll(job, Today, default))!).Expense.AmountMinor);
    }
}
