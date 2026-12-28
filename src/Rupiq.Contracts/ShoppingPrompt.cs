using System.Text.RegularExpressions;

namespace Rupiq.Contracts;

public sealed record ShoppingPrompt(string Product, string Limit)
{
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
    public string? Question => Plan?.Question;

    public string BrowseQuery(string preference = "") =>
        $"{SearchTerms(Product)} {preference} available models{Limit}".Replace("  ", " ");

    public static string Normalize(string text) => Regex.Replace(text.Trim(), @"\s+", " ");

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

    public bool NeedsDetails => Plan != null || (!Explore && !Product.Any(char.IsDigit));

    private static string Clean(string reply) => reply.Trim().TrimEnd('.', '!', '?').TrimEnd().ToLowerInvariant();

    public static bool WantsLatest(string product) => Regex.IsMatch(product, @"(?i)\b(?:latest|newest)\b");

    public string? Latest()
    {
        var generations = Regex.Matches(Product, @"\b\d{1,4}\b");
        if (generations.Count != 1)
        {
            return null;
        }
        var generation = generations[0];
        return Product[..generation.Index] + "latest" + Product[(generation.Index + generation.Length)..] + Limit;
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
        if (model.Length == 1 && char.IsAsciiDigit(model[0]))
        {
            return $"{Product} {model}{Limit}";
        }
        var full = Parse("Smart Buy: " + model);
        if (full == null)
        {
            return null;
        }
        var limit = full.Limit.Length > 0 ? full.Limit : Limit;
        var words = Product.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var family = string.Join(" ", words.Skip(i));
            if (full.Product.StartsWith(family, StringComparison.OrdinalIgnoreCase))
            {
                var suffix = full.Product[family.Length..].Trim();
                if (IsModel(suffix))
                {
                    return $"{Product} {suffix}{limit}";
                }
            }
        }
        return IsModel(full.Product) ? $"{Product} {full.Product}{limit}" : null;
    }

    private static bool IsModel(string value) => Regex.IsMatch(value,
        @"^[\p{L}]{0,8}\d[\p{L}\d-]{0,12}(?: [\p{L}\p{M}\d-]{1,16}){0,3}$") &&
        !Regex.IsMatch(value, @"(?i)\b(?:under|within|inr|rs|price|offer|www)\b");
}
