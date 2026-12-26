using Microsoft.EntityFrameworkCore;
using Rupiq.Contracts;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal static class Reconciliation
{
    public static TransactionSource Observe(Guid userId, CreateExpense request, string kind) => new()
    {
        UserId = userId,
        Merchant = request.Merchant.Trim(),
        SpentOn = request.SpentOn,
        AmountMinor = request.AmountMinor,
        Category = request.Category,
        Kind = kind
    };

    public static async Task<ExpenseItem[]> Candidates(RupiqDbContext db, TransactionSource source, CancellationToken ct)
    {
        var start = DateOnly.FromDayNumber(Math.Max(0, source.SpentOn.DayNumber - 3));
        var end = source.SpentOn.AddDays(3);
        var sameReference = db.TransactionSources.Where(s => source.Reference != null &&
            s.UserId == source.UserId && s.Reference == source.Reference && s.ExpenseId != null)
            .Select(s => s.ExpenseId);
        var rows = await db.Expenses.AsNoTracking().Where(e => e.UserId == source.UserId &&
            ((e.AmountMinor == source.AmountMinor && e.SpentOn >= start && e.SpentOn <= end) ||
             sameReference.Contains(e.Id)))
            .Join(db.Categories, e => e.CategoryId, c => c.Id, (e, c) => new { Expense = e, c.Name, ReferenceMatch = sameReference.Contains(e.Id) })
            .ToListAsync(ct);
        return rows.Where(r => TransactionMatch.Candidate(source, r.Expense) || (r.ReferenceMatch && (source.Reference?.StartsWith("invoice:") != true || TransactionMatch.SameReferenceDetails(source.Merchant, r.Expense.Merchant))))
            .Select(r => r.Expense.ToItem(r.Name)).ToArray();
    }

    // All callers hold the same PostgreSQL transaction lock for this user.
    // null asks for automatic resolution, Guid.Empty explicitly confirms a distinct purchase.
    public static async Task<(ExpenseItem? Item, ExpenseItem[] Matches)> Apply(
        RupiqDbContext db, TransactionSource source, Guid? decision, CancellationToken ct)
    {
        var matches = await Candidates(db, source, ct);
        if (source.Reference is not null)
        {
            var ids = await db.TransactionSources.Where(s => s.UserId == source.UserId &&
                s.Reference == source.Reference && s.ExpenseId != null)
                .Select(s => s.ExpenseId).Distinct().ToListAsync(ct);
            if (ids.Count == 1 && matches.Any(m => m.Id == ids[0] && m.AmountMinor == source.AmountMinor && m.SpentOn == source.SpentOn &&
                TransactionMatch.SameReferenceDetails(source.Merchant, m.Merchant)))
            {
                decision = ids[0];
            }
        }
        if (decision is null && matches.Length > 0)
        {
            return (null, matches);
        }
        if (decision is Guid id && id != Guid.Empty)
        {
            var existing = matches.SingleOrDefault(m => m.Id == id);
            if (existing is not null)
            {
                source.ExpenseId = existing.Id;
                source.Linked = true;
                var lines = ReceiptLine.Read(source.Metadata, existing.AmountMinor);
                if (lines.Length > 0)
                {
                    var row = await db.Expenses.SingleAsync(x => x.UserId == source.UserId && x.Id == existing.Id, ct);
                    if (ReceiptLine.Read(row.Metadata, row.AmountMinor).Length == 0)
                    {
                        row.Metadata = ReceiptLine.Store(row.Metadata, lines, row.AmountMinor);
                    }
                }
            }
            return (existing, matches);
        }
        var category = await db.Categories.SingleAsync(c => c.Name == source.Category, ct);
        var expense = new Expense
        {
            Id = Guid.NewGuid(),
            UserId = source.UserId,
            BillId = source.BillId,
            Metadata = ReceiptLine.Store(null, ReceiptLine.Read(source.Metadata, source.AmountMinor), source.AmountMinor),
            Merchant = source.Merchant,
            CategoryId = category.Id,
            AmountMinor = source.AmountMinor,
            SpentOn = source.SpentOn
        };
        source.ExpenseId = expense.Id;
        db.Expenses.Add(expense);
        return (expense.ToItem(category.Name), matches);
    }
}
