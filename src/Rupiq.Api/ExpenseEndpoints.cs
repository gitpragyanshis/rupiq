using Microsoft.EntityFrameworkCore;
using Rupiq.Contracts;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal static class ExpenseEndpoints
{
    public static void MapExpenses(this WebApplication app)
    {
        var ledger = app.Services.GetRequiredService<Ledger>();

        app.MapGet("/api/expenses", async (RupiqDbContext db, CancellationToken ct) =>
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
                    (e, c) => new { e.Id, e.Merchant, Category = c.Name, e.AmountMinor, e.SpentOn })
                .OrderByDescending(e => e.SpentOn)
                .ThenByDescending(e => e.Id)
                .Select(e => new ExpenseItem(e.Id, e.Merchant, e.Category, e.AmountMinor, e.SpentOn))
                .ToArrayAsync(ct);

            return new ExpenseDashboard(ledger.Sample, DateOnly.FromDateTime(DateTime.Today), categories, items);
        });

        app.MapPost("/api/expenses", async Task<IResult> (CreateExpense request, RupiqDbContext db, CancellationToken ct) =>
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
            var expense = request.ToExpense(ledger.Id, category.Id);
            db.Expenses.Add(expense);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(expense.ToItem(category.Name));
        });
    }
}
