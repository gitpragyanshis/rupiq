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
    // A model conflict, attachment or malformed message must never be auto-booked.
    internal static Purchase? ValidateReceipt(InboxEmail mail, InboxDecision decision, DateOnly today)
    {
        if (mail.BillId.HasValue || decision.Kind is not ("Review" or "Bill") ||
            InboxText.Identify(mail.Body) != "Bill" || mail.Body.Split('\n').Skip(1).Any(line => !line.StartsWith("+ ", StringComparison.Ordinal)))
        {
            return null;
        }
        try
        {
            var purchase = InboxText.Extract(mail.Body, today).Single();
            var merchant = purchase.Expense.Merchant;
            if (!merchant.EnumerateRunes().Any(System.Text.Rune.IsLetter) ||
                purchase.Reference.All(c => c == '0') || purchase.Expense.SpentOn > mail.Received)
            {
                return null;
            }
            var category = decision.Category ?? InboxText.KnownCategory(merchant);
            if (category is null)
            {
                return null;
            }
            return purchase with
            {
                Expense = purchase.Expense with
                {
                    Category = category
                }
            };
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    internal static void RecordDecision(InboxEmail mail, InboxDecision decision, bool fallback)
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
            localFallback = fallback
        });
        mail.Metadata = JsonSerializer.SerializeToElement(metadata);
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
        var layout = InboxText.Identify(mail.Body);
        if (mail.BillId.HasValue && layout != "Statement")
        {
            layout = "Bill";
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        var classification = layout;
        bool fallback = false;
        List<Purchase> purchases = [];
        try
        {
            if (classifier.Enabled && mail.Status == "Queued")
            {
                var decision = await classifier.Classify(mail.Subject, mail.Body, ct);
                classification = decision.Kind;
                if (layout == "Bill" && mail.BillId is null && classification is "Bill" or "Review")
                {
                    var purchase = ValidateReceipt(mail, decision, today);
                    if (purchase is not null)
                    {
                        purchases.Add(purchase);
                        classification = "Bill";
                        fallback = decision.Kind == "Review" || decision.Category is null;
                    }
                    else
                    {
                        classification = "Review";
                        mail.Note = "Check the merchant, date, amount, payment reference and category before importing.";
                    }
                }
                RecordDecision(mail, decision, fallback);
            }
            if (classification == layout && layout == "Statement")
            {
                purchases = InboxText.Extract(mail.Body, today);
                if (scanner.IsConfigured && mail.Status != "Approved")
                {
                    var pdf = await db.Bills.SingleAsync(b => b.UserId == mail.UserId && b.Id == mail.BillId, ct);
                    if (mail.Attempts++ >= 60)
                    {
                        throw new TimeoutException();
                    }
                    if (pdf.JobId is null)
                    {
                        pdf.JobId = await statements.Start(await store.ReadAsync(pdf, ct), ct);
                        mail.Status = "Reading";
                        await db.SaveChangesAsync(ct);
                        return;
                    }
                    var extracted = await statements.Poll(pdf.JobId, today, ct);
                    if (extracted is null)
                    {
                        await db.SaveChangesAsync(ct);
                        return;
                    }
                    // This synthetic statement has a text copy. Never book mismatched OCR output.
                    if (!extracted.SequenceEqual(purchases))
                    {
                        throw new InvalidDataException();
                    }
                    purchases = extracted;
                }
            }
            else if (classification == layout && layout == "Bill" && mail.BillId is null && purchases.Count == 0)
            {
                purchases = InboxText.Extract(mail.Body, today);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            classification = "Review";
            mail.Note = "Classification unavailable or uncertain. Check the sample before importing.";
        }

        await using var tx = await db.Database.BeginTransactionAsync(CancellationToken.None);
        var ledger = new Ledger(true) { GuestId = mail.UserId };
        await ledger.PrepareWriteAsync(db, CancellationToken.None);
        if (!await db.Users.AnyAsync(u => u.Id == mail.UserId && u.GuestExpiresAt > DateTimeOffset.UtcNow))
        {
            return;
        }
        mail.Status = "Review";
        if (classification != layout)
        {
            mail.Note ??= "Uncertain email type. Check the content before continuing.";
        }
        else if (classification == "Skip")
        {
            mail.Status = "Skipped";
            mail.Note = "No paid receipt or statement found.";
        }
        else if (layout == "Bill" && mail.BillId is Guid id)
        {
            var bill = await db.Bills.SingleAsync(b => b.Id == id && b.UserId == mail.UserId);
            bill.Stage = scanner.IsConfigured ? BillStage.Uploaded : BillStage.AwaitingConfirmation;
            mail.Status = "Scanning";
            mail.Note = scanner.IsConfigured ? "Reading receipt…" : "Scanning is off. Open the receipt to enter details.";
        }
        else
        {
            if (layout == "Statement")
            {
                var statement = await db.Bills.SingleAsync(b => b.UserId == mail.UserId && b.Id == mail.BillId);
                statement.Stage = BillStage.Completed;
            }
            mail.Status = "Extracted";
            mail.Note = layout == "Statement" ? "Only purchases count. Credits, transfers and refunds are excluded." : fallback ? "Receipt details verified locally." : "Paid receipt";
            foreach (var purchase in purchases)
            {
                var source = Reconciliation.Observe(ledger.Id, purchase.Expense, layout);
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

internal sealed class InboxWorker(IDbContextFactory<RupiqDbContext> factory, IGrainFactory grains,
    ILogger<InboxWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stop))
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(stop);
                var ids = await db.InboxEmails.Where(m => (m.Status == "Queued" || m.Status == "Approved" || m.Status == "Reading") &&
                    db.Users.Any(u => u.Id == m.UserId && u.GuestExpiresAt > DateTimeOffset.UtcNow))
                    .OrderBy(m => m.CreatedAt).Take(8).Select(m => m.Id).ToArrayAsync(stop);
                await Parallel.ForEachAsync(ids, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = stop },
                    async (id, ct) =>
                    {
                        await grains.GetGrain<IEmailProcessingGrain>(id).ProcessAsync().WaitAsync(ct);
                    });
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("Inbox processing interrupted by {Error}", ex.GetType().Name);
            }
        }
    }
}
