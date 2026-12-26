using Microsoft.EntityFrameworkCore;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Core.Bills;
using Rupiq.Infrastructure.Data;
using Rupiq.Infrastructure.Storage;

internal static class InboxEndpoints
{
    internal static void FilterInbox(InboxBatch batch)
    {
        foreach (var email in batch.Emails)
        {
            // Only known simulator layouts and attachments need the paid processing pipeline.
            if (email.BillId is null && InboxText.Identify(email.Body) == "Skip")
            {
                email.Status = "Skipped";
                email.Note = "No paid receipt or statement found.";
            }
        }
    }

    public static void MapInbox(this WebApplication app)
    {
        var group = app.MapGroup("/api/demo/inbox");
        int limit = Math.Clamp(app.Configuration.GetValue("Demo:MaxInboxBatches", 2), 0, 10);
        group.MapGet("/", async (Ledger ledger, RupiqDbContext db, InboxClassifier classifier, InboxSettings settings, CancellationToken ct) =>
        {
            var user = ledger.Id;
            var batches = await db.Users.Where(u => u.Id == user).Select(u => u.InboxBatches).SingleAsync(ct);
            var emails = await db.InboxEmails.Where(m => m.UserId == user).OrderByDescending(m => m.Received)
                .ThenByDescending(m => m.CreatedAt).ThenBy(m => m.Id).ToListAsync(ct);
            var sources = await db.TransactionSources.Where(s => s.UserId == user && s.EmailId != null).ToListAsync(ct);
            var bills = await db.Bills.Where(b => b.UserId == user && b.Source == "Inbox").ToDictionaryAsync(b => b.Id, ct);
            List<InboxMessage> results = [];
            foreach (var m in emails)
            {
                List<InboxLine> lines = [];
                foreach (var s in sources.Where(s => s.EmailId == m.Id))
                {
                    var pending = s.ExpenseId == null;
                    lines.Add(new(s.Id, s.Merchant, s.AmountMinor, s.SpentOn, s.Category, s.Kind, s.Linked,
                        pending, pending ? await Reconciliation.Candidates(db, s, ct) : []));
                }
                var status = m.Status is "Queued" or "Approved" or "Reading" ? "Processing" : m.Status;
                var note = m.Note;
                if (m.Status == "Scanning")
                {
                    var bill = bills.GetValueOrDefault(m.BillId!.Value);
                    status = bill?.Stage switch
                    {
                        null or BillStage.Discarding or BillStage.Rejected => "Skipped",
                        BillStage.Failed or BillStage.NeedsClarification or BillStage.AwaitingConfirmation => "Review",
                        BillStage.Completed => "Extracted",
                        _ => "Processing"
                    };
                    note = bill?.Notice ?? (status == "Skipped" ? "Receipt removed." :
                        status == "Review" ? "Open the receipt to verify details." : note);
                }
                results.Add(new(m.Id, m.Sender, m.Subject, m.Body, m.Received, status, note, m.BillId, m.Status == "Scanning" || (m.Status == "Extracted" && m.BillId.HasValue && bills.ContainsKey(m.BillId.Value)), lines.ToArray()));
            }
            return new InboxSnapshot(results.ToArray(), Math.Max(0, limit - batches), classifier.Enabled, settings.EmailCount, settings.FinancialEmailCount);
        });
        group.MapPost("/", async Task<IResult> (Ledger ledger, RupiqDbContext db, ReceiptStore store, IInboxSource source, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await ledger.PrepareWriteAsync(db, ct);
            var user = await db.Users.SingleAsync(u => u.Id == ledger.Id, ct);
            if (user.InboxBatches >= limit || user.GuestExpiresAt <= DateTimeOffset.UtcNow)
            {
                return Results.StatusCode(429);
            }
            var batch = source.Generate(user.Id, DateOnly.FromDateTime(DateTime.Today), user.InboxBatches++);
            FilterInbox(batch);
            db.InboxEmails.AddRange(batch.Emails);
            db.Bills.AddRange(batch.Attachments.Select(a => a.Bill));
            await db.SaveChangesAsync(ct);
            try
            {
                foreach (var (bill, content) in batch.Attachments)
                {
                    await store.PutAsync(bill, content, ct);
                }
                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None);
                foreach (var (bill, _) in batch.Attachments)
                {
                    if (!await db.Bills.AsNoTracking().AnyAsync(b => b.Id == bill.Id))
                    {
                        await store.DeleteAsync(bill, CancellationToken.None);
                    }
                }
                throw;
            }
            return Results.Accepted();
        });
        group.MapPost("/{id:guid}/{action}", async Task<IResult> (Guid id, string action, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await ledger.PrepareWriteAsync(db, ct);
            var mail = await db.InboxEmails.SingleOrDefaultAsync(m => m.UserId == ledger.Id && m.Id == id, ct);
            if (mail?.Status != "Review" || action is not ("skip" or "approve") ||
                await db.TransactionSources.AnyAsync(s => s.UserId == ledger.Id && s.EmailId == id, ct))
            {
                return Results.Conflict();
            }
            mail.Status = action == "skip" ? "Skipped" : "Approved";
            mail.Note = null;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok();
        });
        group.MapPost("/resolve/{id:guid}", async Task<IResult> (Guid id, MatchDecision choice, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await ledger.PrepareWriteAsync(db, ct);
            var source = await db.TransactionSources.SingleOrDefaultAsync(s => s.UserId == ledger.Id &&
                s.Id == id && s.ExpenseId == null && s.EmailId != null, ct);
            if (source is null || (await Reconciliation.Apply(db, source, choice.ExpenseId, ct)).Item is null)
            {
                return Results.Conflict();
            }
            var mail = await db.InboxEmails.SingleAsync(m => m.Id == source.EmailId && m.UserId == ledger.Id, ct);
            if (!await db.TransactionSources.AnyAsync(s => s.UserId == ledger.Id && s.EmailId == mail.Id && s.Id != id && s.ExpenseId == null, ct))
            {
                mail.Status = "Extracted";
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok();
        });
    }
}
