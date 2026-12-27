using Microsoft.EntityFrameworkCore;
using Rupiq.Contracts;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal static class ExpenseEndpoints
{
    public static void MapExpenses(this WebApplication app)
    {

        app.MapPost("/api/demo/start", async Task<IResult> (Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            if (!ledger.Sample)
            {
                return Results.BadRequest();
            }
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await Ledger.LockAsync(db, ledger.Id, ct);
            if (!await db.Expenses.AnyAsync(e => e.UserId == ledger.Id, ct))
            {
                await db.SetAuditActorAsync("history-generator", ct);
                var request = new HistoryRequest(3, 50000, [25, 20, 20, 15, 20]);
                db.Expenses.AddRange(SampleHistory.Generate(ledger.Id, DateOnly.FromDateTime(DateTime.Today), request));
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        app.MapGet("/api/expenses", async (InboxSettings inbox, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            var categories = await db.Categories
                .OrderBy(c => c.Id)
                .Select(c => c.Name)
                .ToArrayAsync(ct);

            var items = await db.Expenses
                .Where(e => e.UserId == ledger.Id)
                .Join(db.Categories,
                    e => e.CategoryId,
                    c => c.Id,
                    (e, c) => new { e.Id, e.Merchant, Category = c.Name, e.AmountMinor, e.SpentOn, e.Metadata })
                .OrderByDescending(e => e.SpentOn)
                .ThenByDescending(e => e.Id)
                .Select(e => new ExpenseItem(e.Id, e.Merchant, e.Category, e.AmountMinor, e.SpentOn, ReceiptLine.Read(e.Metadata, e.AmountMinor)))
                .ToArrayAsync(ct);

            return new ExpenseDashboard(ledger.Sample, DateOnly.FromDateTime(DateTime.Today), categories, items,
                ledger.Sample && await db.Expenses.AnyAsync(e => e.UserId == ledger.Id && e.CreatedBy == "history-generator" &&
                    e.BillId == null && !db.TransactionSources.Any(s => s.ExpenseId == e.Id), ct), inbox.EmailCount);
        });

        app.MapPost("/api/expenses/batch", SaveBatch);

        app.MapPost("/api/expenses", async Task<IResult> (CreateExpense request, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            if (!request.IsValid(DateOnly.FromDateTime(DateTime.Today)))
            {
                return Results.BadRequest();
            }

            var category = await db.Categories.SingleOrDefaultAsync(c => c.Name == request.Category, ct);
            if (category is null)
            {
                return Results.BadRequest();
            }

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await ledger.PrepareWriteAsync(db, ct);
            var source = Reconciliation.Observe(ledger.Id, request, "Manual");
            var (expense, matches) = await Reconciliation.Apply(db, source, request.MatchId, ct);
            if (expense is null)
            {
                return Results.Conflict(matches);
            }
            db.TransactionSources.Add(source);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(expense);
        });
    }

    internal static async Task<IResult> SaveBatch(CreateExpense[] entries, Ledger ledger, RupiqDbContext db, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var categories = await db.Categories.Select(x => x.Name).ToArrayAsync(ct);
        if (entries.Length is < 1 or > 8 || entries.Any(x => x == null || x.MatchId != null ||
            !x.IsValid(today) || !categories.Contains(x.Category)))
        {
            return Results.BadRequest();
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await ledger.PrepareWriteAsync(db, ct);
        foreach (var entry in entries)
        {
            var source = Reconciliation.Observe(ledger.Id, entry, "Manual");
            var (expense, _) = await Reconciliation.Apply(db, source, null, ct);
            if (expense == null)
            {
                return Results.Conflict(entry);
            }
            db.TransactionSources.Add(source);
            // Make this row visible to duplicate checks within the same transaction.
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }
}
