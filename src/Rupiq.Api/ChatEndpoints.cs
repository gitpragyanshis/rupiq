using Microsoft.EntityFrameworkCore;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Core.Bills;
using Rupiq.Infrastructure.Data;

internal static class ChatEndpoints
{
    public static void MapChat(this WebApplication app)
    {
        app.MapPost("/api/chat", HandleAsync)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(300000));
    }

    private static async Task<IResult> HandleAsync(ChatRequest question, SpendingChat chat, Ledger ledger,
        RupiqDbContext db, HttpContext context, CancellationToken ct)
    {
        if (context.Request.Headers["X-Rupiq-Client"] != "Blazor" || !question.IsValid())
        {
            return Results.BadRequest();
        }

        context.Response.Headers.CacheControl = "no-store";
        ReceiptFacts? receipt = null;
        if (question.ReceiptId is Guid id)
        {
            var bill = await db.Bills.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == ledger.Id && x.Id == id, ct);
            if (bill is null)
            {
                return Results.NotFound();
            }

            if (bill.Stage is not (BillStage.Completed or BillStage.AwaitingConfirmation))
            {
                return Results.Conflict();
            }

            receipt = new(bill.Merchant, bill.BillDate, bill.TotalMinor, bill.Category, bill.Stage == BillStage.Completed);
        }
        var tools = new SpendingTools(new LedgerReader(db, ledger.Id), DateOnly.FromDateTime(DateTime.Today), receipt);
        return Results.Ok(chat.Reply(question, tools, ct));
    }

    private sealed class LedgerReader(RupiqDbContext db, Guid userId) : ISpendingReader
    {
        public Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct) =>
            db.Expenses.AsNoTracking()
                .Where(e => e.UserId == userId && e.SpentOn >= from && e.SpentOn <= through)
                .Join(db.Categories, e => e.CategoryId, c => c.Id,
                    (e, c) => new ExpenseItem(e.Id, e.Merchant, c.Name, e.AmountMinor, e.SpentOn))
                .ToArrayAsync(ct);
    }
}
