using Rupiq.AI.Workflows;
using Xunit;

public class SimulatedInboxTests
{
    [Fact]
    public void DefaultBatchQueuesOnlyTenMessagesAndSharesPaymentReference()
    {
        var today = new DateOnly(2026, 12, 25);
        var batch = new SimulatedInbox(new()).Generate(Guid.NewGuid(), today, 0);
        InboxEndpoints.FilterInbox(batch);
        Assert.Equal(50, batch.Emails.Count);
        Assert.Equal(40, batch.Emails.Count(m => m.Status == "Skipped"));
        Assert.Equal(10, batch.Emails.Count(m => m.Status == "Queued"));
        Assert.All(batch.Emails.Where(m => m.Subject is "Payment failed" or "Your login OTP" || m.Subject.Contains("Festival sale")),
            m => Assert.Equal("Skipped", m.Status));
        Assert.Equal(2, batch.Attachments.Count(a => a.Bill.Handwritten));
        Assert.Single(batch.Attachments, a => a.Bill.ContentType == "application/pdf");
        var purchases = batch.Emails.Where(m => InboxText.Identify(m.Body) != "Skip")
            .SelectMany(m => InboxText.Extract(m.Body, today)).ToList();
        Assert.Equal(9, purchases.Count);
        Assert.Equal(7, purchases.DistinctBy(p => (p.Reference, p.Expense)).Count());
        Assert.Equal(3, purchases.Count(p => p.Expense.Merchant == "Mango Leaf Cafe"));
    }

    [Theory]
    [InlineData("ಶ್ರೀ ಅಂಗಡಿ", 37550)]
    [InlineData("शर्मा किराना", 64225)]
    [InlineData("లక్ష్మి స్టోర్స్", 28575)]
    public void RegionalShopReceiptsPassLocalValidation(string merchant, long paise)
    {
        var today = new DateOnly(2026, 12, 25);
        var batch = new SimulatedInbox(new()).Generate(Guid.NewGuid(), today, 0);
        var mail = Assert.Single(batch.Emails, m => m.Sender == merchant);
        var purchase = EmailProcessor.ValidateReceipt(mail, new("Bill", 0.4, "Unknown", 0.1, 0.7, 0.7), today);
        Assert.NotNull(purchase);
        Assert.Equal(paise, purchase.Expense.AmountMinor);
        Assert.Equal("Groceries", purchase.Expense.Category);
    }

    [Theory]
    [InlineData(100, 7)]
    [InlineData(50, 0)]
    [InlineData(1, 1)]
    [InlineData(8, 3)]
    [InlineData(100, 100)]
    public void ConfiguredMixIsExact(int total, int financial)
    {
        var options = new InboxSettings { EmailCount = total, FinancialEmailCount = financial };
        options.Validate();
        var batch = new SimulatedInbox(options).Generate(Guid.NewGuid(), new DateOnly(2026, 1, 1), 1);
        InboxEndpoints.FilterInbox(batch);
        Assert.Equal(total, batch.Emails.Count);
        Assert.Equal(financial, batch.Emails.Count(m => m.Status == "Queued"));
        Assert.Equal(total - financial, batch.Emails.Count(m => m.Status == "Skipped"));
        Assert.Equal(batch.Attachments.Count, batch.Emails.Count(m => m.BillId.HasValue));
    }

    [Theory]
    [InlineData(101, 7)]
    [InlineData(0, 0)]
    [InlineData(10, -1)]
    [InlineData(8, 9)]
    public void InvalidCountsFailAtStartup(int total, int financial)
    {
        var options = new InboxSettings { EmailCount = total, FinancialEmailCount = financial };
        Assert.Throws<InvalidOperationException>(options.Validate);
    }
}
