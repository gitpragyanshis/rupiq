using Microsoft.EntityFrameworkCore;
using Rupiq.Contracts;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;
using static ReconciliationChain;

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

    public static async Task<ExpenseItem[]> Candidates(RupiqDbContext db, TransactionSource source, CancellationToken ct) =>
        (await FindMatches(db, source, ct)).Matches;

    private static async Task<(ExpenseItem[] Matches, Guid? UniqueReferenceId)> FindMatches(
        RupiqDbContext db, TransactionSource source, CancellationToken ct)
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
        // Count distinct referenced expenses before filtering merchant-scoped invoices.
        // Multiple sources can point to one expense, but two expenses make the reference ambiguous.
        var referenceIds = rows.Where(r => r.ReferenceMatch).Select(r => r.Expense.Id).Distinct().Take(2).ToArray();
        var matches = rows.Where(r => TransactionMatch.Candidate(source, r.Expense) ||
                (r.ReferenceMatch && (source.Reference?.StartsWith("invoice:", StringComparison.Ordinal) != true ||
                    TransactionMatch.SameReferenceDetails(source.Merchant, r.Expense.Merchant))))
            .OrderByDescending(r => r.Expense.SpentOn).ThenBy(r => r.Expense.Id)
            .Select(r => r.Expense.ToItem(r.Name)).ToArray();
        return (matches, referenceIds.Length == 1 ? referenceIds[0] : null);
    }

    // All callers hold the same PostgreSQL transaction lock for this user.
    // null asks for automatic resolution, Guid.Empty explicitly confirms a distinct purchase.
    public static async Task<(ExpenseItem? Item, ExpenseItem[] Matches)> Apply(
        RupiqDbContext db, TransactionSource source, Guid? decision, CancellationToken ct)
    {
        var (matches, uniqueReferenceId) = await FindMatches(db, source, ct);
        var resolution = Resolve(source, matches, uniqueReferenceId, decision);
        switch (resolution.Action)
        {
            case Outcome.Review:
            case Outcome.InvalidChoice:
                return (null, matches);
            case Outcome.Link:
                var existing = resolution.Existing ?? throw new InvalidOperationException("Missing expense for link.");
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
                return (existing, matches);
            case Outcome.Create:
                break;
            default:
                throw new InvalidOperationException("Unknown reconciliation outcome.");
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
