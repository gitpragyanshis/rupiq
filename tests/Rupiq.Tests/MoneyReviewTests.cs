using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Xunit;

public class MoneyReviewTests
{
    [Fact]
    public void ComparesEqualDaysAcrossYearBoundary()
    {
        var today = new DateOnly(2026, 1, 5);
        ExpenseItem Row(DateOnly date, long amount) => new(Guid.NewGuid(), "Cafe", "Dining", amount, date);
        var report = Assert.Single(MoneyReview.Compare([
            Row(today, 1259), Row(today.AddDays(1), 500), Row(today.AddMonths(-1), 1000),
            Row(today.AddMonths(-1).AddDays(1), 1500)], today));
        Assert.Equal(259, report.Change);
        Assert.Equal(125, report.Reduction(10));
        Assert.Single(report.Current);
        Assert.Single(report.Previous);
    }

    [Fact]
    public void MonthEndKeepsAllSpendingButComparesOnlyMatchingDays()
    {
        var march = new DateOnly(2026, 3, 31);
        ExpenseItem Row(DateOnly date, long amount) => new(Guid.NewGuid(), "Cafe", "Dining", amount, date);
        var report = Assert.Single(MoneyReview.Compare([
            Row(march, 1001), Row(march.AddDays(-3), 750), Row(march.AddMonths(-1), 500)], march));
        Assert.Equal(1751, report.Total);
        Assert.Equal(250, report.Change);
        Assert.Equal(437, report.Reduction(25));
        Assert.Equal(report.Total, report.Reduction(100));
    }

    [Fact]
    public void ProtectsCommitmentsAndHandlesExactFit()
    {
        Assert.Equal(new PurchasePlan(1650000, -850000), PurchasePlan.Check(42000, 12000, 8500, 5000, 25000));
        Assert.Equal(new PurchasePlan(1, 0), PurchasePlan.Check(1.01m, 1, 0, 0, .01m));
        Assert.Equal(new PurchasePlan(-100, -200), PurchasePlan.Check(0, 1, 0, 0, 1));
        Assert.Null(PurchasePlan.Check(null, 0, 0, 0, 5));
        Assert.Null(PurchasePlan.Check(10, -1, 0, 0, 5));
        Assert.Null(PurchasePlan.Check(10, 0, 0, 0, .001m));
        Assert.Null(PurchasePlan.Check(10, 0, 0, 0, 0));
    }

    private static readonly DateOnly Today = new(2026, 12, 27);
    private const string Correction = "ପେଟ୍ରୋଲ ୪୫୦.୨୫ ଟଙ୍କା";

    private sealed class Provider(string entries) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.sarvam.ai/v2/chat/completions", request.RequestUri!.AbsoluteUri);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("sarvam-105b", body.GetProperty("model").GetString());
            var messages = body.GetProperty("messages");
            Assert.Equal("Tea ₹50 ପେଟ୍ରୋଲ ₹450.25", messages[1].GetProperty("content").GetString());

            var function = new
            {
                name = "preview_expenses",
                arguments = JsonSerializer.Serialize(new
                {
                    entries
                })
            };
            var message = new
            {
                tool_calls = new[] { new { id = "1", function } }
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

    private static async Task<CreateExpense[]> Preview(decimal amount, string category, int renamed)
    {
        var entries = JsonSerializer.Serialize(new[]
        {
            new { Merchant = "Tea", Category = "Dining", Rupees = 50m },
            new { Merchant = renamed == 0 ? "ପେଟ୍ରୋଲ" : "Changed", Category = category, Rupees = amount }
        });
        using var client = new HttpClient(new Provider(entries)) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        return await new ExpenseDrafts(client).Parse(new("Tea ₹50 ପେଟ୍ରୋଲ ₹450.25", []),
            ["Dining", "Travel"], Today, default);
    }

    [Fact]
    public async Task CorrectionIsLocalAndPreservesTheOtherEntry()
    {
        using var client = new HttpClient(new Provider("[]")) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        CreateExpense[] pending = [new("Tea", "Dining", 5000, Today), new("ପେଟ୍ରୋଲ", "Travel", 50000, Today)];
        Task<CreateExpense[]> Correct(string text) => new ExpenseDrafts(client).Parse(new(text, pending),
            ["Dining", "Travel"], Today, default);
        var rows = await Correct(Correction);
        Assert.Equal(pending[0], rows[0]);
        Assert.Equal(pending[1] with
        {
            AmountMinor = 45025
        }, rows[1]);
        Assert.Equal(45000, (await Correct("ପେଟ୍ରୋଲ୍ ପାଇଁ ₹450।"))[1].AmountMinor);
        await Assert.ThrowsAsync<InvalidDataException>(() => Correct("Tea ପେଟ୍ରୋଲ 400"));
        var ambiguous = new ExpenseCommand("ପେଟ୍ରୋଲ୍ ₹450", [pending[1], pending[1] with { Merchant = "ପେଟ୍ରୋଲ୍" }]);
        await Assert.ThrowsAsync<InvalidDataException>(() => new ExpenseDrafts(client).Parse(ambiguous, ["Travel"], Today, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Correct("Tea 400 500"));
        await Assert.ThrowsAsync<InvalidDataException>(() => Correct("Tea -400"));
    }

    [Fact]
    public async Task RegionalInputProducesOnlyDrafts()
    {
        var items = await Preview(450.25m, "Travel", 0);
        Assert.Equal([5000L, 45025L], items.Select(x => x.AmountMinor).ToArray());
        Assert.All(items, x => Assert.Null(x.MatchId));
    }

    [Fact]
    public async Task InvalidEntryRejectsWholeDraft()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview(451, "Travel", 0));
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview(1.001m, "Travel", 0));
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview(450.25m, "Unknown", 0));
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview(450.25m, "Travel", 1));
    }
}
