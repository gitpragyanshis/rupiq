using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rupiq.AI.Workflows;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;
using Xunit;

public class InboxExtractionTests
{
    internal static InboxDecision Paid(string body)
    {
        var cells = InboxText.NormalizeDigits(body.Split('\n')[0]).Split('|', StringSplitOptions.TrimEntries);
        var decision = new InboxDecision("Bill", .95, "Groceries", .95, .7, .7);
        var index = 0;
        foreach (var line in InboxText.NormalizeDigits(body).Split('\n').Skip(1))
        {
            decision.Fields[$"item{index++}"] = line;
        }
        decision.Fields["merchant"] = cells[1];
        decision.Fields["date"] = cells[2];
        decision.Fields["total"] = cells[3];
        decision.Fields["reference"] = cells[4];
        return decision;
    }

    internal static (InboxEmail, Coupon) Offer(Guid owner, CouponStore.Merchant store, DateOnly day, int index, bool matching = false)
    {
        var mail = CouponStore.Simulate(owner, store, day, index, matching);
        return (mail, InboxExtraction.Promotion(mail, CouponDecision(mail, store.Category)));
    }

    internal static InboxDecision CouponDecision(InboxEmail mail, string category)
    {
        var decision = new InboxDecision("Coupon", .95, category, .95, .7, .7);
        var money = Regex.Matches(mail.Body, @"₹[0-9]+");
        decision.Fields["merchant"] = mail.Sender;
        decision.Fields["date"] = Regex.Match(mail.Body, @"[0-9]{2} [A-Za-z]{3} [0-9]{4}").Value;
        decision.Fields["minimum"] = money[0].Value;
        decision.Fields["cap"] = money[1].Value;
        decision.Fields["percent"] = Regex.Match(mail.Body, @"[0-9]+%").Value;
        decision.Fields["code"] = mail.Body.Split(' ')[1];
        return decision;
    }

    internal sealed class Provider(InboxDecision expected, string? uncertain = null) : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("https://api.sarvam.ai/v2/systemone", request.RequestUri!.AbsoluteUri);
            var input = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("sarvam-prism", input.GetProperty("model").GetString());
            Assert.False(input.TryGetProperty("images", out _));
            var state = JsonSerializer.Deserialize<JsonElement>(input.GetProperty("state").GetString()!);
            Assert.Equal(JsonValueKind.String, state.GetProperty("body").ValueKind);
            var questions = input.GetProperty("questions");
            var answers = new Dictionary<string, object>();
            foreach (var (name, value) in expected.Fields)
            {
                var choices = questions.GetProperty(name).GetProperty("criteria");
                var key = choices.EnumerateObject().Single(p => p.Value.GetString() == value).Name;
                answers[name] = Answer(key, name == uncertain ? .3 : .99);
            }
            answers["document"] = Answer(expected.Choice, expected.Confidence);
            answers["spend"] = Answer(expected.SpendChoice!, .99);
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    answers
                })
            };
        }
        private static object Answer(string choice, double score) => new { choice, probabilities = new Dictionary<string, double> { [choice] = score } };
    }

    internal sealed class Factory(DbContextOptions<RupiqDbContext> options) : IDbContextFactory<RupiqDbContext>
    {
        public RupiqDbContext CreateDbContext() => new(options);
    }

    internal static async Task Process(DbContextOptions<RupiqDbContext> options, InboxEmail mail, InboxDecision expected, bool configured = true)
    {
        using var provider = new Provider(expected);
        using var client = new HttpClient(provider) { BaseAddress = SarvamBills.Endpoint };
        if (configured)
        {
            client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        }
        var processor = new EmailProcessor(new Factory(options), new(client, new(), new()), new SarvamBills(client, new()),
            new(client), new(new Azure.Storage.Blobs.BlobServiceClient("UseDevelopmentStorage=true")));
        await processor.Process(mail.Id, default);
        Assert.Equal(configured ? 1 : 0, provider.Calls);
    }

    [Fact]
    public async Task CouponUsesPrismSelectionsAndRejectsUncertainOrSwappedTerms()
    {
        var mail = CouponStore.Simulate(Guid.NewGuid(), CouponStore.Merchants[1], new(2026, 12, 25), 1);
        foreach (var uncertain in new string?[] { "cap", null })
        {
            using var client = new HttpClient(new Provider(CouponDecision(mail, "Dining"), uncertain)) { BaseAddress = SarvamBills.Endpoint };
            var decision = await new InboxClassifier(client, new(), new()).Classify(mail.Subject, mail.Body, default, mail.Sender);
            if (uncertain != null)
            {
                Assert.Throws<KeyNotFoundException>(() => InboxExtraction.Promotion(mail, decision));
                continue;
            }
            var coupon = InboxExtraction.Promotion(mail, decision);
            Assert.Equal(15000, coupon.CapMinor);
            Assert.Equal(29900, coupon.MinimumMinor);
            Assert.Equal(new DateOnly(2026, 12, 28), coupon.Expires);
            decision.Fields["cap"] = "₹299";
            Assert.Throws<InvalidDataException>(() => InboxExtraction.Promotion(mail, decision));
        }
    }

    [Fact]
    public async Task FeeLinesAndZeroMinimumCouponsKeepSeparateEvidence()
    {
        var day = new DateOnly(2026, 12, 25);
        var mail = new SimulatedInbox(new()).Generate(Guid.NewGuid(), day, 0).Emails[3];
        var expected = Paid(mail.Body);
        using var client = new HttpClient(new Provider(expected)) { BaseAddress = SarvamBills.Endpoint };
        var decision = await new InboxClassifier(client, new(), new()).Classify(mail.Subject, mail.Body, default, mail.Sender);
        var purchase = InboxExtraction.Receipt(mail, decision, day);
        Assert.Equal(120000, purchase.Expense.AmountMinor);
        Assert.Equal(10000, purchase.Items![1].AmountMinor);
        decision.Fields["item1"] = decision.Fields["item0"];
        Assert.Throws<InvalidDataException>(() => InboxExtraction.Receipt(mail, decision, day));

        var promo = CouponStore.Simulate(mail.UserId, CouponStore.Merchants[0], day, 3, matching: true);
        using var offers = new HttpClient(new Provider(CouponDecision(promo, "Groceries"))) { BaseAddress = SarvamBills.Endpoint };
        var selection = await new InboxClassifier(offers, new(), new()).Classify(promo.Subject, promo.Body, default, promo.Sender);
        var coupon = InboxExtraction.Promotion(promo, selection);
        Assert.Equal(0, coupon.MinimumMinor);
        Assert.Equal(150000, coupon.CapMinor);
    }

    [Fact]
    public async Task ProsePaymentCanLinkToItemizedReceiptWithoutTemplateParsing()
    {
        var day = new DateOnly(2026, 12, 25);
        var batch = new SimulatedInbox(new()).Generate(Guid.NewGuid(), day, 0);
        var original = batch.Emails[0];
        var mail = batch.Emails[6];
        var expected = Paid(original.Body);
        var paymentFields = Paid(original.Body.Split('\n')[0]);
        using var client = new HttpClient(new Provider(paymentFields)) { BaseAddress = SarvamBills.Endpoint };
        var decision = await new InboxClassifier(client, new(), new()).Classify(mail.Subject, mail.Body, default, mail.Sender);
        var payment = InboxExtraction.Receipt(mail, decision, day);
        Assert.Equal(expected.Fields["reference"], payment.Reference);
        Assert.Equal("Mango Leaf Cafe", payment.Expense.Merchant);
        Assert.Equal(InboxExtraction.Receipt(original, expected, day).Expense, payment.Expense);
        Assert.Throws<InvalidDataException>(() => EmailProcessor.ValidateStatement(batch.Emails[1], [payment]));
    }
}
