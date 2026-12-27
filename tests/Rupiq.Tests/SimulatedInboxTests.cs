using Rupiq.AI.Workflows;
using Xunit;

public class SimulatedInboxTests
{
    [Fact]
    public void DefaultBatchQueuesAllMessagesAndSharesPaymentReference()
    {
        var today = new DateOnly(2026, 12, 25);
        var batch = new SimulatedInbox(new()).Generate(Guid.NewGuid(), today, 0);
        Assert.Equal(50, batch.Emails.Count);
        Assert.All(batch.Emails, m => Assert.Equal("Queued", m.Status));
        Assert.Equal(2, batch.Attachments.Count(a => a.Bill.Handwritten));
        Assert.Single(batch.Attachments, a => a.Bill.ContentType == "application/pdf");
        var reference = batch.Emails[0].Body.Split('\n')[0].Split('|').Last().Trim();
        Assert.Contains(reference, batch.Emails[6].Body);
        Assert.DoesNotContain(reference, batch.Emails[1].Body);
    }

    [Fact]
    public void InboxReceiptPreviewCanBeUploadedAsASeparateFile()
    {
        var batch = new SimulatedInbox(new()).Generate(Guid.NewGuid(), new DateOnly(2026, 12, 25), 0);
        foreach (var (bill, bytes) in batch.Attachments.Where(a => a.Bill.Handwritten))
        {
            Assert.Single(batch.Emails, mail => mail.BillId == bill.Id);
            var preview = ReceiptPreview.Create(bytes);
            Assert.Equal("image/jpeg", preview.Type);
            Assert.Equal("image/jpeg", ReceiptPreview.Create(preview.Jpeg).Type);
            Assert.False(bytes.AsSpan().SequenceEqual(preview.Jpeg));
        }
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
        var purchase = EmailProcessor.ValidateReceipt(mail, InboxExtractionTests.Paid(mail.Body), today);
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
        Assert.Equal(total, batch.Emails.Count);
        Assert.All(batch.Emails, m => Assert.Equal("Queued", m.Status));
        Assert.Equal(financial, batch.Emails.Count(m => m.BillId != null || m.Body.Contains('|') || m.Subject == "UPI payment confirmation"));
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

    [Theory]
    [InlineData(1, 1)]
    [InlineData(7, 1)]
    [InlineData(25, 5)]
    [InlineData(100, 20)]
    public void SelectedCountAppliesToOneBatchOnly(int count, int financial)
    {
        var source = new SimulatedInbox(new());
        var today = new DateOnly(2026, 12, 26);
        var user = Guid.NewGuid();
        var batch = source.Generate(user, today, 0, count);
        Assert.Equal(count, batch.Emails.Count);
        Assert.All(batch.Emails, m => Assert.Equal("Queued", m.Status));
        Assert.Equal(financial, batch.Emails.Count(m => m.BillId != null || m.Body.Contains('|') || m.Subject == "UPI payment confirmation"));
        Assert.Equal(50, source.Generate(user, today, 1).Emails.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void RejectsOutOfRangeBatchSize(int count)
    {
        var source = new SimulatedInbox(new());
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Generate(Guid.NewGuid(), new DateOnly(2026, 12, 26), 0, count));
    }
}
