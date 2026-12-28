using System.Diagnostics;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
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
        var mail = batch.Emails.Single(m => m.Sender == "ସାହୁ ଷ୍ଟୋର");
        return InboxExtraction.Receipt(mail, InboxExtractionTests.Paid(mail.Body), Today);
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
        async Task<string> Ask(string q) => await chat.Reply(new(q, []), new(new Reader(), Today, null, memory)
        {
            Spellings = (_, _) => Task.FromResult(new[] { "ସାହୁ ଷ୍ଟୋର" })
        }, default).SingleAsync();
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
        var mail = new Rupiq.Core.InboxEmail
        {
            Sender = "Shop",
            Subject = "Paid",
            Received = Today,
            Body = "Paid | Shop | 24/12/2026 | ₹90 | 123456789012\n+ Milk | ₹80"
        };
        Assert.Throws<InvalidDataException>(() => InboxExtraction.Receipt(mail, InboxExtractionTests.Paid(mail.Body), Today));
        var stored = ReceiptLine.Store(null, Sahu().Items, 85050);
        Assert.Empty(ReceiptLine.Read(stored, 1));
        Assert.Equal(3, ReceiptLine.Read(stored, 85050).Length);
    }

    private sealed class Translator : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsoluteUri == "https://api.sarvam.ai/v2/chat/completions")
            {
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
                Assert.Equal("sarvam-105b", body.GetProperty("model").GetString());
                Assert.Equal("Sahu Store", body.GetProperty("messages")[1].GetProperty("content").GetString(), ignoreCase: true);
                var function = new
                {
                    name = "spellings",
                    arguments = """{"names":"ସାହୁ ଷ୍ଟୋର"}"""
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
    public async Task VoiceBatchRollsBackDuplicatesAndCommitsDistinctExpenses()
    {
        var options = new DbContextOptionsBuilder<RupiqDbContext>().UseNpgsql(Environment.GetEnvironmentVariable("RUPIQ_TEST_POSTGRES"), pg => pg.UseVector()).Options;
        await using var db = new RupiqDbContext(options);
        var ledger = new Ledger { GuestId = Guid.NewGuid() };
        db.Users.Add(new()
        {
            Id = ledger.Id,
            DisplayName = "Voice",
            GuestExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        await db.SaveChangesAsync();
        try
        {
            var category = await db.Categories.OrderBy(x => x.Id).Select(x => x.Name).FirstAsync();
            var tea = new CreateExpense("Tea", category, 5000, DateOnly.FromDateTime(DateTime.Today));
            var fuel = tea with
            {
                Merchant = "Petrol",
                AmountMinor = 45000
            };
            var conflict = await ExpenseEndpoints.SaveBatch([tea, tea], ledger, db, default);
            Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(conflict).StatusCode);
            db.ChangeTracker.Clear();
            Assert.False(await db.Expenses.AnyAsync(x => x.UserId == ledger.Id));
            var success = await ExpenseEndpoints.SaveBatch([tea, fuel], ledger, db, default);
            Assert.Equal(204, Assert.IsAssignableFrom<IStatusCodeHttpResult>(success).StatusCode);
            Assert.Equal(50000, await db.Expenses.Where(x => x.UserId == ledger.Id).SumAsync(x => x.AmountMinor));
            Assert.Equal(2, await db.TransactionSources.CountAsync(x => x.UserId == ledger.Id));
        }
        finally
        {
            await db.Users.Where(x => x.Id == ledger.Id).ExecuteDeleteAsync();
        }
    }

    [PostgreSqlFact]
    public async Task PrismPaymentAndReceiptReconcileOnceAndUncertainMailCannotBook()
    {
        var options = new DbContextOptionsBuilder<RupiqDbContext>().UseNpgsql(Environment.GetEnvironmentVariable("RUPIQ_TEST_POSTGRES"), pg => pg.UseVector()).Options;
        await using var db = new RupiqDbContext(options);
        var user = Guid.NewGuid();
        var batch = new SimulatedInbox(new()).Generate(user, DateOnly.FromDateTime(DateTime.Today), 0);
        var receipt = batch.Emails[0];
        var bank = batch.Emails[6];
        var unclear = batch.Emails[2];
        db.Users.Add(new()
        {
            Id = user,
            DisplayName = "Ingestion",
            GuestExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        db.InboxEmails.AddRange(receipt, bank, unclear);
        await db.SaveChangesAsync();
        try
        {
            var decision = InboxExtractionTests.Paid(receipt.Body);
            await InboxExtractionTests.Process(options, receipt, decision, configured: false);
            await db.Entry(receipt).ReloadAsync();
            Assert.Equal("Review", receipt.Status);
            Assert.False(await db.Expenses.AnyAsync(e => e.UserId == user));
            receipt.Status = "Approved";
            await db.SaveChangesAsync();
            await InboxExtractionTests.Process(options, bank, InboxExtractionTests.Paid(receipt.Body.Split('\n')[0]));
            await InboxExtractionTests.Process(options, receipt, decision);
            await InboxExtractionTests.Process(options, unclear, InboxExtractionTests.Paid(unclear.Body) with
            {
                Confidence = .1
            });
            Assert.Single(await db.Expenses.Where(e => e.UserId == user).ToListAsync());
            var sources = await db.TransactionSources.Where(s => s.UserId == user).ToListAsync();
            Assert.Equal(2, sources.Count);
            Assert.Single(sources, s => s.Linked);
            Assert.Equal(sources[0].ExpenseId, sources[1].ExpenseId);
            await db.Entry(unclear).ReloadAsync();
            Assert.Equal("Review", unclear.Status);
        }
        finally
        {
            await db.Users.Where(u => u.Id == user).ExecuteDeleteAsync();
        }
    }

    // No read may finish until all three independent EF reads have started.
    private sealed class ParallelFactory(DbContextOptions<RupiqDbContext> options) : IDbContextFactory<RupiqDbContext>
    {
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int started;
        public RupiqDbContext CreateDbContext() => new(options);

        public async Task<RupiqDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref started) == 3)
            {
                ready.TrySetResult();
            }
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            return CreateDbContext();
        }
    }

    [PostgreSqlFact]
    public async Task WishlistIsScopedRefreshesManuallyAndMatchesSampleMail()
    {
        var options = new DbContextOptionsBuilder<RupiqDbContext>().UseNpgsql(Environment.GetEnvironmentVariable("RUPIQ_TEST_POSTGRES"), pg => pg.UseVector()).Options;
        await using var db = new RupiqDbContext(options);
        using var services = new ServiceCollection().AddMemoryCache().BuildServiceProvider();
        var cache = services.GetRequiredService<IMemoryCache>();
        var ledger = new Ledger { GuestId = Guid.NewGuid() };
        db.Users.Add(new()
        {
            Id = ledger.Id,
            DisplayName = "Wishlist test",
            GuestExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        await db.SaveChangesAsync();
        try
        {
            var context = new DefaultHttpContext { RequestServices = services };
            var searchId = Wishlist.Remember(context, ledger.Id, "AirPods 4", []);
            var request = new SaveWish(searchId, 12000m);
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.NotFound>(await Wishlist.Save(request, new Ledger(), db, cache, default));
            await Wishlist.Save(request, ledger, db, cache, default);
            await Wishlist.Save(request with
            {
                Target = 11999.99m
            }, ledger, db, cache, default);
            var item = await db.Wishes.SingleAsync(w => w.UserId == ledger.Id);
            Assert.Equal(1199999, item.TargetMinor);
            Assert.Null(item.CheckedAt);
            await Wishlist.Simulate(item.Id, new Ledger(), db, default);
            Assert.False(await db.Coupons.AnyAsync(c => c.UserId == ledger.Id));
            await Wishlist.Simulate(item.Id, ledger, db, default);
            var queued = await db.InboxEmails.SingleAsync(m => m.UserId == ledger.Id);
            Assert.Equal("Queued", queued.Status);
            Assert.False(await db.Coupons.AnyAsync(c => c.UserId == ledger.Id));
            await InboxExtractionTests.Process(options, queued, InboxExtractionTests.CouponDecision(queued, "Shopping"));
            var cards = await CouponStore.Read(db, ledger.Id, DateOnly.FromDateTime(DateTime.Today), default);
            Assert.Single(cards);
            Assert.Null(Wishlist.Describe(item, cards, true).Match!.Url);
            var handler = new SmartBuyTests.FakeCowork("sarvam-105b", DateTime.Today.ToString("yyyy-MM-dd"));
            using var client = new HttpClient(handler) { BaseAddress = new("https://chat.sarvamclaw.sarvam.ai/") };
            client.DefaultRequestHeaders.Authorization = new("Bearer", "test");
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Sarvam:DealFinderAgentId"] = "owned" }).Build();
            await Wishlist.Refresh(item.Id, ledger, db, new DealFinder(client, config, browser: new SmartBuyTests.FakeBrowser()), default);
            await db.Entry(item).ReloadAsync();
            Assert.NotNull(item.CheckedAt);
            var view = Wishlist.Describe(item, cards, true);
            Assert.Equal(12900m, view.Cost);
            Assert.Equal(11400m, view.Match!.EstimatedCost);
            Assert.False(view.Complete);

            using var provider = new ConversationFlowTests.Provider();
            using var router = ConversationFlowTests.Client(provider);
            using var store = new TestConversationStore();
            provider.Responses.Enqueue(("search_products", new
            {
                product = "AirPods 4",
                stores = "Amazon",
                language = "en-IN",
                also = "compare_offers,search_coupons,get_wishlist,get_spending_insights"
            }));
            provider.Responses.Enqueue(("discover", new
            {
                action = "exact",
                question = "",
                options = ""
            }));
            var spans = new ConcurrentQueue<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Rupiq.Workflows",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStopped = spans.Enqueue
            };
            ActivitySource.AddActivityListener(listener);
            using var parent = new Activity("test").Start();
            var flow = new ConversationFlow(new(router), new(router), new(router), new(router), store, ledger, db, new(client, config, browser: new SmartBuyTests.FakeBrowser()), new ParallelFactory(options));
            var before = handler.Calls;
            var previews = new List<string>();
            var answer = await flow.Answer(new("Compare AirPods 4, my coupons, wishlist and spending", []), null, default,
                preview: (text, _) =>
                {
                    previews.Add(text);
                    return Task.CompletedTask;
                });
            var preview = Assert.Single(previews);
            Assert.Contains(cards[0].Code, preview);
            Assert.DoesNotContain("https://", preview);
            var transcript = await answer.Stream.SingleAsync();
            var speech = SpeechRequest.FromReply(transcript, answer.Language);
            Assert.Contains("₹11999.99", speech.Text);
            Assert.Contains("couldn’t verify", speech.Text);
            Assert.Contains(cards[0].Code, transcript);
            Assert.DoesNotContain("https://", speech.Text);
            Assert.Contains("https://", transcript);
            Assert.Equal(3, handler.Calls - before);
            var trace = spans.Where(span => span.TraceId == parent.TraceId).ToArray();
            var names = trace.Select(span => span.OperationName).ToArray();
            Assert.Contains("agent.conversation_planner", names);
            Assert.Contains("agent.product_discovery", names);
            Assert.Contains("tool.get_spending_insights", names);
            var compare = Assert.Single(trace, span => span.OperationName == "tool.compare_offers");
            foreach (var name in new[] { "tool.search_products", "tool.search_coupons", "tool.get_wishlist", "tool.spending_history" })
            {
                var branch = Assert.Single(trace, span => span.OperationName == name);
                Assert.True(branch.StartTimeUtc + branch.Duration <= compare.StartTimeUtc);
            }
            Assert.All(trace, span => Assert.All(span.Tags, tag => Assert.StartsWith("rupiq.search.", tag.Key)));
            Assert.False(db.ChangeTracker.HasChanges());
            Assert.False(await db.Expenses.AnyAsync(e => e.UserId == ledger.Id));
        }
        finally
        {
            await db.Users.Where(u => u.Id == ledger.Id).ExecuteDeleteAsync();
        }
        Assert.False(await db.Wishes.AnyAsync(w => w.UserId == ledger.Id));
    }

    [PostgreSqlFact]
    public async Task CouponsBelongToTheirEmailAndCascadeOnReset()
    {
        var options = new DbContextOptionsBuilder<RupiqDbContext>().UseNpgsql(Environment.GetEnvironmentVariable("RUPIQ_TEST_POSTGRES"), pg => pg.UseVector()).Options;
        await using var db = new RupiqDbContext(options);
        await using var tx = await db.Database.BeginTransactionAsync();
        var owner = Guid.NewGuid();
        db.Users.Add(new()
        {
            Id = owner,
            DisplayName = "Coupon test"
        });
        var (mail, coupon) = InboxExtractionTests.Offer(owner, CouponStore.Merchants[0], Today, 0);
        db.InboxEmails.Add(mail);
        db.Coupons.Add(coupon);
        await db.SaveChangesAsync();
        Assert.Empty(await CouponStore.Read(db, Guid.NewGuid(), Today, default));
        Assert.Equal(mail.Body, Assert.Single(await CouponStore.Read(db, owner, Today, default)).EmailBody);
        Assert.Empty(await db.Expenses.Where(x => x.UserId == owner).ToArrayAsync());
        await db.Users.Where(x => x.Id == owner).ExecuteDeleteAsync();
        Assert.Empty(await CouponStore.Read(db, owner, Today, default));
        await tx.RollbackAsync();
    }

    [PostgreSqlFact]
    public async Task GeneratedHistoryReconcilesItemsWithinTheRequestedWorkspace()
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
            var request = new HistoryRequest(3, 6200, [20, 20, 20, 20, 20]);
            db.Expenses.AddRange(SampleHistory.Generate(id, Today, request));
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var reader = new ChatEndpoints.LedgerReader(db, user);
        var start = new DateOnly(2026, 10, 1);
        var rows = await reader.ReadAsync(start, Today, default);
        Assert.Equal(15, rows.Length);
        Assert.Equal(5, rows.Select(x => x.Merchant).Distinct().Count());
        Assert.All(rows, row =>
        {
            Assert.True(row.Items!.Length >= 2);
            Assert.Equal(row.AmountMinor, row.Items.Sum(x => x.AmountMinor));
        });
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
    public async Task SharedInvoiceNumberCannotAutoLinkAfterMerchantFiltering()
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
            DisplayName = "Reconciliation test"
        });
        await db.SaveChangesAsync();
        var purchase = Sahu().Expense;
        Rupiq.Core.TransactionSource Invoice(CreateExpense expense)
        {
            var source = Reconciliation.Observe(owner, expense, "Bill");
            source.Reference = "invoice:123";
            return source;
        }

        foreach (var request in new[] { purchase, purchase with { Merchant = "Another shop", AmountMinor = purchase.AmountMinor + 1 } })
        {
            var source = Invoice(request);
            var created = await Reconciliation.Apply(db, source, null, default);
            Assert.NotNull(created.Item);
            Assert.False(source.Linked);
            db.TransactionSources.Add(source);
            await db.SaveChangesAsync();
        }

        var pending = Invoice(purchase);
        var review = await Reconciliation.Apply(db, pending, null, default);
        Assert.Null(review.Item);
        var match = Assert.Single(review.Matches);
        Assert.Null((await Reconciliation.Apply(db, pending, Guid.NewGuid(), default)).Item);
        Assert.Null(pending.ExpenseId);
        Assert.False(db.ChangeTracker.HasChanges());
        var confirmed = await Reconciliation.Apply(db, pending, match.Id, default);
        Assert.Equal(match.Id, confirmed.Item!.Id);
        Assert.True(pending.Linked);
        Assert.Equal(2, await db.Expenses.CountAsync(e => e.UserId == owner));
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
