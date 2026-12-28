using System.Globalization;
using System.Text.RegularExpressions;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

// Leave ambiguous or complex questions to the agent instead of guessing a total.
internal static class SpendingShortcuts
{
    private sealed record Query(string View, string Category = "", string Merchant = "", int Limit = 10, string Item = "");
    private static readonly Regex BudgetInput = new(@"^(?:my )?(groceries|grocery|dining|shopping|travel|bills|monthly) budget (?:is |of )?₹?([0-9,]+(?:\.[0-9]{1,2})?)$");
    private static readonly Regex ReductionInput = new(@"^(?:how (?:can|do) i )?(?:reduce|cut|save) (that|this|groceries|dining|shopping|bills|travel|spending) (?:by )?([0-9]{1,3}(?:\.[0-9]{1,2})?)\s*(?:%|percent)$");
    private static readonly Regex Period = SpendingPeriod.Suffix;

    private static readonly Regex PurchaseQuestion = new(
            @"^(?:(?:i am saying|i mean|i'm asking|please|tell me|can you tell me|okay|so)[, :]+)*" +
            @"(?:(?:what|which)(?: all)?(?: items| products| things| groceries)? " +
            @"(?:(?:did )?(?:i|we) (?:buy|purchase|order|bought|purchased|ordered)|(?:have )?(?:i|we) (?:have )?(?:bought|purchased|ordered)|(?:was|were) (?:bought|purchased|ordered))" +
            @"|(?:show|list)(?: me)?(?: all)?(?: my)? (?:purchases|items|orders|products)) (?:at|from|on|in) " +
            @"([\p{L}\p{M} 0-9&.'-]{1,60})$", RegexOptions.NonBacktracking);

    internal static bool IsCalculation(string question)
    {
        var text = Normalize(InboxText.NormalizeDigits(question));
        return BudgetInput.IsMatch(text) || ReductionInput.IsMatch(text);
    }

    // Only whole questions qualify. Never discard a merchant, date or second request.
    internal static string? TotalLanguage(string question) => Normalize(question) switch
    {
        "how much did i spend" or "how much did i spend this month" or "what is my total spending this month" => "en-IN",
        "ଏହି ମାସରେ ମୁଁ କେତେ ଖର୍ଚ୍ଚ କରିଛି" or "ଏ ମାସରେ ମୁଁ କେତେ ଖର୍ଚ୍ଚ କରିଛି" => "od-IN",
        "इस महीने मैंने कितना खर्च किया" or "इस महीने मैंने कुल कितना खर्च किया" or "maine iss month kitna kharcha kiya" => "hi-IN",
        _ => null
    };

    public static async Task<string?> Answer(ChatRequest request, SpendingTools tools, CancellationToken ct)
    {
        if (!tools.HasReceipt && SpendingContext.CalculatorGoal(request.Question.Trim()) is { } target)
        {
            return await tools.Plan(target.Product, target.Price, 0, 0, ct);
        }
        var text = Normalize(InboxText.NormalizeDigits(request.Question));
        if (!tools.HasReceipt && TotalLanguage(text) != null && text != "how much did i spend")
        {
            text = "how much did i spend this month";
        }
        // Recognize spoken Odia before translation can turn a breakdown into a total.
        if (tools.ReplyLanguage == "od-IN")
        {
            var odia = Regex.Match(text, @"^(?:(ଗତ|ଲାଷ୍ଟ|ଲାଷ୍ଟ୍|ଏହି|ଏ) ମାସରେ )?(?:ମୋର? )?(?:କେଉଁଠି କେତେ|କେଉଁଥିରେ କେତେ|କେଉଁଠି କେତେ କେତେ|(?:ବ୍ରେକ୍?\s*ଡାଉନ୍?|break\s*down)(?: ଦିଅନ୍ତୁ| ଦିଅ)?(?: କେତେ)?)(?: ଖର୍ଚ(?:୍ଚ)? (?:ହେଇଛି|ହୋଇଛି|ହେଲା|କରିଛି))?$");
            if (odia.Success)
            {
                text = "break it down" + (odia.Groups[1].Value switch
                {
                    "" => "",
                    "ଏ" or "ଏହି" => " this month",
                    _ => " last month"
                });
            }
        }
        // Hindi "kal" can also mean tomorrow. Match only completed spending questions.
        if (Regex.IsMatch(text, @"^(?:kal (?:maine|mene|humne)|(?:maine|mene|humne) kal) kitna kharch(?:a)? kiya(?: tha)?$|^(?:कल (?:मैंने|हमने)|(?:मैंने|हमने) कल) कितना खर्चा? किया(?: था)?$"))
        {
            text = "how much did i spend yesterday";
        }
        var leading = Regex.Match(text, @"^(?:in )?(this month|last month|last year|this year|yesterday|today)[, ]+(.+)$");
        if (leading.Success)
        {
            text = leading.Groups[2].Value + " " + leading.Groups[1].Value;
        }
        if (tools.HasReceipt && text is "show receipt" or "show this receipt" or "what is on this receipt")
        {
            return tools.ReceiptDetails();
        }

        var today = tools.Today;

        var memory = tools.Memory;
        if (text is "how does that compare to last month" or "compare with last month" or "compare this month to last month" or "compare the same period last month")
        {
            return await tools.Equivalent(ct);
        }
        if (text is "what purchases did i make in the last seven days" or "show purchases from the last 7 days")
        {
            return await tools.Report("recent", SpendingTools.Iso(today.AddDays(-6)), SpendingTools.Iso(today), "", "", 20, ct);
        }
        var budget = BudgetInput.Match(text);
        if (budget.Success && decimal.TryParse(budget.Groups[2].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var cap))
        {
            var category = budget.Groups[1].Value switch
            {
                "monthly" => "",
                "grocery" => "Groceries",
                var value => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value)
            };
            return await tools.Budget(cap, category, "", ct);
        }
        var cut = ReductionInput.Match(text);
        if (cut.Success)
        {
            var subject = cut.Groups[1].Value;
            return await tools.Savings(decimal.Parse(cut.Groups[2].Value, CultureInfo.InvariantCulture),
                subject == "spending" ? "" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(subject), "", subject is "that" or "this", ct);
        }
        var goal = Regex.Match(text, @"\b(?:save|saving|savings|plan)\b.*?\b(?:for|to buy|for buying) (?:a |an )?([a-z][a-z -]{0,45}?)(?: (?:worth|for|costing|in|within|by|priced at|that costs) | ₹|$)");
        if (goal.Success || memory.Goal != null && Regex.IsMatch(text, @"^(?:₹|rs\.?|in |within |it costs|price|i have saved|i already saved|what if i have |what about [0-9]|[0-9])"))
        {
            var price = Regex.Match(text, @"(?:₹|rs\.?|worth |costs? |costing |price is |^)\s*([0-9][0-9,]*(?:\.[0-9]{1,2})?)(?![0-9,]|\s*months?\b)");
            var duration = Regex.Match(text, @"\b([0-9]+)\s*months?\b");
            var saved = Regex.Match(text, @"(?:already )?saved\s*(?:₹|rs\.?)?\s*([0-9][0-9,]*(?:\.[0-9]{1,2})?)");
            if ((!text.Contains("saved") || saved.Success) && (!Regex.IsMatch(text, @"\d") || price.Success || duration.Success || saved.Success)
                && !Regex.IsMatch(text, @"\b(years?|weeks?|lakh|crore|deadline)\b|\d[kK]\b"))
            {
                decimal.TryParse(saved.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var balance);
                decimal.TryParse(price.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var cost);
                if (saved.Success && price.Success && saved.Groups[1].Index == price.Groups[1].Index)
                {
                    cost = 0;
                }
                int.TryParse(duration.Groups[1].Value, out var months);
                if (memory.Goal is { Price: > 0, Months: 0 } && !goal.Success && Regex.IsMatch(text, @"^[0-9]{1,3}$"))
                {
                    months = (int)cost;
                    cost = 0;
                }
                return await tools.Plan(goal.Groups[1].Value.Trim(), cost, months, balance, ct);
            }
        }
        var period = Period.Match(text);
        var range = SpendingPeriod.Resolve(period.Groups[1].Value, today, tools.OriginalText ?? text, memory.Filter);
        if (range is not { } dates)
        {
            return SpendingTools.Clarify;
        }
        if (period.Success)
        {
            text = text[..period.Index];
        }
        // Spoken follow-ups can end before the final auxiliary verb.
        if (Regex.IsMatch(text, @"^(?:where (?:did (?:i|we) spend (?:the )?most|was (?:the )?most (?:money )?spent|did most of my money go)|which category contributed the most|top category|sabse (?:zyada|jyada|zyaada|jada) kharch(?:a)? kaha[nm]?(?: hua(?: tha)?)?|सबसे ज़?्यादा खर्च कहाँ(?: हुआ(?: था)?)?)$"))
        {
            var prior = period.Success ? null : memory.Filter;
            return await tools.Report("categories", SpendingTools.Iso(prior?.From ?? dates.From),
                SpendingTools.Iso(prior?.Through ?? dates.Through), "", prior?.Merchant ?? "", 1, ct);
        }
        if (Regex.IsMatch(text, @"^(?:(?:and|okay|ok|so)[, ]+)?(?:on what (?:(?:did )?(?:i|we) (?:spend|spent)(?: it)?|exactly)|on what|what (?:did )?(?:i|we) (?:spend|spent)(?: it| that| my money)? on|what was (?:it|that) spent on|break (?:it|that) down|(?:(?:give|show)(?: me)? )?(?:the |a )?(?:category )?break ?down(?: please)?|where (?:and how much|did i spend how much)|how much did i spend (?:where|on each category|by category)|(?:give|show)(?: me)? (?:a |the )?breakdown of (?:how much i spent|my spending|expenses)|where did (?:it|that) go|where did my money go|show categories)$"))
        {
            var prior = period.Success ? null : memory.Filter;
            var view = prior?.Merchant.Length > 0 || prior?.Item.Length > 0 ? "items"
                : prior?.Category.Length > 0 ? "merchants" : "categories";
            return await tools.Report(view, SpendingTools.Iso(prior?.From ?? dates.From),
                SpendingTools.Iso(prior?.Through ?? dates.Through), prior?.Category ?? "", prior?.Merchant ?? "", 10, ct, prior?.Item ?? "");
        }
        var top = Regex.Match(text.Trim(), @"^(?:please )?(?:(?:give|show|tell|list)(?: me)? )?(?:only |just )?(?:the )?(?:top|first) ([0-9]{1,2}|one|two|three|four|five|ten)(?: only| please)?$");
        if (top.Success && memory.Filter != null)
        {
            var limit = top.Groups[1].Value switch
            {
                "one" => 1,
                "two" => 2,
                "three" => 3,
                "four" => 4,
                "five" => 5,
                "ten" => 10,
                var number => int.Parse(number, CultureInfo.InvariantCulture)
            };
            return await tools.TopResults(limit, period.Success ? dates : null, ct);
        }
        Query? query;
        if (period.Success && IsFollowUp(text))
        {
            if (memory.Filter is { } previous)
            {
                return await tools.Report(previous.View, dates.Start, dates.End,
                    previous.Category, previous.Merchant, previous.Limit, ct, previous.Item);
            }
            // Skip chained period-only follow-ups, but never replace an unknown
            // prior filter (e.g. an agent query for a merchant) with an overall total.
            query = new Query("total");
            foreach (var turn in request.History.Reverse())
            {
                var prior = Normalize(turn.Question);
                var suffix = Period.Match(prior);
                if (suffix.Success)
                {
                    prior = prior[..suffix.Index];
                }

                if (suffix.Success && IsFollowUp(prior))
                {
                    continue;
                }

                query = Parse(prior);
                break;
            }
        }
        else
        {
            query = Parse(text);
        }

        if (query is null)
        {
            return null;
        }

        if (!period.Success && query is { View: "total", Category.Length: > 0 } &&
            memory.Filter is { View: "categories" or "total" } previousReport)
        {
            dates = new(previousReport.From, previousReport.Through);
        }
        return await tools.Report(query.View, dates.Start, dates.End,
            query.Category, query.Merchant, query.Limit, ct, query.Item);
    }

    private static bool IsFollowUp(string text) => text is "" or "and" or "what about" or "how about";

    internal static bool IsPurchaseList(string question)
    {
        var text = Normalize(InboxText.NormalizeDigits(question));
        var period = Period.Match(text);
        return PurchaseQuestion.IsMatch(period.Success ? text[..period.Index] : text) &&
            !Regex.IsMatch(text, @"\b(and|also|since|between|before|after|during|last|coupon[s]?|offers?|wishlist|compare)\b");
    }

    internal static bool IsItemLookup(string question)
    {
        var text = Normalize(InboxText.NormalizeDigits(question));
        var period = Period.Match(text);
        var query = Parse(period.Success ? text[..period.Index] : text);
        return query is { View: "items", Item.Length: > 0 } &&
            !Regex.IsMatch(text, @"\b(and|also|coupon[s]?|offers?|wishlist|compare)\b");
    }

    private static Query? Parse(string text)
    {
        if (text is "what did i buy" or "what did we buy" or "what did i purchase" or "what did we purchase")
        {
            return new("items");
        }
        // Translations of spoken questions often include fillers and "what all".
        var purchase = PurchaseQuestion.Match(text);
        if (purchase.Success && !Regex.IsMatch(purchase.Groups[1].Value, @"\b(and|since|between|before|after|during|last|yesterday|today)\b"))
        {
            return new("items", Merchant: purchase.Groups[1].Value.Trim(), Limit: 20);
        }
        const string categoryPrefix = "how much did i spend on ";
        const string merchantPrefix = "how much did i spend at ";
        if (text.StartsWith(categoryPrefix, StringComparison.Ordinal) || text.StartsWith("how much did we spend on ", StringComparison.Ordinal))
        {
            var category = text[(text.IndexOf(" on ", StringComparison.Ordinal) + 4)..];
            if (category is "groceries" or "dining" or "bills" or "shopping" or "travel")
            {
                return new("total", CultureInfo.InvariantCulture.TextInfo.ToTitleCase(category));
            }
        }
        var product = Regex.Match(text, @"^(?:how much did (?:i|we) spend on|show (?:me )?purchases of|when did (?:i|we) buy) ([\p{L}\p{M} 0-9&.'-]{1,60}?)(?: (?:at|from) ([\p{L}\p{M} 0-9&.'-]{1,60}))?$");
        if (product.Success && !product.Groups[1].Value.Contains(" and "))
        {
            return new("items", Merchant: product.Groups[2].Value, Item: product.Groups[1].Value);
        }
        if (text.StartsWith(merchantPrefix, StringComparison.Ordinal)
            && Regex.IsMatch(text[merchantPrefix.Length..], @"^[\p{L}\p{M} 0-9&.'-]{1,60}$"))
        {
            return new("total", Merchant: text[merchantPrefix.Length..]);
        }

        return text switch
        {
            "how much did i spend" or "how much i spent" or "how much have i spent" or "how much did we spend" or "how much we spent" or "total spending" => new("total"),
            "show me my recent grocery purchases" => new("recent", "Groceries"),
            "show recent purchases" or "recent transactions" => new("recent"),
            "where did my money go" or "show categories" => new("categories"),
            "what was my most expensive purchase" or "biggest purchase" or "what was my biggest purchase" or "largest purchase" => new("largest", Limit: 1),
            _ => null
        };
    }

    private static string Normalize(string text) => text.Trim().ToLowerInvariant().TrimEnd('?', '.', '!', '।', '؟', ' ');
}
