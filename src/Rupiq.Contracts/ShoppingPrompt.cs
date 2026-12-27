using System.Text.RegularExpressions;

namespace Rupiq.Contracts;

public sealed record ShoppingPrompt(string Product, string Limit)
{
    public const string SearchCity = "Bengaluru";
    public const string Standard = "Apple AirPods 4";
    public const string Anc = "Apple AirPods 4 with Active Noise Cancellation";
    public bool AirPods => Product.Equals("AirPods 4", StringComparison.OrdinalIgnoreCase);
    public string[] Models { get; init; } = [];
    public DiscoveryPlan? Plan
    {
        get; init;
    }
    private const string Discovery = @"(?i)\b(?:(?:new|latest|newest|current|available)\s+models?|latest|newest)\b";
    public static string SearchTerms(string text) => Regex.Replace(Regex.Replace(text, Discovery, ""), @"\s+", " ").Trim();
    public bool Explore => Regex.IsMatch(Product, @"(?i)\b(?:new|available) models?\b");
    public const string Browse = "Show available models";
    public string[] Options => Models.Length > 0 ? Models : Plan == null ? [] : [.. Plan.Options, Browse];
    public string Question => Plan?.Question ?? (AirPods
        ? "Did you mean Apple AirPods 4 (2024)?"
        : $"Which {Product} do you mean? Reply with the model or year, or edit the search to add details.");

    public string BrowseQuery(string preference = "") =>
        $"{SearchTerms(Product)} {preference} available models{Limit}".Replace("  ", " ");

    public static string Normalize(string text) =>
        Regex.Replace(text, @"(?i)\b(airpods|iphone|ipad|pixel|macbook)(?=\d)", "$1 ");

    public static ShoppingPrompt? Parse(string text)
    {
        if (!text.StartsWith("Smart Buy:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var query = Normalize(text[10..].Trim().TrimEnd('?'));
        var limit = Regex.Match(query, @"(?i)\s+(?:under|up to|within)\s*(?:₹|INR|Rs\.?)?\s*[0-9,]+(?:\.\d{1,2})?$");
        var product = query[..(query.Length - limit.Length)].Trim();
        return product.Length is >= 2 and <= 120 ? new(product, limit.Value) : null;
    }

    public bool NeedsDetails => Plan != null || AirPods || (!Explore && !Product.Any(char.IsDigit));

    // Acknowledging the product doesn't identify the edition to price.
    public string? Clarify(string reply)
    {
        var value = Clean(reply);
        if (value is "yes" or "yes please" or "yes, please" or "yeah" or "yep" or "y" or "correct" or "ok" or "okay" or "sure" or "please do" or "go ahead")
        {
            if (Plan != null)
            {
                return Plan.Question;
            }
            return AirPods ? "Which Apple AirPods 4 should I check, standard or with active noise cancellation?" :
                $"What model or year should I check for {Product}?";
        }
        return null;
    }

    public static bool Cancels(string reply) => Clean(reply) is "no" or "no thanks" or "nope" or "cancel" or "never mind" or "nevermind";

    private static string Clean(string reply) => reply.Trim().TrimEnd('.', '!', '?').TrimEnd().ToLowerInvariant();

    public static bool WantsLatest(string product) => Regex.IsMatch(product, @"(?i)\b(?:latest|newest)\b");

    public string? Latest()
    {
        // Replace the generation, retaining the product line and selected features.
        var family = Regex.Match(Normalize(Product), @"(?i)^(?:latest |newest )?(?:(?:apple|google|samsung) )?(?:airpods(?: pro)?|iphone|ipad|pixel|galaxy s|macbook(?: air| pro)?)\b");
        if (!family.Success)
        {
            return null;
        }
        var suffix = Regex.Replace(Normalize(Product)[family.Length..], @"(?i)^\s*(?:latest|newest|\d{1,4})\b", "");
        return Regex.Replace(family.Value, @"(?i)^(latest|newest) ", "") + " latest" + suffix + Limit;
    }

    public string? Resolve(string reply)
    {
        if (Models.Length > 0 || Plan != null)
        {
            var choices = Models.Length > 0 ? Models : Plan!.Options;
            var chosen = choices.FirstOrDefault(c => c.Equals(reply.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen == null && int.TryParse(reply, out var index) && index >= 1 && index <= choices.Length)
            {
                chosen = choices[index - 1];
            }
            if (chosen != null)
            {
                return Models.Length > 0 ? chosen + Limit : BrowseQuery(chosen);
            }
            if (Clean(reply) is "show available models" or "either" or "any" or "not sure")
            {
                return BrowseQuery();
            }
        }
        if (Plan != null)
        {
            return null;
        }
        var latest = Regex.Match(Clean(reply), @"^(?:please )?(?:(?:check|show|find|try|search for)(?: me)? )?(?:the )?(?:latest|newest)(?: ([a-z]+))?(?: model)?(?: then)?$");
        if (latest.Success && (latest.Groups[1].Value is "" or "model" or "then" or "one" ||
            Product.Split(' ').Contains(latest.Groups[1].Value, StringComparer.OrdinalIgnoreCase)))
        {
            return Latest();
        }
        var model = Regex.Replace(reply.Trim().TrimEnd('.', '!', '?'), @"(?i)^(?:yes|yeah|yep)[, ]+", "");
        if (WantsLatest(Product) && Regex.IsMatch(model, @"^\d{1,4}$"))
        {
            return Regex.Replace(Product, @"(?i)\b(?:latest|newest)\b", model) + Limit;
        }
        // A reply may repeat the product family, with or without the brand.
        var full = Parse("Smart Buy: " + model);
        if (full != null)
        {
            var family = Regex.Replace(Product, @"(?i)^(?:apple|google|samsung) ", "");
            var prefix = Regex.Match(full.Product, @"^(?:(?:apple|google|samsung) )?" + Regex.Escape(family) + @"\s+",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (prefix.Success)
            {
                var suffix = full.Product[prefix.Length..];
                var limit = full.Limit.Length > 0 ? full.Limit : Limit;
                if (AirPods)
                {
                    return (this with
                    {
                        Limit = limit
                    }).ResolveEdition(suffix.ToLowerInvariant());
                }
                if (family.Equals("AirPods", StringComparison.OrdinalIgnoreCase) &&
                    Regex.IsMatch(suffix, @"(?i)^4\s+"))
                {
                    return new ShoppingPrompt("AirPods 4", limit).ResolveEdition(suffix[2..].Trim().ToLowerInvariant());
                }
                if (IsModel(suffix))
                {
                    var name = full.Product.StartsWith(family + " ", StringComparison.OrdinalIgnoreCase)
                        ? $"{Product} {suffix}" : full.Product;
                    return name + limit;
                }
                return null;
            }
        }
        return AirPods ? ResolveEdition(model.ToLowerInvariant()) : IsModel(model) ? $"{Product} {model}{Limit}" : null;
    }

    private static bool IsModel(string value) => Regex.IsMatch(value,
        @"^(?:[a-z]{0,3}\d{1,4}[a-z]?|pro|air|max|ultra|plus)(?: (?:pro|max|ultra|plus|air|\d{1,4}(?:gb|tb)?)){0,3}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private string? ResolveEdition(string value) => value switch
    {
        "standard" or "regular" or "without anc" or "base" or "1" => Standard + Limit,
        "anc" or "with anc" or "noise cancellation" or "with noise cancellation" or "active noise cancellation" or "with active noise cancellation" or "2" => Anc + Limit,
        _ => null
    };
}
