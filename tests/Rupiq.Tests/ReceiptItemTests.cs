using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Infrastructure.Data;
using Xunit;

public class ReceiptItemTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);

    private static Purchase Sahu()
    {
        var batch = new SimulatedInbox(new()).Generate(Guid.NewGuid(), Today, 0);
        return InboxText.Extract(batch.Emails.Single(m => m.Sender == "ସାହୁ ଷ୍ଟୋର").Body, Today).Single();
    }

    private sealed class Reader : ISpendingReader
    {
        public Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct)
        {
            var purchase = Sahu();
            var e = purchase.Expense;
            return Task.FromResult<ExpenseItem[]>(e.SpentOn >= from && e.SpentOn <= through ?
                [new(Guid.NewGuid(), e.Merchant, e.Category, e.AmountMinor, e.SpentOn, purchase.Items)] : []);
        }
    }

    [Fact]
    public async Task UndatedJanuaryItemSearchIncludesDecember()
    {
        using var client = new HttpClient();
        var result = await new SpendingChat(client).Reply(new("How much did I spend on milk?", []),
            new(new Reader(), new(2027, 1, 3), null), default).SingleAsync();
        Assert.Contains("01 Dec 2026", result);
        Assert.Contains("03 Jan 2027", result);
        Assert.Contains("₹80.50", result);
        Assert.DoesNotContain("Latest match", result);
    }

    [Fact]
    public async Task NoMatchSeparatesLatestFromRequestedPeriod()
    {
        using var client = new HttpClient();
        var chat = new SpendingChat(client);
        var memory = new SpendingContext();
        async Task<string> Ask(string q) => await chat.Reply(new(q, []), new(new Reader(), Today, null, memory), default).SingleAsync();
        var result = await Ask("what did we buy from sahu store in last month");
        Assert.Contains("01 Nov 2026", result);
        Assert.Contains("30 Nov 2026", result);
        Assert.Contains("Latest match", result);
        Assert.Contains("24 Dec 2026", result);
        Assert.DoesNotContain("2025", result);
        var current = await Ask("What about this month?");
        Assert.Contains("Rice", current);
        Assert.Contains("₹850.50", current);
        var milk = await Ask("How much did we spend on milk at Sahu Store this month?");
        Assert.Contains("₹80.50", milk);
        Assert.DoesNotContain("₹850.50", milk);
        Assert.Contains("₹16.10", await Ask("Reduce that by 20%"));
        Assert.Contains("₹450.00", await Ask("How much did I spend on ଚାଉଳ?"));
    }

    [Theory]
    [InlineData("last month", "2027-01-03", "01 Dec 2026", "31 Dec 2026")]
    [InlineData("last month", "2024-03-16", "01 Feb 2024", "29 Feb 2024")]
    [InlineData("last three months", "2026-12-25", "01 Oct 2026", "25 Dec 2026")]
    [InlineData("last year", "2026-12-25", "01 Jan 2025", "31 Dec 2025")]
    [InlineData("November 2025", "2026-12-25", "01 Nov 2025", "30 Nov 2025")]
    public async Task Calendar(string period, string today, string first, string last)
    {
        using var client = new HttpClient();
        var chat = new SpendingChat(client);
        var result = await chat.Reply(new("What did I buy at Sahu Store " + period + "?", []), new(new Reader(), DateOnly.Parse(today), null), default).SingleAsync();
        Assert.Contains(first, result);
        Assert.Contains(last, result);
    }

    [Fact]
    public void RejectsUnbalancedAndCorruptLines()
    {
        Assert.Throws<InvalidDataException>(() => InboxText.Extract("Paid | Shop | 24/12/2026 | ₹90 | 123456789012\n+ Milk | ₹80", Today));
        var stored = ReceiptLine.Store(null, Sahu().Items, 85050);
        Assert.Empty(ReceiptLine.Read(stored, 1));
        Assert.Equal(3, ReceiptLine.Read(stored, 85050).Length);
    }

    private sealed class Translator : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.sarvam.ai/translate", request.RequestUri!.AbsoluteUri);
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            var input = payload.GetProperty("input").GetString();
            Assert.DoesNotContain("₹", input);
            var translated = payload.GetProperty("target_language_code").GetString() == "en-IN" ? "What did we buy from Sahu Store last month?" : input;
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
    public async Task AllLanguageRoutesPreserveDatesAndMoney()
    {
        using var client = new HttpClient(new Translator()) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        foreach (var language in ChatLanguages.All.Keys)
        {
            var question = language switch
            {
                "en-IN" => "What did we buy from Sahu Store last month?",
                "hi-IN" => "पिछले महीने हमने साहू स्टोर से क्या खरीदा?",
                "kn-IN" => "ಕಳೆದ ತಿಂಗಳು ನಾವು ಸಾಹು ಸ್ಟೋರ್‌ನಲ್ಲಿ ಏನು ಖರೀದಿಸಿದ್ದೇವೆ?",
                "te-IN" => "గత నెలలో మనం సాహు స్టోర్‌లో ఏమి కొన్నాం?",
                "od-IN" => "ଗତ ମାସରେ ସାହୁ ଷ୍ଟୋରରୁ କଣ କିଣିଥିଲୁ?",
                _ => "Sahu Store ଷ୍ଟୋର?"
            };
            var result = await new SpendingChat(client).Localized(new(question, [], Language: language), new(new Reader(), Today, null), default);
            Assert.Equal(language, result.Language);
            var answer = await result.Stream.SingleAsync();
            Assert.Contains("01 Nov 2026", answer);
            Assert.Contains("₹850.50", answer);
        }
    }

    private sealed class PostgreSqlFactAttribute : FactAttribute
    {
        public PostgreSqlFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RUPIQ_TEST_POSTGRES")))
            {
                Skip = "Set RUPIQ_TEST_POSTGRES to a migrated test database.";
            }
        }
    }

    [PostgreSqlFact]
    public async Task DemoHistoryReconcilesAndOnlyBackfillsTheRequestedWorkspace()
    {
        var options = new DbContextOptionsBuilder<RupiqDbContext>().UseNpgsql(Environment.GetEnvironmentVariable("RUPIQ_TEST_POSTGRES"), pg => pg.UseVector()).Options;
        await using var db = new RupiqDbContext(options);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.SetAuditActorAsync("seeder");
        var user = Guid.NewGuid();
        var other = Guid.NewGuid();
        foreach (var id in new[] { user, other })
        {
            db.Users.Add(new()
            {
                Id = id,
                DisplayName = "Demo"
            });
            SampleHistory.Add(db, id, Today);
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var reader = new ChatEndpoints.LedgerReader(db, user);
        var start = new DateOnly(2026, 10, 1);
        var rows = await reader.ReadAsync(start, Today, default);
        Assert.Equal(86, rows.Length);
        Assert.Equal(5, rows.Select(x => x.Merchant).Distinct().Count());
        Assert.All(rows, row =>
        {
            Assert.True(row.Items!.Length >= 2);
            Assert.Equal(row.AmountMinor, row.Items.Sum(x => x.AmountMinor));
        });
        foreach (var row in await db.Expenses.Where(x => x.UserId == user || x.UserId == other).ToListAsync())
        {
            row.Metadata = null;
        }
        await db.SaveChangesAsync();
        Assert.Equal(86, await SampleHistory.BackfillAsync(db, user));
        await db.SaveChangesAsync();
        Assert.Equal(0, await SampleHistory.BackfillAsync(db, user));
        Assert.False(await db.Expenses.AnyAsync(x => x.UserId == other && x.Metadata != null));
        var tools = new SpendingTools(reader, Today, null);
        var reply = await tools.Report("items", "2026-10-01", "2026-12-25", "", "BigBasket", 20, default);
        var baskets = rows.Where(x => x.Merchant == "BigBasket").ToArray();
        Assert.Contains(SpendingTools.Money(baskets.Sum(x => x.AmountMinor)), reply);
        var rice = baskets.SelectMany(x => x.Items!).Where(x => x.Name == "Rice").ToArray();
        Assert.True(rice.Length > 1);
        Assert.Single(reply.Split('\n'), line => line.StartsWith("Rice · "));
        Assert.Contains(SpendingTools.Money(rice.Sum(x => x.AmountMinor)), reply);
        await tx.RollbackAsync();
    }

    [PostgreSqlFact]
    public async Task PostgresLinksItemizedReceiptOnceWithinOwner()
    {
        var connection = Environment.GetEnvironmentVariable("RUPIQ_TEST_POSTGRES");
        var options = new DbContextOptionsBuilder<RupiqDbContext>().UseNpgsql(connection, pg => pg.UseVector()).Options;
        await using var db = new RupiqDbContext(options);
        await using var tx = await db.Database.BeginTransactionAsync();
        var owner = Guid.NewGuid();
        await db.SetAuditActorAsync("integration-test");
        db.Users.Add(new()
        {
            Id = owner,
            DisplayName = "Item test"
        });
        await db.SaveChangesAsync();
        var purchase = Sahu();
        foreach (var kind in new[] { "Statement", "Bill" })
        {
            var source = Reconciliation.Observe(owner, purchase.Expense, kind);
            source.Reference = purchase.Reference;
            if (kind == "Bill")
            {
                source.Metadata = ReceiptLine.Store(null, purchase.Items, source.AmountMinor);
            }
            var result = await Reconciliation.Apply(db, source, null, default);
            Assert.NotNull(result.Item);
            db.TransactionSources.Add(source);
            await db.SaveChangesAsync();
        }
        db.ChangeTracker.Clear();
        var saved = Assert.Single(await new ChatEndpoints.LedgerReader(db, owner).ReadAsync(Today.AddDays(-1), Today, default));
        Assert.Equal(3, saved.Items!.Length);
        Assert.Empty(await new ChatEndpoints.LedgerReader(db, Guid.NewGuid()).ReadAsync(Today.AddDays(-1), Today, default));
        var bill = new Rupiq.Core.Bill
        {
            Id = Guid.NewGuid(),
            UserId = owner,
            BlobName = "test",
            Merchant = "Shop",
            Stage = Rupiq.Core.Bills.BillStage.AwaitingConfirmation,
            TotalMinor = 85050,
            Metadata = ReceiptLine.Store(null, purchase.Items, 85050)
        };
        db.Bills.Add(bill);
        await db.SaveChangesAsync();
        var selected = await ChatEndpoints.SelectedReceipt(db, owner, bill.Id, default);
        Assert.Equal(3, selected.Receipt!.Items!.Length);
        var other = await ChatEndpoints.SelectedReceipt(db, Guid.NewGuid(), bill.Id, default);
        Assert.Null(other.Receipt);
        Assert.NotNull(other.Error);
        await tx.RollbackAsync();
    }
}
