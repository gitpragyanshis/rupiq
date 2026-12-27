using System.Globalization;
using System.Security.Cryptography;
using Rupiq.Core;
using Rupiq.Core.Bills;

internal sealed class InboxSettings
{
    public int EmailCount { get; init; } = 50;
    public int FinancialEmailCount { get; init; } = 10;

    public void Validate()
    {
        if (EmailCount is < 1 or > 100 || FinancialEmailCount < 0 || FinancialEmailCount > EmailCount)
        {
            throw new InvalidOperationException("Demo:Inbox requires EmailCount between 1 and 100 and FinancialEmailCount between 0 and EmailCount.");
        }
    }
}

internal sealed record InboxBatch(List<InboxEmail> Emails, List<(Bill Bill, byte[] Content)> Attachments);

internal interface IInboxSource
{
    InboxBatch Generate(Guid user, DateOnly today, int batch, int? count = null);
}

internal sealed class SimulatedInbox(InboxSettings settings) : IInboxSource
{
    public InboxBatch Generate(Guid user, DateOnly today, int batch, int? count = null)
    {
        int total = count ?? settings.EmailCount;
        if (total is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
        int financial = settings.FinancialEmailCount == 0 ? 0 :
            Math.Max(1, (int)Math.Round(total * (double)settings.FinancialEmailCount / settings.EmailCount));

        string Date(int days) => today.AddDays(-days).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var result = new InboxBatch([], []);
        InboxEmail Mail(string sender, string subject, string body, int days = 0)
        {
            var email = new InboxEmail
            {
                Sender = sender,
                Subject = subject,
                Body = body,
                UserId = user,
                Received = today.AddDays(-days)
            };
            result.Emails.Add(email);
            return email;
        }

        void Attach(InboxEmail mail, byte[] content, bool statement = false)
        {
            var bill = new Bill
            {
                Id = Guid.NewGuid(),
                UserId = user,
                Source = statement ? "Statement" : "Inbox",
                FileName = statement ? "statement.pdf" : "receipt.jpg",
                DocumentType = statement ? "statement" : null,
                Language = "indic",
                Handwritten = !statement,
                ContentType = statement ? "application/pdf" : "image/jpeg",
                FileSize = content.Length,
                ContentHash = Convert.ToHexString(SHA256.HashData(content)),
                BlobName = $"{user}/inbox/{mail.Id}.{(statement ? "pdf" : "jpg")}",
                Stage = BillStage.Validating
            };
            mail.BillId = bill.Id;
            result.Attachments.Add((bill, content));
        }

        var reference = Random.Shared.NextInt64(100000000000, 999999999900);
        var cafe = Random.Shared.Next(240, 900) + 0.25m;
        var amount = cafe.ToString("F2", CultureInfo.InvariantCulture);
        for (var i = 0; i < financial; i++)
        {
            switch (i)
            {
                case 0:
                    Mail("Mango Leaf Cafe", "Payment receipt", $"Paid | Mango Leaf Cafe | {Date(0)} | ₹{amount} | {reference}\n+ Masala dosa | ₹{(cafe - 60).ToString("F2", CultureInfo.InvariantCulture)}\n+ Filter coffee | ₹60");
                    break;
                case 1:
                    var rows = $"""
                        Date | Description | Type | INR | UTR
                        {Date(0)} | Mango Leaf Cafe | Debit | {amount} | {reference}
                        {Date(3)} | City Metro | Debit | 65.50 | {reference + 1}
                        {Date(5)} | Salary | Credit | 42000 | {reference + 4}
                        {Date(6)} | Own account | Transfer | 6000 | {reference + 5}
                        {Date(7)} | Shop | Refund | 145 | {reference + 6}
                        """;
                    var statement = Mail("River Bank", "Account statement",
                        $"Your account statement is attached. Purchases: 2 debits totalling ₹{(cafe + 65.50m).ToString("F2", CultureInfo.InvariantCulture)}.");
                    Attach(statement, StatementDocument.Render(rows), true);
                    break;
                case 2:
                    if (batch % 2 == 0)
                    {
                        Mail("ସାହୁ ଷ୍ଟୋର", "ଆପଣଙ୍କ କିଣା ବିଲ୍", $"ମୋଟ ଦେୟ | ସାହୁ ଷ୍ଟୋର | {Date(1)} | ₹୮୫୦.୫୦ | {reference + 2}\n+ ଚାଉଳ / Rice | ₹୪୫୦\n+ କ୍ଷୀର / Milk | ₹୮୦.୫୦\n+ ସୋରିଷ ତେଲ / Mustard oil | ₹୩୨୦", 1);
                    }
                    else
                    {
                        Mail("அமுதம்", "கொள்முதல் ரசீது", $"செலுத்தியது | அமுதம் | {Date(2)} | ₹450.00 | {reference + 2}\n+ அரிசி / Rice | ₹380\n+ பால் / Milk | ₹70", 2);
                    }
                    break;
                case 3:
                    if (batch % 2 == 0)
                    {
                        Mail("Blue River Power", "बिजली बिल की रसीद", $"भुगतान | Blue River Power | {Date(9)} | ₹१२०० | {reference + 3}\n+ बिजली / Electricity | ₹1100\n+ सेवा शुल्क / Service fee | ₹100", 9);
                    }
                    else
                    {
                        Mail("Blue River Power", "বিদ্যুৎ বিলের রসিদ", $"পরিশোধ | Blue River Power | {Date(11)} | ₹৯৭০ | {reference + 3}\n+ বিদ্যুৎ / Electricity | ₹900\n+ পরিষেবা ফি / Service fee | ₹70", 11);
                    }
                    break;
                case 4:
                case 5:
                    var shop = i == 4 ? "Meera Kirana" : "Lotus Market";
                    var receipt = i == 4
                        ? Mail(shop, "आपकी रसीद", "भुगतान मिल गया है। आपकी रसीद संलग्न है।", i)
                        : Mail(shop, "ଆପଣଙ୍କ ରସିଦ", "ଦେୟ ମିଳିଛି। ଆପଣଙ୍କ ରସିଦ ସଂଲଗ୍ନ ଅଛି।", i);
                    Attach(receipt, HandwrittenReceipt.Render(receipt.Received, shop));
                    break;
                case 6:
                    Mail("River Bank", "UPI payment confirmation", $"Your payment of ₹{amount} to Mango Leaf Cafe on {Date(0)} was successful. UPI reference {reference}.");
                    break;
                case 7:
                    Mail("ಶ್ರೀ ಅಂಗಡಿ", "ಖರೀದಿಯ ರಸೀದಿ", $"ಪಾವತಿ | ಶ್ರೀ ಅಂಗಡಿ | {Date(6)} | ₹೩೭೫.೫೦ | {reference + 7}\n+ ಅಕ್ಕಿ / Rice | ₹೩೧೫.೫೦\n+ ಹಾಲು / Milk | ₹೬೦", 6);
                    break;
                case 8:
                    Mail("शर्मा किराना", "खरीद की रसीद", $"भुगतान | शर्मा किराना | {Date(7)} | ₹६४२.२५ | {reference + 8}\n+ आटा / Wheat flour | ₹४००\n+ दाल / Lentils | ₹२४२.२५", 7);
                    break;
                case 9:
                    Mail("లక్ష్మి స్టోర్స్", "కొనుగోలు రసీదు", $"చెల్లింపు | లక్ష్మి స్టోర్స్ | {Date(8)} | ₹౨౮౫.౭౫ | {reference + 9}\n+ బియ్యం / Rice | ₹౨౩౫.౭౫\n+ పాలు / Milk | ₹౫౦", 8);
                    break;
                default:
                    int days = i % 28;
                    Mail("City Metro", "Travel pass receipt", $"Paid | City Metro | {Date(days)} | ₹{100 + i}.50 | {reference + i}\n+ Metro pass | ₹{100 + i}.50", days);
                    break;
            }
        }

        for (int i = 0; i < total - financial; i++)
        {
            var (sender, subject, body) = OtherMail(i);
            Mail(sender, subject, body, i % 30);
        }
        return result;
    }

    // Repeat a 43-message mix for larger inboxes.
    private static (string Sender, string Subject, string Body) OtherMail(int index)
    {
        int i = index % 43;
        int edition = index / 43 + 1;
        string[] stores = ["Market Lane", "City Deals", "Fresh Basket", "Metro Mall", "Book Corner"];
        string[] newsletters = ["Weekend Guide", "City Digest", "Kitchen Notes", "Green Living", "Travel Desk"];
        return i switch
        {
            < 15 => (stores[i % 5], $"Festival sale · {10 + i}% off", $"Save up to ₹{5000 - i * 100} on your next order. Offer ends tonight."),
            < 25 => (newsletters[i % 5], $"Weekly newsletter #{index}", "Read this week’s highlights and upcoming events."),
            25 => ("River Bank", "Payment failed", "Your ₹500 payment was unsuccessful. No money was debited."),
            < 33 => (i % 2 == 0 ? "River Bank" : "Account security", "Your login OTP", $"Your sample verification code is {100000 + index}. Do not share it."),
            < 38 => (stores[i % 5], $"Delivery update #{index}", "Your parcel is on the way. Track the shipment for delivery details."),
            _ => ("Team calendar", $"Weekly catch-up · {newsletters[i % 5]}", $"Agenda for meeting {edition}. Please confirm your availability.")
        };
    }
}
