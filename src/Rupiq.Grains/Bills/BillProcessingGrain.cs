using Microsoft.EntityFrameworkCore;
using Orleans;
using Rupiq.AI.Workflows;
using Rupiq.Core;
using Rupiq.Core.Bills;
using Rupiq.Infrastructure.Data;
using Rupiq.Infrastructure.Storage;

namespace Rupiq.Grains.Bills;

// Each call advances one durable step. A restart resumes polling the same Sarvam job.
public sealed class BillProcessingGrain(IDbContextFactory<RupiqDbContext> factory,
    ReceiptStore store, IBillIngestionWorkflow ai, IReceiptScreening screening) : Grain, IBillProcessingGrain
{
    public async Task<BillStage> GetStageAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var id = this.GetPrimaryKey();
        return await db.Bills.Where(b => b.Id == id).Select(b => b.Stage).SingleAsync();
    }

    public async Task ProcessAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = timeout.Token;
        await using var db = await factory.CreateDbContextAsync(ct);
        var bill = await db.Bills.FindAsync([this.GetPrimaryKey()], ct);
        if (bill is null)
        {
            return;
        }

        if (bill.Stage == BillStage.Discarding)
        {
            await store.DeleteAsync(bill, ct);
            db.Bills.Remove(bill);
        }
        else if (bill.Stage is BillStage.Uploaded or BillStage.ReadyToExtract or BillStage.Extracting)
        {
            try
            {
                await AdvanceAsync(bill, ct);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Reuse the existing extraction job on network errors or timeouts.
                if (ex is InvalidDataException or HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound })
                {
                    bill.JobId = null;
                }

                bill.Stage = BillStage.Failed;
                bill.Notice = ex switch
                {
                    HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden }
                        => "Rupiq AI couldn’t connect to the scanning service. Try again later or enter the details manually.",
                    HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests }
                        => "Scan limit reached. Try later or enter the expense manually.",
                    HttpRequestException { StatusCode: System.Net.HttpStatusCode.PaymentRequired }
                        => "Rupiq AI has run out of scan credits. You can still enter the details manually.",
                    _ => "I couldn't finish reading this bill. Retry or enter the details yourself."
                };
            }
        }
        else
        {
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.SetAuditActorAsync("bill-processor");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private async Task AdvanceAsync(Bill bill, CancellationToken ct)
    {
        if (!ai.IsConfigured)
        {
            bill.Stage = BillStage.Failed;
            bill.Notice = "Rupiq AI scanning isn’t configured. You can enter the details manually.";
            return;
        }

        if (bill.Stage is BillStage.Uploaded or BillStage.ReadyToExtract)
        {
            var bytes = await store.ReadAsync(bill, ct);
            // ReadyToExtract means a user explicitly approved an uncertain result.
            if (bill.Stage == BillStage.Uploaded)
            {
                var decision = await screening.DecideAsync(bytes, ct);
                if (decision == ScanDecision.Reject)
                {
                    await RejectAsync(bill, ct);
                    return;
                }
                if (decision != ScanDecision.Scan)
                {
                    bill.Stage = BillStage.NeedsClarification;
                    bill.Notice = "I couldn't verify the first page. Is this your bill? A full scan costs extra.";
                    return;
                }
            }
            bill.JobId = await ai.StartAsync(bill, bytes, ct);
            bill.Stage = BillStage.Extracting;
            return;
        }

        var result = await ai.PollAsync(bill.JobId!, ct);
        if (result is null)
        {
            if (++bill.PollCount >= 100)
            {
                throw new TimeoutException();
            }

            return;
        }
        bill.DocumentType = result.DocumentType;
        bill.Handwritten |= result.Handwritten;
        bill.Category = null;
        if (result.DocumentType == "unrelated")
        {
            await RejectAsync(bill, ct);
            return;
        }
        bill.Merchant = result.Merchant;
        if (result.Reference is not null || result.Items is { Length: > 0 })
        {
            bill.Metadata = System.Text.Json.JsonSerializer.SerializeToElement(new
            {
                reference = result.Reference,
                items = result.Items
            });
        }
        if (result.Merchant is not null)
        {
            // A consistent past choice for this profile takes precedence over a model guess.
            await using var history = await factory.CreateDbContextAsync(ct);
            var matches = await history.Expenses
                .Where(e => e.UserId == bill.UserId && e.Merchant == result.Merchant)
                .Join(history.Categories, e => e.CategoryId, c => c.Id, (e, c) => c.Name)
                .Distinct().Take(2).ToArrayAsync(ct);
            if (matches.Length == 1)
            {
                bill.Category = matches[0];
            }
            else if (result.DocumentType is "receipt" or "invoice")
            {
                // Optional categorization must never force another paid extraction.
                try
                {
                    bill.Category = await ai.CategorizeAsync(result.Merchant, result.Description, ct);
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                    or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException
                    or FormatException or IOException)
                {
                    bill.Category = null;
                }
            }
        }
        bill.BillDate = result.Date;
        bill.TotalMinor = result.TotalMinor;
        bill.Notice = result.DocumentType == "unclear"
            ? "I couldn't verify the document type. Only save if this is your paid bill. Check all fields and enter the total in INR."
            : result.Currency is not (null or "INR")
            ? "This may be a foreign currency. Only enter an amount you can verify in INR."
            : result.NeedsReview ? "Some details were unclear. Check the original and fill in missing fields."
            : bill.Handwritten ? "I read handwriting. Double-check the digits and date." : "Check the details before saving.";
        bill.Stage = BillStage.AwaitingConfirmation;
    }

    private async Task RejectAsync(Bill bill, CancellationToken ct)
    {
        await store.DeleteAsync(bill, ct);
        // Retain the hash to prevent repeated scans of the same rejected upload.
        bill.Stage = BillStage.Rejected;
        bill.DocumentType = "unrelated";
        bill.Notice = "This doesn't look like a receipt. I removed the file.";
    }
}
