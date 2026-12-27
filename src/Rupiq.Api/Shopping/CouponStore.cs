using Microsoft.EntityFrameworkCore;
using Rupiq.Contracts;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal static class CouponStore
{
    internal record Merchant(string Name, string Category, string Domain);
    internal static readonly Merchant[] Merchants =
    [
        new("BigBasket", "Groceries", "bigbasket.com"), new("Swiggy", "Dining", "swiggy.com"),
        new("Myntra", "Shopping", "myntra.com"), new("Uber", "Travel", "uber.com"),
        new("Airtel", "Bills", "airtel.in"), new("Amazon", "Shopping", "amazon.in"),
        new("Flipkart", "Shopping", "flipkart.com"), new("Croma", "Shopping", "croma.com"),
        new("Reliance Digital", "Shopping", "reliancedigital.in"), new("Apple", "Shopping", "apple.com"),
        new("Zepto", "Groceries", "zepto.com"), new("Blinkit", "Groceries", "blinkit.com"),
        new("Zomato", "Dining", "zomato.com"), new("Samsung", "Shopping", "samsung.com")
    ];

    public static void MapCoupons(this WebApplication app)
    {
        app.MapGet("/api/coupons", (Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
            Read(db, ledger.Id, DateOnly.FromDateTime(DateTime.Today), ct));

        app.MapGet("/api/coupons/progress", async (Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            var states = await Messages(db, ledger.Id).Select(m => m.Status).ToArrayAsync(ct);
            return new CouponProgress(states.Count(s => s is "Queued" or "Approved"), states.Count(s => s == "Review"));
        });

        app.MapPost("/api/coupons/{id:guid}/redeem", async (Guid id, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var changed = await db.Coupons.Where(c => c.Id == id && c.UserId == ledger.Id && !c.Redeemed && c.Expires >= today)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Redeemed, true), ct);
            return changed == 1 ? Results.NoContent() : Results.NotFound();
        });

        app.MapPost("/api/demo/coupons", async Task<IResult> (int count, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            if (count is < 1 or > 100 || !ledger.Sample)
            {
                return Results.BadRequest();
            }
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await ledger.PrepareWriteAsync(db, ct);
            int existing = await MessageCount(db, ledger.Id, ct);
            if (existing + count > 100)
            {
                return Results.StatusCode(429);
            }
            var today = DateOnly.FromDateTime(DateTime.Today);
            var history = await History(db, ledger.Id, today, ct);
            var stores = Merchants.OrderByDescending(m => history.Count(h => h.Merchant.Equals(m.Name, StringComparison.OrdinalIgnoreCase)))
                .ThenByDescending(m => history.Count(h => h.Category == m.Category)).ToArray();
            for (int i = existing; i < existing + count; i++)
            {
                var email = Simulate(ledger.Id, stores[i % stores.Length], today, i);
                db.InboxEmails.Add(email);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Accepted();
        });
    }

    // Include queued and unsuccessful promotions in the workspace limit.
    internal static Task<int> MessageCount(RupiqDbContext db, Guid user, CancellationToken ct) =>
        Messages(db, user).CountAsync(ct);

    private static IQueryable<InboxEmail> Messages(RupiqDbContext db, Guid user) =>
        db.InboxEmails.Where(m => m.UserId == user && m.Subject.StartsWith("Save ") && m.Subject.Contains(" with DEMO"));

    internal static InboxEmail Simulate(Guid user, Merchant store, DateOnly today, int index, bool matching = false)
    {
        var code = $"DEMO{store.Name[..3].ToUpperInvariant()}{index + 1:D3}";
        int percent = 10 + index % 4 * 5;
        int minimum = store.Category switch
        {
            "Travel" => 150,
            "Shopping" => 799,
            "Dining" => 299,
            _ => 499
        };
        int cap = 100 + index % 5 * 50;
        if (matching)
        {
            minimum = 0;
            percent = 15;
            cap = 1500;
        }
        var expires = today.AddDays(!matching && index % 10 == 9 ? -1 : 2 + index % 14);
        return new InboxEmail
        {
            UserId = user,
            Sender = store.Name,
            Subject = $"Save {percent}% with {code}",
            Received = today,
            Body = FormattableString.Invariant($"Use {code} for {percent}% off orders of ₹{minimum} or more at {store.Name}, up to ₹{cap}. Valid through {expires:dd MMM yyyy}. One use. Cannot be combined. Simulation only.")
        };
    }

    internal static Task<ExpenseItem[]> History(RupiqDbContext db, Guid user, DateOnly today, CancellationToken ct) =>
        db.Expenses.Where(e => e.UserId == user && e.SpentOn >= today.AddDays(-89) && e.SpentOn <= today)
            .Join(db.Categories, e => e.CategoryId, c => c.Id,
                (e, c) => new ExpenseItem(e.Id, e.Merchant, c.Name, e.AmountMinor, e.SpentOn, null)).ToArrayAsync(ct);

    public static async Task<CouponCard[]> Read(RupiqDbContext db, Guid user, DateOnly today, CancellationToken ct)
    {
        var rows = await Rows(db, user, ct);
        if (rows.Length == 0)
        {
            return [];
        }
        return Rank(rows, await History(db, user, today, ct), today);
    }

    internal static async Task<(Coupon Coupon, string Body)[]> Rows(RupiqDbContext db, Guid user, CancellationToken ct)
    {
        var rows = await (from c in db.Coupons.AsNoTracking()
                          join m in db.InboxEmails on c.EmailId equals m.Id
                          where c.UserId == user && m.UserId == user
                          select new
                          {
                              Coupon = c,
                              m.Body
                          }).ToArrayAsync(ct);
        return rows.Select(r => (r.Coupon, r.Body)).ToArray();
    }

    internal static CouponCard[] Rank(IEnumerable<(Coupon Coupon, string Body)> rows, ExpenseItem[] history, DateOnly today)
    {
        return rows.Select(row =>
        {
            var c = row.Coupon;
            var purchases = history.Where(e => e.Merchant.Equals(c.Merchant, StringComparison.OrdinalIgnoreCase)).ToArray();
            bool exact = purchases.Length > 0;
            if (!exact)
            {
                purchases = history.Where(e => e.Category == c.Category).ToArray();
            }
            long typical = purchases.Length == 0 ? 0 : purchases.Sum(e => e.AmountMinor) / purchases.Length;
            var label = exact ? c.Merchant : c.Category;
            var reason = purchases.Length switch
            {
                0 => "No matching purchases in the last 90 days.",
                1 => $"Your last {label} purchase was ₹{typical / 100m:0.##}.",
                _ => $"Your {purchases.Length} {label} purchases averaged ₹{typical / 100m:0.##} over 90 days."
            };
            var card = new CouponCard(c.Id, c.Merchant, c.Category, c.Code, c.Percent, c.MinimumMinor, c.CapMinor,
                c.Expires, c.Redeemed, c.Expires < today, reason, 0, row.Body);
            return (Card: card with
            {
                EstimatedSaving = card.Saving(typical)
            }, Exact: exact, Count: purchases.Length);
        }).OrderByDescending(x => x.Card.Active).ThenByDescending(x => x.Card.EstimatedSaving > 0)
            .ThenByDescending(x => x.Exact).ThenByDescending(x => x.Count).ThenByDescending(x => x.Card.EstimatedSaving)
            .ThenBy(x => x.Card.Expires).ThenBy(x => x.Card.Code, StringComparer.Ordinal).Select(x => x.Card).ToArray();
    }
}
