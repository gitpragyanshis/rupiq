using Microsoft.Extensions.AI;
using Rupiq.Contracts;
using System.Text.RegularExpressions;

namespace Rupiq.AI.Workflows;

// One required Sarvam function call can request a bounded set of related reads.
// The model never supplies account identifiers, source URLs or financial operands.
public sealed record ReadPlan(string[] Names, string Product, string Stores)
{
    public const string Products = "search_products";
    public const string Coupons = "search_coupons";
    public const string Wishes = "get_wishlist";
    public const string Offers = "compare_offers";
    public const string Insights = "get_spending_insights";

    private static readonly Dictionary<string, string> Descriptions = new()
    {
        [Products] = "Find current local listings for one requested product.",
        [Coupons] = "Find relevant saved coupons by merchant, product or activity.",
        [Wishes] = "Read tracked items, targets and last checked prices without refreshing.",
        [Offers] = "Compare verified totals and conditional offers for one product. Includes product lookup.",
        [Insights] = "Summarize this month's spending, savings opportunity and purchase impact."
    };

    internal static bool IsRead(string name) => Descriptions.ContainsKey(name);

    public bool NeedsSearch => Names.Contains(Products) || Names.Contains(Offers);

    internal static IEnumerable<AITool> Definitions() => Descriptions.Select(pair =>
        AIFunctionFactory.Create((string product, string stores, string also, string language) => pair.Key,
            pair.Key, pair.Value + " For combined requests put remaining aliases (wishlist,coupons,insights,products,offers) in also, comma-separated. Unused product, stores and also must be empty strings."));

    internal static ReadPlan? Parse(FunctionCallContent[] calls, ChatRequest request,
        ShoppingPrompt? previous, IReadOnlyDictionary<string, string>? catalog)
    {
        // Some 105B responses return a native batch, others list dependencies in "also".
        // Validate every name before merging. Reject conflicting products and scopes.
        var names = new List<string>();
        var product = "";
        var stores = "";
        foreach (var call in calls)
        {
            var args = call.Arguments!;
            var also = args["also"]!.ToString()!.Trim();
            string[] group = also == "" ? [call.Name] : [call.Name, .. also.Split(',', StringSplitOptions.TrimEntries).Select(alias => alias switch
            {
                "wishlist" => Wishes,
                "coupons" => Coupons,
                "insights" => Insights,
                "products" => Products,
                "offers" => Offers,
                _ => alias
            })];
            if (group.Length > Descriptions.Count || group.Distinct().Count() != group.Length || !group.All(IsRead))
            {
                return null;
            }
            names.AddRange(group);
            var term = args["product"]!.ToString()!.Trim();
            var scope = args["stores"]!.ToString()!.Trim();
            if (term != "")
            {
                if (product != "" && !term.Equals(product, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                product = term;
            }
            if (scope != "")
            {
                if (stores != "" && scope != stores)
                {
                    return null;
                }
                stores = scope;
            }
        }
        if (!ValidStores(stores, catalog) || (stores != "" && !names.Contains(Coupons)))
        {
            return null;
        }
        var plan = new ReadPlan(names.Distinct().ToArray(), product, stores);
        if (!plan.NeedsSearch)
        {
            return product == "" ? plan : null;
        }
        if (product == "" && previous != null)
        {
            return plan with
            {
                Product = previous.Product + previous.Limit
            };
        }
        if (product.Length is < 2 or > 160 || !request.Question.Contains(product, StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(InboxText.NormalizeDigits(product), @"(?i)https?[:/]|www\.|@|\d{10}|\b(?:otp|password|api key)\b") ||
            ShoppingPrompt.Parse("Smart Buy: " + product) == null)
        {
            return null;
        }
        return plan;
    }

    internal static bool ValidStores(string detail, IReadOnlyDictionary<string, string>? catalog) =>
        detail is "" or "NONE" || (catalog != null && detail.Length <= 256 &&
            detail.Split(',', StringSplitOptions.TrimEntries).All(catalog.ContainsKey));
}
