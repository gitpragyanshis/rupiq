using System.Globalization;
using System.Text.RegularExpressions;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;

internal static class SmartBuy
{
    private const string Location = "📍 " + DealFinder.DefaultCity;
    internal const string Prefix = "Smart Buy:";
    private const string SearchIntent = @"(?i)^(?:smart buy:|compare prices? (?:of|for)|find (?:the )?best price for|where (?:can|should) I buy|(?:current |latest )?price (?:of|for)|I (?:want|plan) to buy)\s*";
    internal static bool Handles(string text) => Regex.IsMatch(text, SearchIntent)
        || Regex.IsMatch(text, @"(?i)^(?:show me |show |list |what are |what |which |do i have any |find )?(?:my |available |active |best |any )?(?:coupons?|offers?|deals?)\b");

    internal sealed record SearchResult(string Report, DealCost? Best = null, bool Refine = false, string[]? Models = null)
    {
        public DateTimeOffset CheckedAt
        {
            get; init;
        }
        public bool Cached
        {
            get; init;
        }
        public DealCost[]? Listings
        {
            get; init;
        }
    }

    internal static async Task<SearchResult> SearchProducts(Guid owner, ShoppingPrompt prompt, DealFinder finder, DateOnly today,
        Action<string, DealFinder.Listing[], DateTimeOffset>? capture, CancellationToken ct)
    {
        var (product, budget) = ProductQuery(Prefix + " " + prompt.Product + prompt.Limit);
        if (product.Length is < 2 or > 120 || !Regex.IsMatch(product, @"^[\p{L}\p{M}\p{N} .,'+()&/-]+$") ||
            Regex.IsMatch(product, @"\d{10}|https?[:/]|www\.|\b(?:password|otp|coupon code|api key)\b", RegexOptions.IgnoreCase))
        {
            return new("Enter just a product and variant, for example Smart Buy: Apple AirPods 4. Leave out private details.");
        }
        string[] alternatives = [];
        DealFinder.VerifiedSearch lookup;
        try
        {
            lookup = await finder.Lookup(owner, product, today, ct, names => alternatives = names);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException
            or InvalidOperationException or System.Text.Json.JsonException or OperationCanceledException)
        {
            if (prompt.Explore)
            {
                return new("Live model search is unavailable. Try again later or enter a model code.", Refine: true);
            }
            capture?.Invoke(product, [], DateTimeOffset.UtcNow);
            return new("Live price search is unavailable. I haven’t estimated a price. Ask “My coupons” to check saved offers.");
        }
        var results = lookup.Listings;
        var ranked = DealCost.Rank(results, budget);
        if (prompt.Explore)
        {
            var models = ranked.DistinctBy(c => c.Item.Product, StringComparer.OrdinalIgnoreCase).ToArray();
            return new(DescribeModels(models, results.Length > 0) + (lookup.Cached ? $"\nCached · checked {lookup.CheckedAt:HH:mm} UTC" : ""), models.FirstOrDefault(), true,
                models.Select(c => c.Item.Product).ToArray());
        }
        capture?.Invoke(product, results, lookup.CheckedAt);
        if (ranked.Length == 0 && results.Length > 0)
        {
            return new($"Every listing exceeds your ₹{budget:0.##} limit based on known costs.\n{Location}");
        }
        if (ranked.Length == 0 && ShoppingPrompt.WantsLatest(product))
        {
            var next = alternatives.Length == 0
                ? "I couldn’t confirm a current local listing for the newest model. Try a specific generation."
                : $"I couldn’t confirm which model is newest. I found these local alternatives: {string.Join(", ", alternatives)}. Reply with a generation number to check prices.";
            return new($"{next}\n{Location}", Refine: true);
        }
        return new("", ranked.FirstOrDefault(), ranked.Length == 0)
        {
            Listings = ranked,
            CheckedAt = lookup.CheckedAt,
            Cached = lookup.Cached
        };
    }

    internal static string DescribeModels(DealCost[] models, bool overBudget)
    {
        if (models.Length == 0)
        {
            return (overBudget ? "The models I found exceed your budget. Edit the search to adjust it."
                : "I couldn’t verify local prices for these options. Try changing a preference or entering a specific model.") + $"\n{Location}";
        }
        var lines = models.Select((c, i) => $"{i + 1}. {LocalText(c.Item.Product)} · {DealFinder.Merchant(c.Item.Url)} · ₹{c.KnownCost:0.##}" +
            (c.Complete ? " total" : " plus unknown fees") + $"\n{c.Item.Url}");
        return $"I found these local listings. Select a model to compare sellers.\n{Location}\n\n" + string.Join("\n\n", lines);
    }

    internal static (string Product, decimal? Budget) ProductQuery(string text)
    {
        string product = Regex.Replace(text, SearchIntent, "").Trim().TrimEnd('?');
        product = Regex.Replace(product, $@"(?i)(?:,?\s+(?:(?:in|for|to)\s+)?{DealFinder.City})(?=$|\s+(?:under|up to|within)\b)", "").Trim();
        var limit = Regex.Match(product, @"(?i)\s+(?:under|up to|within)\s*(?:₹|INR|Rs\.?)?\s*([0-9,]+(?:\.[0-9]{1,2})?)$");
        if (limit.Success && decimal.TryParse(limit.Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture, out var amount))
        {
            return (ShoppingPrompt.Normalize(product[..limit.Index].Trim()), amount);
        }
        return (ShoppingPrompt.Normalize(product), null);
    }

    internal static string SearchCoupons(CouponCard[] cards, string text, bool sample, string scope = "")
    {
        var active = cards.Where(c => c.Active);
        var store = CouponStore.Merchants.FirstOrDefault(m => text.Contains(m.Name, StringComparison.OrdinalIgnoreCase));
        if (store != null)
        {
            active = active.Where(c => c.Merchant == store.Name);
        }
        else if (scope.Length > 0)
        {
            var stores = scope.Split(',', StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
            active = active.Where(c => stores.Contains(c.Merchant));
        }
        var normalized = InboxText.NormalizeDigits(text).Replace(",", "");
        var match = Regex.Match(normalized, @"(?i)(?:₹|INR|Rs\.?|\bfor)\s*([0-9]{1,8}(?:\.[0-9]{1,2})?)\b");
        long? subtotal = match.Success ? (long)(decimal.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 100) : null;
        if (subtotal is long amount)
        {
            active = active.Where(c => c.Saving(amount) > 0).OrderByDescending(c => c.Saving(amount)).ThenBy(c => c.Expires)
                .ThenBy(c => c.Code, StringComparer.Ordinal);
        }
        var picks = active.DistinctBy(c => c.Merchant).Take(4).ToArray();
        if (picks.Length == 0)
        {
            return "No eligible coupons found." + (sample ? " Try Simulate coupon emails on Overview." : " Sample coupons stay in the sample workspace.");
        }
        return (sample ? "Simulated offers only. " : "") + "One coupon per order.\n\n" + string.Join("\n\n", picks.Select(c =>
            $"{c.Merchant} · {c.Code} · {c.Percent}% off ₹{c.MinimumMinor / 100m:0.##}+ up to ₹{c.CapMinor / 100m:0.##} · expires {c.Expires:dd MMM yyyy}\n" +
            (subtotal is long value ? $"Save ₹{c.Saving(value) / 100m:0.##}. Pay ₹{(value - c.Saving(value)) / 100m:0.##} before fees."
            : c.Reason + (c.EstimatedSaving > 0 ? $" Estimated saving ₹{c.EstimatedSaving / 100m:0.##} on a similar order." : ""))));
    }

    internal static string CompareOffers(DealCost[] listings, CouponCard[] cards, DateTimeOffset at)
    {
        if (listings.Length == 0)
        {
            return $"I couldn’t confirm both the current price and local availability. No price was used in the calculation.\n{Location}";
        }
        var best = listings[0];
        string headline = best.Complete
            ? $"Lowest confirmed total · {DealFinder.Merchant(best.Item.Url)} ₹{best.KnownCost:0.##}"
            : "No complete total confirmed. Check missing fees before comparing.";
        var lines = new List<string> { $"{headline}\n{Location} · Searched {at:dd MMM yyyy HH:mm} UTC. Confirm PIN code and terms at checkout." };
        var conditional = new List<string>();
        var simulated = new List<string>();
        foreach (var cost in listings)
        {
            var item = cost.Item;
            var merchant = DealFinder.Merchant(item.Url);
            string detail = $"{merchant} · {item.Product}\nPrice ₹{item.Price:0.##} · Delivery {Charge(cost.Delivery, item.DeliveryTerms)} · Installation {Charge(cost.Installation, item.InstallationTerms)}";
            if (cost.Discount > 0)
            {
                detail += $"\n−₹{cost.Discount:0.##} · {item.Coupon}";
            }
            else if (item.Coupon != null)
            {
                conditional.Add($"{merchant} · Coupon · {item.Coupon}");
            }
            if (item.BankOffer != null)
            {
                conditional.Add($"{merchant} · Bank · {item.BankOffer}");
            }
            if (cost.Delivery == null && item.DeliveryTerms != null)
            {
                conditional.Add($"{merchant} · {item.DeliveryTerms}");
            }
            if (cost.Installation == null && item.InstallationTerms != null)
            {
                conditional.Add($"{merchant} · {item.InstallationTerms}");
            }
            detail += cost.Complete ? $"\nTotal ₹{cost.KnownCost:0.##}" : $"\nKnown costs ₹{cost.KnownCost:0.##} + unknown fees";
            lines.Add(LocalText(detail) + "\n" + item.Url);

            long subtotal = (long)(item.Price * 100);
            var coupon = cards.Where(c => c.Merchant == merchant && c.Saving(subtotal) > 0)
                .OrderByDescending(c => c.Saving(subtotal)).ThenBy(c => c.Expires).ThenBy(c => c.Code, StringComparer.Ordinal).FirstOrDefault();
            if (coupon != null)
            {
                simulated.Add($"{merchant} · {coupon.Code} would save ₹{coupon.Saving(subtotal) / 100m:0.##} on the listed price.");
            }
        }
        if (conditional.Count > 0)
        {
            lines.Add("Conditional offers and terms · excluded from totals\n" + string.Join("\n", conditional.Select(LocalText).Distinct()));
        }
        if (simulated.Count > 0)
        {
            lines.Add("Simulation only · excluded from totals\n" + string.Join("\n", simulated));
        }
        return string.Join("\n\n", lines);
    }

    // Keep eligibility restrictions visible without repeating the location or rewriting source URLs.
    private static string LocalText(string text) =>
        Regex.Replace(text, DealFinder.City, "this city", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Charge(decimal? amount, string? terms) => amount switch
    {
        null => "unknown",
        0 when terms?.Contains("not required", StringComparison.OrdinalIgnoreCase) == true ||
            terms?.Contains("no installation required", StringComparison.OrdinalIgnoreCase) == true => "not required",
        0 when terms?.Contains("waived", StringComparison.OrdinalIgnoreCase) == true => "waived",
        0 => "free",
        _ => $"₹{amount:0.##}"
    };
}
