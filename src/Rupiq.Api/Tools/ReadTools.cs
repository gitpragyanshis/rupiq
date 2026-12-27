using Microsoft.EntityFrameworkCore;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

// Request-scoped reads. No write endpoints, refresh operations or model-supplied workspace IDs.
internal sealed class ReadTools(Guid owner, bool sample, IDbContextFactory<RupiqDbContext> factory, DealFinder finder, DateOnly today)
{
    internal sealed record Result(string Summary, string Details, decimal? Cost, bool Refine, string[] Models, bool OfferBrowse = false);

    // Each branch owns one result slot and a separate context. Only the join reads the slots.
    private (Coupon Coupon, string Body)[] rows = [];
    private Wish[] items = [];
    private ExpenseItem[] history = [];
    private SmartBuy.SearchResult? search;

    public async Task Search(ShoppingPrompt prompt, Action<string, DealFinder.Listing[], DateTimeOffset>? capture, CancellationToken ct)
    {
        search = await SmartBuy.SearchProducts(owner, prompt, finder, today, capture, ct);
    }

    public async Task Coupons(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        rows = await CouponStore.Rows(db, owner, ct);
    }

    public async Task History(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        history = await CouponStore.History(db, owner, today, ct);
    }

    public async Task Wishes(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        items = await db.Wishes.AsNoTracking().Where(w => w.UserId == owner)
            .OrderByDescending(w => w.CreatedAt).ThenBy(w => w.Id).Take(10).ToArrayAsync(ct);
    }

    public Result Combine(ReadPlan plan, string question, ShoppingPrompt? prompt, bool preview = false)
    {
        var summaries = new List<string>();
        var details = new List<string>();
        var coupons = plan.Names.Contains(ReadPlan.Coupons);
        var wishes = plan.Names.Contains(ReadPlan.Wishes);
        var cards = CouponStore.Rank(rows, history, today);
        if (!preview && search != null)
        {
            var report = search.Report;
            if (search.Listings is { } listings)
            {
                using var comparison = WorkflowTrace.Source.StartActivity("tool.compare_offers");
                report = SmartBuy.CompareOffers(listings, cards, search.CheckedAt);
                if (search.Cached)
                {
                    report += "\nCached search · refresh from your wishlist for a new check.";
                }
                if (listings.Length > 0)
                {
                    var stores = listings.Select(l => DealFinder.Merchant(l.Item.Url)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var frequent = history.Where(e => stores.Contains(e.Merchant)).GroupBy(e => e.Merchant, StringComparer.OrdinalIgnoreCase)
                        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                    if (frequent != null)
                    {
                        report += $"\n\nYou made {frequent.Count()} purchase(s) at {frequent.Key} in the last 90 days.";
                    }
                }
            }
            var parts = report.Split('\n', 2);
            summaries.Add(parts[0]);
            if (parts.Length > 1)
            {
                details.Add(parts[1]);
            }
        }
        if (coupons)
        {
            // A shopping budget is not an order subtotal.
            var report = SmartBuy.SearchCoupons(cards, prompt == null ? question : "", sample, plan.Stores);
            // Keep thresholds, caps and eligibility together in the original evidence.
            var first = report.Split("\n\n").ElementAtOrDefault(1);
            summaries.Add(first == null ? report : (sample ? "Simulated coupon · " : "Saved coupon · ") + string.Join(" · ", first.Split(" · ", 3).Take(2)));
            details.Add(report);
        }
        if (wishes)
        {
            var lines = items.Select(w => Describe(Wishlist.Describe(w, cards, sample))).ToArray();
            summaries.Add(lines.Length == 0 ? "Your wishlist is empty." : "Latest wishlist item · " + lines[0]);
            if (lines.Length > 0)
            {
                details.Add("Recent wishlist items · last checked prices\n" + string.Join("\n", lines));
            }
        }
        if (plan.Names.Contains(ReadPlan.Insights))
        {
            using var insights = preview ? null : WorkflowTrace.Source.StartActivity("tool.get_spending_insights");
            var confirmed = !preview && search is { Refine: false, Best.Complete: true } ? search.Best.KnownCost : (decimal?)null;
            summaries.Add(Insights(history, today, !preview && prompt != null, confirmed));
        }
        if (preview)
        {
            return new(string.Join("\n", summaries), "", null, false, []);
        }
        return new(string.Join("\n", summaries), string.Join("\n\n", details), search?.Best?.KnownCost, search?.Refine == true, search?.Models ?? [], search?.Listings is { Length: 0 });
    }

    internal static string Describe(WishCard wish)
    {
        var price = wish.Cost == null ? "price unavailable" :
            $"₹{wish.Cost:0.##}{(wish.Complete ? "" : " plus unknown fees")} ({wish.CheckedAt:dd MMM yyyy})";
        var offer = wish.Match is { Url: not null } match ? $" · {match.Code} could save ₹{match.Saving:0.##} separately" : "";
        return $"{wish.Product} · target ₹{wish.Target:0.##} · {price}{offer}";
    }

    internal static string Insights(ExpenseItem[] expenses, DateOnly today, bool shopping, decimal? confirmed)
    {
        var month = expenses.Where(e => e.SpentOn >= new DateOnly(today.Year, today.Month, 1) && e.SpentOn <= today).ToArray();
        var total = month.Sum(e => e.AmountMinor) / 100m;
        var summary = $"You’ve recorded ₹{total:0.##} this month.";
        if (shopping)
        {
            summary += confirmed.HasValue ? $" With this purchase, that would be ₹{total + confirmed:0.##}."
                : " I couldn’t verify the full purchase cost.";
            summary += " Spending alone can’t establish affordability.";
        }
        if (SpendingTip.ForMonth(month, today) is { } tip)
        {
            summary += $" Cutting {tip.Category} spending by 10% would save ₹{tip.SavingMinor / 100m:0.##}.";
        }
        return summary;
    }
}
