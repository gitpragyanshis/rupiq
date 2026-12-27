using System.Globalization;
using Rupiq.Contracts;
using System.Text.RegularExpressions;

namespace Rupiq.AI.Workflows;

internal sealed record SpendingFilter(string View, DateOnly From, DateOnly Through, string Category, string Merchant, int Limit, string Item = "", string? LeadingCategory = null);
internal sealed record PurchaseGoal(string Name, long Price, int Months, long Saved);

public sealed class SpendingContext
{
    // A complete calculator handoff already has a user-entered item and exact price.
    internal static (string Product, decimal Price)? CalculatorGoal(string text)
    {
        var match = Regex.Match(text, @"^Help me save for ([^₹\r\n]{1,80}) costing ₹([0-9]{1,8}(?:\.[0-9]{1,2})?)$");
        if (match.Success && !string.IsNullOrWhiteSpace(match.Groups[1].Value) &&
            decimal.TryParse(match.Groups[2].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) &&
            Inr.TryToPaise(value, out _))
        {
            return (match.Groups[1].Value.Trim(), value);
        }
        return null;
    }

    public bool IsGoalRequest(string text) => CalculatorGoal(text) != null ||
        Goal is { Price: > 0, Months: 0 } && Regex.IsMatch(text, @"^[1-9][0-9]{0,2} months?$", RegexOptions.IgnoreCase);

    public ChatTurn? PendingQuestion
    {
        get; set;
    }
    public Guid? PendingReceipt
    {
        get; set;
    }
    public ShoppingPrompt? Shopping
    {
        get; set;
    }
    public ReadPlan? PendingReads
    {
        get; set;
    }
    public decimal? LastKnownCost
    {
        get; set;
    }
    public string? LastLanguage
    {
        get; set;
    }
    public bool HasItemLabels => ItemLabels.Length > 0;
    public void ClearItemLabels() => ItemLabels = [];
    [System.Text.Json.Serialization.JsonInclude]
    internal string[] ItemLabels { get; set; } = [];
    [System.Text.Json.Serialization.JsonInclude]
    internal SpendingFilter? Filter
    {
        get; set;
    }
    [System.Text.Json.Serialization.JsonInclude]
    internal PurchaseGoal? Goal
    {
        get; set;
    }
}

public sealed partial class SpendingTools
{
    public string? ContextLanguage => Memory.LastLanguage;
    internal SpendingContext Memory { get; } = context ?? new();

    private static string MerchantKey(string text)
    {
        var key = Regex.Replace(text.Normalize().ToLowerInvariant(), @"[^\p{L}\p{M}\p{Nd}]", "");
        return key switch
        {
            "ସାହୁଷ୍ଟୋର" or "sahoostore" => "sahustore",
            "ಶ್ರೀಅಂಗಡಿ" or "shreeangadi" => "sriangadi",
            "शर्माकिराना" => "sharmakirana",
            "లక్ష్మిస్టోర్స్" or "laxmistores" => "lakshmistores",
            "அமுதம்" => "amudham",
            _ => key
        };
    }

    private static bool Matches(string value, string query)
    {
        var key = MerchantKey(query);
        return key.Length > 0 && MerchantKey(value).Contains(key, StringComparison.Ordinal);
    }

    internal string Render(string title, string details) =>
        SeparateFacts ? Heading(title, details) : title + "\n" + details;

    internal Task<string> Equivalent(CancellationToken ct)
    {
        var current = new DateOnly(today.Year, today.Month, 1);
        var previous = current.AddMonths(-1);
        var days = Math.Min(today.Day, current.DayNumber - previous.DayNumber);
        var filter = Memory.Filter;
        return Compare(Iso(previous), Iso(previous.AddDays(days - 1)), Iso(current), Iso(current.AddDays(days - 1)),
            filter?.Category ?? "", filter?.Merchant ?? "", ct, filter?.Item ?? "");
    }

    internal static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal async Task<string> Budget(decimal cap, string category, string merchant, CancellationToken ct)
    {
        if (!Inr.TryToPaise(cap, out var budget) || category.Length > 60 || merchant.Length > 60)
        {
            return Clarify;
        }
        var first = new DateOnly(today.Year, today.Month, 1);
        var spent = (await Items(first, today, category, merchant, ct)).Sum(x => x.AmountMinor);
        Memory.Filter = new("total", first, today, category, merchant, 10);
        return Breakdown([
            ("Monthly budget", Filter(category,merchant) + Money(budget)),
            ("Spent so far",Money(spent)),
            (spent > budget ? "Over budget" : "Remaining budget",Money(Math.Abs(budget-spent)))
        ]);
    }

    internal async Task<string> Savings(decimal percent, string category, string merchant, bool reuse, CancellationToken ct)
    {
        if (percent is <= 0 or > 100 || category.Length > 60 || merchant.Length > 60)
        {
            return Clarify;
        }
        var filter = reuse ? Memory.Filter : null;
        if (reuse && filter == null)
        {
            return "Which spending category or merchant should I use?";
        }
        var from = filter?.From ?? new DateOnly(today.Year, today.Month, 1);
        var through = filter?.Through ?? today;
        category = filter?.LeadingCategory ?? filter?.Category ?? category;
        merchant = filter?.Merchant ?? merchant;
        var rows = await Items(from, through, category, merchant, ct, filter?.View == "items");
        if (rows.Length == 0)
        {
            return "No matching expenses.";
        }
        var item = filter?.Item ?? "";
        Memory.Filter = new(item == "" ? "total" : "items", from, through, category, merchant, 10, item);
        var total = RecordedTotal(rows, item);
        if (total == 0)
        {
            return "No matching recorded items.";
        }
        var cut = checked((long)decimal.Round(total * percent / 100m, 0, MidpointRounding.AwayFromZero));
        var annual = from.Day == 1 && from.Month == through.Month && from.Year == through.Year
            && (through == today || through == from.AddMonths(1).AddDays(-1));
        var lines = new List<(string, string)>
        {
            ("Spending", $"{Filter(category, merchant)}{item} {Money(total)} · {Period(from, through)}"),
            ("Potential savings", $"{percent}% · {Money(cut)}"),
            ("Remaining budget", Money(total - cut))
        };
        if (annual)
        {
            lines.Add(("If repeated for twelve months", Money(checked(cut * 12))));
        }
        return Breakdown(lines);
    }

    private string[]? values;
    private string Breakdown(List<(string Label, string Value)> lines)
    {
        values = lines.Select(x => x.Value).ToArray();
        var headings = string.Join("\n", lines.Select(x => x.Label));
        return SeparateFacts ? headings : Assemble(headings);
    }

    internal string Assemble(string headings)
    {
        if (values == null)
        {
            return headings + Facts;
        }
        var labels = headings.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length != values.Length || labels.Any(label => label.Any(char.IsDigit)))
        {
            throw new InvalidDataException();
        }
        return string.Join("\n", labels.Zip(values, (label, value) => $"{label} — {value}"));
    }

    internal async Task<string> Plan(string goal, decimal price, int months, decimal saved, CancellationToken ct)
    {
        long priceMinor = 0, savedMinor = 0;
        if (goal.Length > 80 || months is < 0 or > 600 ||
            (price != 0 && !Inr.TryToPaise(price, out priceMinor)) ||
            (saved != 0 && !Inr.TryToPaise(saved, out savedMinor)))
        {
            return Clarify;
        }
        var prior = Memory.Goal;
        if (goal.Length > 0 && !goal.Equals(prior?.Name, StringComparison.OrdinalIgnoreCase))
        {
            prior = null;
        }
        var target = new PurchaseGoal(goal.Length == 0 ? prior?.Name ?? "" : goal,
            price == 0 ? prior?.Price ?? 0 : priceMinor,
            months == 0 ? prior?.Months ?? 0 : months,
            saved == 0 ? prior?.Saved ?? 0 : savedMinor);
        Memory.Goal = target;
        if (target.Price == 0)
        {
            return Render(target.Months == 0 ? "What is the price and how many months do you have to save?" : "What is the price?", target.Name);
        }
        if (target.Price <= target.Saved)
        {
            return Render("Your savings already cover this goal.", target.Name);
        }
        if (target.Months == 0)
        {
            return Render("How many months do you have to save? Include any amount already saved.", $"{target.Name} · {Money(target.Price)}");
        }
        var remaining = target.Price - target.Saved;
        var monthly = (remaining + target.Months - 1) / target.Months;
        var lastDay = new DateOnly(today.Year, today.Month, 1).AddDays(-1);
        var groups = (await reader.ReadAsync(lastDay.AddDays(1 - lastDay.Day), lastDay, ct))
            .Where(x => x.Category is "Dining" or "Shopping")
            .GroupBy(x => x.Category).Select(g => (Name: g.Key, Total: g.Sum(x => x.AmountMinor)))
            .OrderByDescending(g => g.Total).ToArray();
        var lines = new List<(string, string)>
        {
            ("Goal", $"{target.Name} · {Money(target.Price)}"),
            ("Already saved", Money(target.Saved)),
            ("Set aside each month", Money(monthly)),
            ("Months", target.Months.ToString(CultureInfo.InvariantCulture))
        };
        var gap = monthly;
        foreach (var group in groups)
        {
            var reduce = Math.Min(gap, group.Total / 5);
            if (reduce == 0)
            {
                continue;
            }
            lines.Add(($"Cut {group.Name} by", Money(reduce)));
            lines.Add(($"New {group.Name} budget", Money(group.Total - reduce)));
            gap -= reduce;
            if (gap == 0)
            {
                break;
            }
        }
        if (gap > 0)
        {
            lines.Add(("Still needed per month", Money(gap)));
            if (gap < monthly)
            {
                lines.Add(("Months needed with just these cuts", ((remaining + monthly - gap - 1) / (monthly - gap)).ToString(CultureInfo.InvariantCulture)));
            }
        }
        return Breakdown(lines);
    }
}
