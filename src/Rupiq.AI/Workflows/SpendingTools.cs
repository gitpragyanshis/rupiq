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
        if (rows.Length == 0)
        {
            return $"No matching expenses for {label}.";
        }

        var total = Money(rows.Sum(x => x.AmountMinor));
        var count = rows.Length == 1 ? "purchase" : "purchases";
        if (view == "total")
        {
            return $"You spent {total} across {rows.Length} {count} ({label}).";
        }

        if (view == "largest")
        {
            var top = rows.OrderByDescending(x => x.AmountMinor).ThenByDescending(x => x.SpentOn).ThenBy(x => x.Id)
                .Take(limit).Select(x => $"{Money(x.AmountMinor)} at {x.Merchant} · {x.SpentOn:dd MMM yyyy}");
            return $"Largest purchases ({label})\n" + string.Join("\n", top);
        }
        if (view is not ("categories" or "merchants" or "frequent" or "recurring"))
        {
            return Clarify;
        }

        var groups = rows.GroupBy(x => view == "categories" ? x.Category : x.Merchant, StringComparer.OrdinalIgnoreCase)
            .Where(g => view != "recurring" || g.Select(x => (x.SpentOn.Year, x.SpentOn.Month)).Distinct().Count() >= 2)
            .Select(g => new { g.Key, Total = g.Sum(x => x.AmountMinor), Count = g.Count() })
            .OrderByDescending(g => view == "frequent" ? g.Count : g.Total).ThenBy(g => g.Key)
            .Take(limit).Select(g => $"{g.Key} · {Money(g.Total)} ({g.Count})");
        var heading = view == "recurring" ? "Merchants seen in multiple months" : view == "frequent" ? "Most visited merchants" : $"Spending by {view}";
        return $"{heading} ({label})\n" + string.Join("\n", groups.DefaultIfEmpty("No repeated merchants found."));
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
        var change = second == first ? "No change" : $"{Money(Math.Abs(second - first))} {(second > first ? "more" : "less")} in the second period";
        var label = string.Join(" · ", new[] { category, merchant }.Where(x => x.Length > 0));
        return $"{label}\n{Period(a, b)} · {Money(first)}\n{Period(c, d)} · {Money(second)}\n{change}.".Trim();
    }

    public async Task<string[]> TopCategories(CancellationToken ct) =>
        (await reader.ReadAsync(new DateOnly(today.Year, today.Month, 1), today, ct))
            .GroupBy(x => x.Category).OrderByDescending(g => g.Sum(x => x.AmountMinor)).Take(3).Select(g => g.Key).ToArray();
}
