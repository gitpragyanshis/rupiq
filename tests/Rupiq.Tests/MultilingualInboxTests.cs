using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Core;
using Xunit;

public class MultilingualInboxTests
{
    static readonly DateOnly Today = new(2026, 12, 25);
    static readonly InboxDecision Uncertain = new("Skip", 0.45, "Unknown", 0.9, 0.7, 0.7);

    public static TheoryData<string, string, char> Samples => new()
    {
        {"as-IN","পৰিশোধ",'০'},
        {"bn-IN","পরিশোধ",'০'},
        {"brx-IN","भुगतान",'०'},
        {"doi-IN","भुगतान",'०'},
        {"en-IN","Paid",'0'},
        {"gu-IN","ચુકવણી",'૦'},
        {"hi-IN","भुगतान",'०'},
        {"kn-IN","ಪಾವತಿ",'೦'},
        {"ks-IN","ادائیگی",'۰'},
        {"kok-IN","भरणा",'०'},
        {"mai-IN","भुगतान",'०'},
        {"ml-IN","പണമടച്ചു",'൦'},
        {"mni-IN","ꯄꯤꯕ",'꯰'},
        {"mr-IN","भरणा",'०'},
        {"ne-IN","भुक्तानी",'०'},
        {"od-IN","ମୋଟ ଦେୟ",'୦'},
        {"pa-IN","ਭੁਗਤਾਨ",'੦'},
        {"sa-IN","भुगतानम्",'०'},
        {"sat-IN","ᱴᱟᱠᱟ ᱮᱢ",'᱐'},
        {"sd-IN","ادائگي",'٠'},
        {"ta-IN","செலுத்தியது",'௦'},
        {"te-IN","చెల్లింపు",'౦'},
        {"ur-IN","ادائیگی",'۰'}
    };

    private static InboxEmail Mail(string body) => new()
    {
        Body = body,
        Sender = "Shop",
        Subject = "Payment",
        Received = Today
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void SelectedReceiptFieldsWorkAcrossScripts(string code, string label, char zero)
    {
        Assert.Contains(code, ChatLanguages.All.Keys);
        string local = string.Concat("24/12/2026 | ₹850.50 | 012345678901".Select(c => char.IsAsciiDigit(c) ? (char)(zero + c - '0') : c));
        var localPrice = local.Split('|', StringSplitOptions.TrimEntries)[1];
        var mail = Mail($"{label} | Meera Kirana | {local}\n+ Rice | {localPrice}");
        var purchase = EmailProcessor.ValidateReceipt(mail, InboxExtractionTests.Paid(mail.Body), Today);
        Assert.NotNull(purchase);
        Assert.Equal(85050, purchase.Expense.AmountMinor);
        Assert.Equal(85050, Assert.Single(purchase.Items!).AmountMinor);
        Assert.Equal(Today.AddDays(-1), purchase.Expense.SpentOn);
        Assert.Equal("012345678901", purchase.Reference);
        Assert.Contains(local, mail.Body);
    }

    [Fact]
    public void AllSupportedLanguagesHaveSamples()
    {
        Assert.Equal(ChatLanguages.All.Keys.Order(), Samples.Select(row => (string)row[0]).Order());
    }

    [Theory]
    [InlineData("Payment failed | Meera Kirana | 24/12/2026 | ₹850.50 | 012345678901")]
    [InlineData("Paid | Meera Kirana | 24/12/2026 | ₹850.50 | 000000000000")]
    [InlineData("Paid | Meera Kirana | 24/12/2026 | ₹850.501 | 012345678901")]
    [InlineData("Paid | Meera Kirana | 26/12/2026 | ₹850.50 | 012345678901")]
    [InlineData("Paid | 123 | 24/12/2026 | ₹850.50 | 012345678901")]
    [InlineData("Paid | Unknown merchant | 24/12/2026 | ₹850.50 | 012345678901")]
    public void UnverifiedMailStaysOutOfLedger(string text)
    {
        Assert.Null(EmailProcessor.ValidateReceipt(Mail(text), Uncertain, Today));
    }

    [Fact]
    public void UncertainTextCannotOverrideSkipAndMetadataExcludesOriginalContent()
    {
        var mail = Mail("ମୋଟ ଦେୟ | ସାହୁ ଷ୍ଟୋର | 24/12/2026 | ₹୮୫୦.୫୦ | 867782406973");
        Assert.Null(EmailProcessor.ValidateReceipt(mail, Uncertain with
        {
            Confidence = 0.70
        }, Today));
        Assert.Null(EmailProcessor.ValidateReceipt(mail, Uncertain, Today));
        mail.Metadata = JsonSerializer.SerializeToElement(new
        {
            version = 1
        });
        EmailProcessor.RecordDecision(mail, Uncertain);
        var metadata = mail.Metadata.Value;
        Assert.Equal(1, metadata.GetProperty("version").GetInt32());
        var details = metadata.GetProperty("classification");
        Assert.Equal(0.45, details.GetProperty("confidence").GetDouble());
        Assert.Equal(0.90, details.GetProperty("categoryConfidence").GetDouble());
        Assert.Empty(details.GetProperty("selectedFields").EnumerateArray());
        Assert.DoesNotContain("867782406973", metadata.GetRawText());
        mail.BillId = Guid.NewGuid();
        Assert.Null(EmailProcessor.ValidateReceipt(mail, Uncertain, Today));
    }
}
