using System.Text.Json;
using System.Text.Json.Nodes;
using Rupiq.Core;
using Microsoft.EntityFrameworkCore;
using Rupiq.AI.Workflows;
using Rupiq.Core.Bills;
using Rupiq.Grains.Bills;
using Rupiq.Infrastructure.Data;
using Rupiq.Infrastructure.Storage;

internal sealed class EmailProcessor(IDbContextFactory<RupiqDbContext> factory, InboxClassifier classifier,
    IBillIngestionWorkflow scanner, StatementScanner statements, ReceiptStore store) : IEmailProcessor
{
    internal static Purchase? ValidateReceipt(InboxEmail mail, InboxDecision decision, DateOnly today)
    {
        try
        {
            return InboxExtraction.Receipt(mail, decision, today);
        }
        catch (Exception ex) when (ex is InvalidDataException or KeyNotFoundException or FormatException)
        {
            return null;
        }
    }

    internal static void RecordDecision(InboxEmail mail, InboxDecision decision)
    {
        var metadata = mail.Metadata?.Deserialize<JsonObject>() ?? new JsonObject();
        metadata["classification"] = JsonSerializer.SerializeToNode(new
        {
            document = decision.Choice,
            confidence = decision.Confidence,
            threshold = decision.DocumentThreshold,
            category = decision.SpendChoice,
            categoryConfidence = decision.SpendConfidence,
            categoryThreshold = decision.CategoryThreshold,
            selectedFields = decision.Fields.Keys.Order().ToArray()
        });
        mail.Metadata = JsonSerializer.SerializeToElement(metadata);
    }

    // Check the bank's summary independently. Never fill missing rows from email text.
    internal static void ValidateStatement(InboxEmail mail, List<Purchase> rows)
    {
        var total = rows.Sum(row => row.Expense.AmountMinor);
        var summary = FormattableString.Invariant($"{rows.Count} debits totalling ₹{total / 100m:F2}.");
        if (!mail.Body.EndsWith(" " + summary, StringComparison.Ordinal) || rows.Any(row => row.Expense.SpentOn > mail.Received) ||
            rows.Select(row => row.Reference).Distinct().Count() != rows.Count)
        {
            throw new InvalidDataException();
        }
    }

    public async Task Process(Guid emailId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var mail = await db.InboxEmails.SingleOrDefaultAsync(m => m.Id == emailId &&
            (m.Status == "Queued" || m.Status == "Approved" || m.Status == "Reading"), ct);
        if (mail is null)
        {
            return;
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        var attachment = mail.BillId == null ? null :
            await db.Bills.SingleAsync(b => b.UserId == mail.UserId && b.Id == mail.BillId, ct);
        var classification = "Review";
        Coupon? coupon = null;
        List<Purchase> purchases = [];
        try
        {
            if (!classifier.Enabled)
            {
                mail.Note = "Sarvam is unavailable. Configure the API key and retry.";
            }
            else if (mail.Status == "Reading")
            {
                classification = "Statement";
            }
            else
            {
                var decision = await classifier.Classify(mail.Subject, mail.Body, ct, mail.Sender, attachment?.FileName);
                RecordDecision(mail, decision);
                classification = decision.Kind;
                if (attachment != null && classification != (attachment.ContentType == "application/pdf" ? "Statement" : "Bill"))
                {
                    classification = "Review";
                }
                if (classification == "Coupon")
                {
                    coupon = InboxExtraction.Promotion(mail, decision);
                }
                else if (classification == "Bill" && attachment == null)
                {
                    purchases.Add(ValidateReceipt(mail, decision, today) ?? throw new InvalidDataException());
                }
            }
            if (classification == "Statement")
            {
                if (attachment?.ContentType != "application/pdf" || !scanner.IsConfigured || mail.Attempts++ >= 60)
                {
                    throw new InvalidDataException();
                }
                if (mail.Status != "Reading")
                {
                    attachment.JobId = await statements.Start(await store.ReadAsync(attachment, ct), ct);
                    mail.Status = "Reading";
                    await db.SaveChangesAsync(ct);
                    return;
                }
                var extracted = await statements.Poll(attachment.JobId ?? throw new InvalidDataException(), today, ct);
                if (extracted == null)
                {
                    await db.SaveChangesAsync(ct);
                    return;
                }
                ValidateStatement(mail, extracted);
                foreach (var purchase in extracted)
                {
                    var category = await scanner.CategorizeAsync(purchase.Expense.Merchant, "Bank statement debit", ct);
                    purchases.Add(purchase with
                    {
                        Expense = purchase.Expense with
                        {
                            Category = category ?? throw new InvalidDataException()
                        }
                    });
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            classification = "Review";
            mail.Note = "Sarvam could not verify all required fields. Check the original message or retry.";
        }

        await using var tx = await db.Database.BeginTransactionAsync(CancellationToken.None);
        var ledger = new Ledger { GuestId = mail.UserId };
        await ledger.PrepareWriteAsync(db, CancellationToken.None);
        if (!await db.Users.AnyAsync(u => u.Id == mail.UserId && u.GuestExpiresAt > DateTimeOffset.UtcNow))
        {
            return;
        }
        mail.Status = "Review";
        if (classification == "Review")
        {
            mail.Note ??= "Uncertain email type or attachment. Check the original message.";
        }
        else if (classification == "Coupon" && coupon != null)
        {
            if (await db.Coupons.AnyAsync(c => c.UserId == mail.UserId && c.Merchant == coupon.Merchant && c.Code == coupon.Code, CancellationToken.None))
            {
                mail.Status = "Skipped";
                mail.Note = "This merchant’s code is already saved.";
            }
            else
            {
                db.Coupons.Add(coupon);
                mail.Status = "Coupon";
                mail.Note = "Offer extracted and saved to Savings. No expense recorded.";
            }
        }
        else if (classification == "Skip")
        {
            mail.Status = "Skipped";
            mail.Note = "No paid receipt or statement found.";
        }
        else if (classification == "Bill" && attachment != null)
        {
            var bill = attachment;
            bill.Stage = scanner.IsConfigured ? BillStage.Uploaded : BillStage.AwaitingConfirmation;
            mail.Status = "Scanning";
            mail.Note = scanner.IsConfigured ? "Reading receipt…" : "Scanning is off. Open the receipt to enter details.";
        }
        else
        {
            if (classification == "Statement")
            {
                attachment!.Stage = BillStage.Completed;
            }
            mail.Status = "Extracted";
            mail.Note = classification == "Statement" ? "Only purchases count. Credits, transfers and refunds are excluded." : "Paid receipt extracted by Prism.";
            foreach (var purchase in purchases)
            {
                var source = Reconciliation.Observe(ledger.Id, purchase.Expense, classification);
                source.EmailId = mail.Id;
                source.Metadata = Rupiq.Contracts.ReceiptLine.Store(null, purchase.Items, source.AmountMinor);
                source.Reference = purchase.Reference;
                var result = await Reconciliation.Apply(db, source, null, CancellationToken.None);
                if (result.Item is null)
                {
                    mail.Status = "Review";
                }
                db.TransactionSources.Add(source);
                // Subsequent lines in the same statement must see this observation.
                await db.SaveChangesAsync();
            }
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
