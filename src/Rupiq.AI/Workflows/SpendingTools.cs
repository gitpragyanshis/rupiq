using System.Globalization;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

// Implementations are bound to one server-selected user before any model invocation.
public interface ISpendingReader
{
    Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct);
}

public sealed record ReceiptFacts(string? Merchant, DateOnly? Date, long? AmountMinor, string? Category, bool Saved);

public sealed class SpendingTools(ISpendingReader reader, DateOnly today, ReceiptFacts? receipt)
{
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    public const string Clarify = "Please specify a date range and a total, category breakdown, merchant or largest purchase.";
    internal string ReplyLanguage { get; set; } = "";
    internal ConversationStyle? Style => ConversationStyle.For(ReplyLanguage);
    internal bool LocalizedReply
    {
        get; private set;
    }

    internal string Say(string text, string? details = null)
    {
        LocalizedReply = true;
        return details == null ? text : SpeechRequest.WithDetails(text, details);
    }

    private static string Filter(string category, string merchant)
    {
        var filter = string.Join(", ", new[] { category, merchant }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return filter.Length == 0 ? "" : filter + " — ";
    }

    // Only the heading goes to translation. Keep financial data byte-for-byte intact.
    internal bool SeparateFacts
    {
        get; set;
    }
    internal string Facts { get; private set; } = "";

    private string Heading(string title, string facts)
    {
        Facts = "\n" + facts;
        return title;
    }

    public DateOnly Today => today;
    public bool HasReceipt => receipt is not null;
    public static string Money(long minor) => "₹" + Inr.ToRupees(minor).ToString("N2", India);

    public string ReceiptDetails()
    {
        if (receipt is null)
        {
            return "Select a receipt first.";
        }

        var amount = receipt.AmountMinor is long value ? Money(value) : "amount unclear";
        if (SeparateFacts)
        {
            return Heading(receipt.Saved ? "Saved receipt" : "Unverified draft",
                $"{receipt.Merchant ?? "—"} · {amount} · {receipt.Date?.ToString("dd MMM yyyy", India) ?? "—"} · {receipt.Category ?? "—"}");
        }
        return $"{(receipt.Saved ? "Saved" : "Unverified draft")} · {receipt.Merchant ?? "merchant unclear"} · {amount} · " +
            $"{receipt.Date?.ToString("dd MMM yyyy", India) ?? "date unclear"} · {receipt.Category ?? "uncategorized"}";
    }

    private static bool Date(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private bool Range(string start, string end, out DateOnly from, out DateOnly through)
    {
        through = default;
        if (!Date(start, out from) || !Date(end, out through) || from > through || from > today)
        {
            return false;
        }

        if (through > today)
        {
            through = today;
        }

        return true;
    }

    private static string Period(DateOnly from, DateOnly through) =>
        $"{from.ToString("dd MMM yyyy", India)} – {through.ToString("dd MMM yyyy", India)}";

    private async Task<ExpenseItem[]> Items(DateOnly from, DateOnly through, string category, string merchant, CancellationToken ct)
    {
        var rows = await reader.ReadAsync(from, through, ct);
        return rows.Where(x => (string.IsNullOrWhiteSpace(category) || x.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(merchant) || x.Merchant.Contains(merchant.Trim(), StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    public async Task<string> Report(string view, string start, string end, string category, string merchant, int limit, CancellationToken ct)
    {
        if (!Range(start, end, out var from, out var through) || limit is < 1 or > 20 ||
            category is not { Length: <= 60 } || merchant is not { Length: <= 60 })
        {
            return Clarify;
        }

        var rows = await Items(from, through, category, merchant, ct);
        var label = string.Join(" · ", new[] { Period(from, through), category, merchant }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var style = Style;
        var when = style?.Period(from, through, today, ReplyLanguage);
        var filter = Filter(category, merchant);
        if (style != null && rows.Length == 0)
        {
            return Say(filter + string.Format(style.Empty, when));
        }
        if (rows.Length == 0)
        {
            return SeparateFacts ? Heading("No matching expenses", label) : $"No matching expenses for {label}.";
        }

        var sum = rows.Sum(x => x.AmountMinor);
        var total = Money(sum);
        var count = rows.Length == 1 ? "purchase" : "purchases";
        if (view == "total")
        {
            if (style != null)
            {
                return Say(filter + string.Format(style.Spent, when, ConversationStyle.Amount(sum)),
                    $"{Period(from, through)} · 🧾 {rows.Length}");
            }
            if (SeparateFacts)
            {
                return Heading("Total spending and number of purchases", $"{total} · {rows.Length}\n{label}");
            }
            return $"You spent {total} across {rows.Length} {count} ({label}).";
        }

        if (view == "largest")
        {
            var top = rows.OrderByDescending(x => x.AmountMinor).ThenByDescending(x => x.SpentOn).ThenBy(x => x.Id)
                .Take(limit).ToArray();
            if (style != null)
            {
                var first = top[0];
                var intro = string.Format(style.Biggest, when, first.Merchant, ConversationStyle.Amount(first.AmountMinor));
                var rest = top.Skip(1).Select(x => $"{x.Merchant}, {ConversationStyle.Amount(x.AmountMinor)}.");
                var dates = top.Length == 1 ? first.SpentOn.ToString("dd MMM yyyy", India)
                    : string.Join("\n", top.Select(x => $"{x.SpentOn:dd MMM yyyy} · {x.Merchant} · {Money(x.AmountMinor)}"));
                return Say(filter + string.Join("\n", rest.Prepend(intro)), dates);
            }
            var separator = SeparateFacts ? " · " : " at ";
            var list = string.Join("\n", top.Select(x => $"{Money(x.AmountMinor)}{separator}{x.Merchant} · {x.SpentOn:dd MMM yyyy}"));
            return SeparateFacts ? Heading("Largest purchases", $"{label}\n{list}") : $"Largest purchases ({label})\n{list}";
        }
        if (view is not ("categories" or "merchants" or "frequent" or "recurring"))
        {
            return Clarify;
        }

        var groups = rows.GroupBy(x => view == "categories" ? x.Category : x.Merchant, StringComparer.OrdinalIgnoreCase)
            .Where(g => view != "recurring" || g.Select(x => (x.SpentOn.Year, x.SpentOn.Month)).Distinct().Count() >= 2)
            .Select(g => new { g.Key, Total = g.Sum(x => x.AmountMinor), Count = g.Count() })
            .OrderByDescending(g => view == "frequent" ? g.Count : g.Total).ThenBy(g => g.Key)
            .Take(limit).ToArray();
        if (style != null && view is "categories" or "merchants")
        {
            var lines = groups.Select(g => $"{g.Key}, {ConversationStyle.Amount(g.Total)}.");
            var counts = string.Join(", ", groups.Select(g => $"{g.Key} ({g.Count})"));
            return Say(filter + string.Format(style.Breakdown, when) + " " + string.Join(" ", lines),
                $"{Period(from, through)} · 🧾 {counts}");
        }
        var details = groups.Select(g => $"{g.Key} · {Money(g.Total)} ({g.Count})");
        var heading = view == "recurring" ? "Merchants seen in multiple months" : view == "frequent" ? "Most visited merchants" : $"Spending by {view}";
        if (SeparateFacts)
        {
            return Heading(heading, $"{label}\n" + string.Join("\n", details.DefaultIfEmpty("—")));
        }
        return $"{heading} ({label})\n" + string.Join("\n", details.DefaultIfEmpty("No repeated merchants found."));
    }

    public async Task<string> Compare(string start, string end, string otherStart, string otherEnd,
        string category, string merchant, CancellationToken ct)
    {
        if (!Range(start, end, out var a, out var b) || !Range(otherStart, otherEnd, out var c, out var d)
            || category is not { Length: <= 60 } || merchant is not { Length: <= 60 })
        {
            return Clarify;
        }

        var first = (await Items(a, b, category, merchant, ct)).Sum(x => x.AmountMinor);
        var second = (await Items(c, d, category, merchant, ct)).Sum(x => x.AmountMinor);
        if (Style is { } style)
        {
            var earlier = style.Period(a, b, today, ReplyLanguage);
            var later = style.Period(c, d, today, ReplyLanguage);
            var difference = second == first ? style.Same :
                string.Format(second > first ? style.More : style.Less, ConversationStyle.Amount(Math.Abs(second - first)));
            return Say(Filter(category, merchant) + string.Format(style.Spent, earlier, ConversationStyle.Amount(first))
                + " " + string.Format(style.Spent, later, ConversationStyle.Amount(second)) + " " + difference);
        }
        var change = second == first ? "No change" : $"{Money(Math.Abs(second - first))} {(second > first ? "more" : "less")} in the second period";
        var label = string.Join(" · ", new[] { category, merchant }.Where(x => x.Length > 0));
        if (SeparateFacts)
        {
            var heading = second == first ? "Spending stayed the same" :
                second > first ? "Spending increased by" : "Spending decreased by";
            return Heading(heading, $"{Money(Math.Abs(second - first))}\n{label}\n{Period(a, b)} · {Money(first)}\n{Period(c, d)} · {Money(second)}");
        }
        return $"{label}\n{Period(a, b)} · {Money(first)}\n{Period(c, d)} · {Money(second)}\n{change}.".Trim();
    }

    public async Task<string[]> TopCategories(CancellationToken ct) =>
        (await reader.ReadAsync(new DateOnly(today.Year, today.Month, 1), today, ct))
            .GroupBy(x => x.Category).OrderByDescending(g => g.Sum(x => x.AmountMinor)).Take(3).Select(g => g.Key).ToArray();
}
