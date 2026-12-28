using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Rupiq.Contracts;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal static class Wishlist
{
    private record Search(string Product, DealFinder.Listing[] Listings, DateTimeOffset Time);

    // Only the server can provide prices. The chat receives a short-lived, workspace-bound reference.
    internal static Guid Remember(HttpContext context, Guid owner, string product, DealFinder.Listing[] listings, DateTimeOffset? checkedAt = null)
    {
        var id = Guid.NewGuid();
        context.RequestServices.GetRequiredService<IMemoryCache>().Set((owner, id),
            new Search(product, listings, checkedAt ?? DateTimeOffset.UtcNow), TimeSpan.FromHours(1));
        return id;
    }

    internal static void MapWishlist(this WebApplication app)
    {
        app.MapGet("/api/wishlist", async (Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            var items = await db.Wishes.AsNoTracking().Where(w => w.UserId == ledger.Id)
                .OrderByDescending(w => w.CreatedAt).ToArrayAsync(ct);
            var cards = await CouponStore.Read(db, ledger.Id, DateOnly.FromDateTime(DateTime.Today), ct);
            return items.Select(w => Describe(w, cards, ledger.Sample)).ToArray();
        });
        app.MapPost("/api/wishlist", Save);
        app.MapPost("/api/wishlist/{id:guid}/refresh", Refresh);
        app.MapPost("/api/demo/wishlist/{id:guid}/coupon", Simulate);
        app.MapDelete("/api/wishlist/{id:guid}", async (Guid id, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
            await db.Wishes.Where(w => w.UserId == ledger.Id && w.Id == id).ExecuteDeleteAsync(ct) == 1
                ? Results.NoContent() : Results.NotFound());
    }

    internal static async Task<IResult> Save(SaveWish input, Ledger ledger, RupiqDbContext db, IMemoryCache cache, CancellationToken ct)
    {
        if (input.Target is <= 0 or > 99999999 || decimal.Round(input.Target, 2) != input.Target)
        {
            return Results.BadRequest();
        }
        if (!cache.TryGetValue((ledger.Id, input.SearchId), out Search? search) || search == null)
        {
            return Results.NotFound();
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await ledger.PrepareWriteAsync(db, ct);
        var key = search.Product.ToUpperInvariant();
        var wish = await db.Wishes.SingleOrDefaultAsync(w => w.UserId == ledger.Id && w.ProductKey == key, ct);
        if (wish == null)
        {
            wish = new Wish { UserId = ledger.Id, Product = search.Product, ProductKey = key };
            db.Wishes.Add(wish);
        }
        wish.TargetMinor = (long)(input.Target * 100);
        if (search.Listings.Length > 0 && (wish.CheckedAt == null || wish.CheckedAt < search.Time))
        {
            wish.Listings = JsonSerializer.Serialize(search.Listings);
            wish.CheckedAt = search.Time;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> Refresh(Guid id, Ledger ledger, RupiqDbContext db, DealFinder finder, CancellationToken ct)
    {
        var item = await db.Wishes.AsNoTracking().SingleOrDefaultAsync(w => w.UserId == ledger.Id && w.Id == id, ct);
        if (item == null)
        {
            return Results.NotFound();
        }
        var time = DateTimeOffset.UtcNow;
        DealFinder.Listing[] listings;
        try
        {
            listings = (await finder.Lookup(ledger.Id, item.Product, DateOnly.FromDateTime(DateTime.Today), ct, _ => { }, refresh: true)).Listings;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException
            or InvalidOperationException or JsonException or OperationCanceledException)
        {
            return Results.StatusCode(503);
        }
        if (listings.Length == 0)
        {
            return Results.UnprocessableEntity();
        }
        var json = JsonSerializer.Serialize(listings);
        await db.Wishes.Where(w => w.UserId == ledger.Id && w.Id == id && (w.CheckedAt == null || w.CheckedAt < time))
            .ExecuteUpdateAsync(u => u.SetProperty(w => w.Listings, json).SetProperty(w => w.CheckedAt, time), ct);
        return Results.NoContent();
    }

    private static DealCost[] Prices(Wish wish) =>
        DealCost.Rank((JsonSerializer.Deserialize<DealFinder.Listing[]>(wish.Listings) ?? [])
            .Where(item => item.Area == ShoppingLocation.Current.Label && item.DeliveryEstimate != null));

    internal static WishCard Describe(Wish wish, CouponCard[] cards, bool sample)
    {
        var costs = Prices(wish);
        var first = costs.FirstOrDefault();
        var target = wish.TargetMinor / 100m;
        // Without a live listing the demo can illustrate an Amazon order at the user's target only.
        var offers = costs.Select(c => (Merchant: DealFinder.Merchant(c.Item.Url)!, Price: c.Item.Price,
            BeforeCoupon: c.KnownCost + c.Discount, c.Complete, Url: (string?)c.Item.Url)).ToList();
        if (sample && first == null)
        {
            offers.Add(("Amazon", target, target, false, null));
        }
        var match = (from offer in offers
                     from card in cards
                     where card.Merchant == offer.Merchant
                     let saving = card.Saving((long)(offer.Price * 100)) / 100m
                     where saving > 0
                     let total = offer.BeforeCoupon - saving
                     orderby offer.Complete descending, total, card.Expires, card.Code
                     select new WishMatch(card.Merchant, card.Code, card.Expires, saving, total, offer.Complete, offer.Url))
                     .FirstOrDefault();
        return new(wish.Id, wish.Product, target, wish.CheckedAt, offers.FirstOrDefault().Merchant,
            first?.Item.Url, first?.KnownCost, first?.Complete == true, match);
    }

    internal static async Task<IResult> Simulate(Guid id, Ledger ledger, RupiqDbContext db, CancellationToken ct)
    {
        if (!ledger.Sample)
        {
            return Results.BadRequest();
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await ledger.PrepareWriteAsync(db, ct);
        var wish = await db.Wishes.SingleOrDefaultAsync(w => w.UserId == ledger.Id && w.Id == id, ct);
        if (wish == null)
        {
            return Results.NotFound();
        }
        var count = await CouponStore.MessageCount(db, ledger.Id, ct);
        if (count >= 100)
        {
            return Results.StatusCode(429);
        }
        var merchant = Describe(wish, [], true).Merchant;
        var store = CouponStore.Merchants.Single(m => m.Name == merchant);
        var mail = CouponStore.Simulate(ledger.Id, store, DateOnly.FromDateTime(DateTime.Today), count, matching: true);
        db.InboxEmails.Add(mail);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
