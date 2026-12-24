using Microsoft.EntityFrameworkCore;
using Rupiq.Contracts;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal static class ExpenseEndpoints
{
    public static void MapExpenses(this WebApplication app)
    {
        var sample = app.Configuration.GetValue<bool>("SeedSampleData");
        var userId = sample ? LocalProfiles.Sample : LocalProfiles.Personal;

        app.MapGet("/api/expenses", async (RupiqDbContext db, CancellationToken ct) =>
        {
            var categories = await db.Categories.OrderBy(c => c.Id).Select(c => c.Name).ToArrayAsync(ct);
            var items = await (from e in db.Expenses
                               join c in db.Categories on e.CategoryId equals c.Id
                               where e.UserId == userId
                               orderby e.SpentOn descending, e.Id descending
                               select new ExpenseItem(e.Id, e.Merchant, c.Name, e.Amount, e.SpentOn))
                .ToArrayAsync(ct);
            return new ExpenseDashboard(sample, DateOnly.FromDateTime(DateTime.Today), categories, items);
        });

        app.MapPost("/api/expenses", async Task<IResult> (CreateExpense request, RupiqDbContext db, CancellationToken ct) =>
        {
            if (!request.IsValid(DateOnly.FromDateTime(DateTime.Today)))
                return Results.BadRequest();

            var category = await db.Categories.SingleOrDefaultAsync(c => c.Name == request.Category, ct);
            if (category is null) return Results.BadRequest();

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (!sample)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO users (id, display_name) VALUES ({userId}, 'Personal')
                    ON CONFLICT (id) DO NOTHING
                    """, ct);
            }
            var expense = new Expense
            {
                UserId = userId,
                CategoryId = category.Id,
                Merchant = request.Merchant.Trim(),
                Amount = request.Amount,
                SpentOn = request.SpentOn
            };
            db.Expenses.Add(expense);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(new ExpenseItem(expense.Id, expense.Merchant, category.Name, expense.Amount, expense.SpentOn));
        });
    }
}
