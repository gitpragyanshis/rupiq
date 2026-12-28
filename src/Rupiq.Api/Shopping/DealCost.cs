using System.Globalization;
using System.Text.RegularExpressions;

internal sealed record DealCost(DealFinder.Listing Item, decimal? Delivery, decimal? Installation, decimal Discount)
{
    public decimal KnownCost => Item.Price + Delivery.GetValueOrDefault() + Installation.GetValueOrDefault() - Discount;
    public bool Complete => Delivery.HasValue && Installation.HasValue;

    private const string Amount = @"(?:₹|INR|Rs\.?)\s*(?:[0-9]{1,8}|[0-9]{1,3}(?:,[0-9]{2}){0,2},[0-9]{3})(?:\.[0-9]{1,2})?";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static decimal Rupees(string text) =>
        decimal.Parse(Regex.Replace(text, @"[^0-9.]", "").TrimStart('.'), CultureInfo.InvariantCulture);

    private static string Normalize(string text) =>
        Regex.Replace(Regex.Replace(text.Trim().TrimEnd('.'), $@"\b(?:(?:to|in|across|for)\s+)?{ShoppingLocation.Current.Destination}", "", Options),
            @"\s+", " ").Trim(' ', ':', '-', '·');

    // Match the full clause. Extra conditions like "with membership" must never turn into zero fees.
    private static decimal? Fee(string? terms, bool installation)
    {
        if (terms == null)
        {
            return null;
        }
        string clause = Normalize(terms);
        string service = installation ? @"(?:standard |basic )?(?:installation|assembly)" : @"(?:standard )?(?:delivery|shipping)";
        string label = service + @"(?: (?:charges?|fees?|cost))?";
        string separator = @"(?: is | are |\s*[:–-]?\s*)";
        if (Regex.IsMatch(clause, $@"^(?:free {service}|{label}{separator}(?:free|included|waived(?: off)?|at no extra cost))$", Options) ||
            (installation && Regex.IsMatch(clause, @"^(?:no installation required|installation (?:is )?not required)$", Options)))
        {
            return 0;
        }
        var match = Regex.Match(clause, $@"^(?:{label}{separator}(?<fee>{Amount})|(?<fee>{Amount}) {label})$", Options);
        return match.Success ? Rupees(match.Groups["fee"].Value) : null;
    }

    private static decimal PublicCoupon(string? terms, decimal price)
    {
        if (terms == null)
        {
            return 0;
        }
        // Only explicit additional, universal discounts on the listed item. No stacking.
        var match = Regex.Match(Normalize(terms),
            $@"^(?:use )?(?:coupon|code|coupon code) [a-z0-9_-]{{3,24}}(?: for|:)? (?:an )?(?:extra|additional) (?<value>{Amount}|[0-9]{{1,2}}%) off(?: up to (?<cap>{Amount}))?(?: on orders (?:of |above |over )(?<min>{Amount})(?<plus>\+)?)? for (?:everyone|all (?:users|customers))$", Options);
        if (!match.Success)
        {
            return 0;
        }
        if (match.Groups["min"].Success)
        {
            var minimum = Rupees(match.Groups["min"].Value);
            if (price < minimum || (price == minimum && !match.Groups["plus"].Success))
            {
                return 0;
            }
        }
        var value = match.Groups["value"].Value;
        var discount = value.EndsWith('%') ? decimal.Floor(price * Rupees(value)) / 100 : Rupees(value);
        if (match.Groups["cap"].Success)
        {
            discount = Math.Min(discount, Rupees(match.Groups["cap"].Value));
        }
        return discount < price ? discount : 0;
    }

    public static DealCost Calculate(DealFinder.Listing item) =>
        new(item, Fee(item.DeliveryTerms, false), Fee(item.InstallationTerms, true), PublicCoupon(item.Coupon, item.Price));

    public static DealCost[] Rank(IEnumerable<DealFinder.Listing> listings, decimal? budget = null) =>
        listings.Select(Calculate).Where(c => budget == null || c.KnownCost <= budget)
            .OrderByDescending(c => c.Complete).ThenBy(c => c.KnownCost)
            .ThenBy(c => c.Item.Url, StringComparer.Ordinal).ToArray();
}
