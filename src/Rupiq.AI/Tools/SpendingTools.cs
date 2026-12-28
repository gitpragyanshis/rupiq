using System.Globalization;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

// Implementations are bound to one server-selected user before any model invocation.
public interface ISpendingReader
{
    Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct);
}

public sealed record ReceiptFacts(string? Merchant, DateOnly? Date, long? AmountMinor, string? Category, bool Saved, ReceiptLine[]? Items = null);

public sealed partial class SpendingTools(ISpendingReader reader, DateOnly today, ReceiptFacts? receipt, SpendingContext? context = null)
{
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    public const string Clarify = "Unable to verify the requested calculation. Check the details and try again.";
    internal string ReplyLanguage { get; set; } = "";
    internal Func<string, CancellationToken, Task<string?>>? AskFor
    {
        get; set;
    }

    private async Task<string> MissingInput(string fields, string details, CancellationToken ct)
    {
        var question = AskFor == null ? null : await AskFor(fields, ct);
        return Render(question ?? $"Required input · {fields}", details).TrimEnd();
    }

    internal bool Spoken => ChatLanguages.CanSpeak(ReplyLanguage);
    internal string? Caption
    {
        get; private set;
    }

    // Only the caption goes to translation. All names, dates, amounts and signs stay local.
    private string SpokenReport(string caption, string facts, string? details = null)
    {
        Caption = caption;
        return Say(caption + (facts.Length == 0 ? "" : " — " + facts), details);
    }

    private string CaptionFor(string measure, DateOnly from, DateOnly through)
    {
        var current = new DateOnly(today.Year, today.Month, 1);
        if (from == current && through == today)
        {
            return measure + " so far this month";
        }
        return from == current.AddMonths(-1) && through == current.AddDays(-1) ? measure + " last month" : measure;
    }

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
        var lines = string.Concat((receipt.Items ?? []).Select(x => $"\n{x.Name} · {Money(x.AmountMinor)}"));
        if (SeparateFacts)
        {
            return Heading(receipt.Saved ? "Saved receipt" : "Unverified draft",
                $"{receipt.Merchant ?? "—"} · {amount} · {receipt.Date?.ToString("dd MMM yyyy", India) ?? "—"} · {receipt.Category ?? "—"}" + lines);
        }
        return $"{(receipt.Saved ? "Saved" : "Unverified draft")} · {receipt.Merchant ?? "merchant unclear"} · {amount} · " +
            $"{receipt.Date?.ToString("dd MMM yyyy", India) ?? "date unclear"} · {receipt.Category ?? "uncategorized"}" + lines;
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

    internal Func<string, CancellationToken, Task<string[]>>? Spellings
    {
        get; set;
    }
    private readonly Dictionary<string, string[]> alternatives = new();

    private async Task<ExpenseItem[]> Items(DateOnly from, DateOnly through, string category, string merchant, CancellationToken ct, bool itemLookup = false)
    {
        var rows = await reader.ReadAsync(from, through, ct);
        var candidates = rows.Where(x => string.IsNullOrWhiteSpace(category) || x.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (string.IsNullOrWhiteSpace(merchant) || candidates.Length == 0)
        {
            return candidates;
        }
        var matches = candidates.Where(x => Matches(x.Merchant, merchant)).ToArray();
        if (itemLookup && matches.Length == 0)
        {
            // Accept a shortened merchant name only when it resolves to a single store.
            var words = Words(merchant).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2)
            {
                var stores = candidates.Where(row =>
                {
                    var tokens = Words(row.Merchant).Split(' ');
                    int index = 0;
                    foreach (var token in tokens)
                    {
                        if (token == words[index] && ++index == words.Length)
                        {
                            return true;
                        }
                    }
                    return false;
                }).GroupBy(row => MerchantKey(row.Merchant)).Take(2).ToArray();
                if (stores.Length == 1)
                {
                    return stores[0].ToArray();
                }
            }
        }
        if (matches.Length > 0 || Spellings == null || merchant.Length < 2)
        {
            return matches;
        }
        if (!alternatives.TryGetValue(merchant, out var aliases))
        {
            aliases = await Spellings(merchant, ct);
            alternatives[merchant] = aliases;
        }
        var keys = aliases.Select(MerchantKey).Where(k => k.Length > 1).ToHashSet();
        var resolved = candidates.Where(x => keys.Contains(MerchantKey(x.Merchant))).GroupBy(x => MerchantKey(x.Merchant)).Take(2).ToArray();
        return resolved.Length == 1 ? resolved[0].ToArray() : [];
    }

    internal Task<string> TopResults(int limit, SpendingPeriod? period, CancellationToken ct)
    {
        if (Memory.Filter is not { } prior || prior.View is not ("frequent" or "merchants" or "categories" or "recurring" or "largest" or "items"))
        {
            return Task.FromResult(Clarify);
        }
        return Report(prior.View, period?.Start ?? Iso(prior.From), period?.End ?? Iso(prior.Through),
            prior.Category, prior.Merchant, limit, ct, prior.Item);
    }

    public async Task<string> Report(string view, string start, string end, string category, string merchant, int limit, CancellationToken ct, string item = "")
    {
        if (!Range(start, end, out var from, out var through) || limit is < 1 or > 20 ||
            item is not { Length: <= 100 } || category is not { Length: <= 60 } || merchant is not { Length: <= 60 })
        {
            return Clarify;
        }

        var selection = new SpendingFilter(view, from, through, category, merchant, limit, item);
        Memory.Filter = selection;
        var rows = await Items(from, through, category, merchant, ct, view == "items");
        if (view == "items")
        {
            return await Purchases(rows, selection, ct);
        }
        if (rows.Length == 0 && (merchant.Length > 0 || category.Length > 0))
        {
            return await Missing(selection, ct);
        }
        var label = string.Join(" · ", new[] { Period(from, through), category, merchant }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var spending = CaptionFor("Total spending", from, through);
        var filter = Filter(category, merchant);
        if (Spoken && rows.Length == 0)
        {
            return SpokenReport(CaptionFor("No matching expenses", from, through), filter.TrimEnd(' ', '—'), Period(from, through));
        }
        if (rows.Length == 0)
        {
            return SeparateFacts ? Heading("No matching expenses", label) : $"No matching expenses for {label}.";
        }

        if (view == "recent")
        {
            var recent = rows.OrderByDescending(x => x.SpentOn).ThenBy(x => x.Id).Take(limit);
            var list = string.Join("\n", recent.Select(x => $"{x.SpentOn:dd MMM yyyy} · {x.Merchant} · {Money(x.AmountMinor)}"));
            return Render("Recent purchases", list);
        }
        var sum = rows.Sum(x => x.AmountMinor);
        var total = Money(sum);
        var count = rows.Length == 1 ? "purchase" : "purchases";
        if (view == "total")
        {
            if (Spoken)
            {
                return SpokenReport(spending, filter + total,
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
            if (Spoken)
            {
                var first = top[0];
                var intro = $"{first.Merchant}, {Money(first.AmountMinor)}.";
                var rest = top.Skip(1).Select(x => $"{x.Merchant}, {Money(x.AmountMinor)}.");
                var dates = top.Length == 1 ? first.SpentOn.ToString("dd MMM yyyy", India)
                    : string.Join("\n", top.Select(x => $"{x.SpentOn:dd MMM yyyy} · {x.Merchant} · {Money(x.AmountMinor)}"));
                return SpokenReport(CaptionFor("Largest purchases", from, through), filter + string.Join("\n", rest.Prepend(intro)), dates);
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
        if (view == "categories" && groups.Length > 0)
        {
            Memory.Filter = selection with
            {
                LeadingCategory = groups[0].Key
            };
        }
        if (view is "categories" or "merchants" && sum > 0 && groups.Length > 0)
        {
            string Share(long value) => (100m * value / sum).ToString("0.#", India) + "%";
            var lead = groups[0];
            var rowsByGroup = groups.Select(g => $"{g.Key} · {Money(g.Total)} · {Share(g.Total)} · 🧾 {g.Count}");
            var table = string.Join("\n", rowsByGroup);
            if (!Spoken && SeparateFacts)
            {
                return Breakdown([
                    ("Total spending", $"{total} · {label} · 🧾 {rows.Length}"),
                    ("Largest share", $"{lead.Key} · {Money(lead.Total)} · {Share(lead.Total)}"),
                    (view == "categories" ? "By category" : "By merchant", table)
                ]);
            }
            if (Spoken)
            {
                var highlights = groups.Take(2).Select(g => $"{g.Key}, {Money(g.Total)} ({Share(g.Total)})");
                return SpokenReport(spending, $"{filter}{total}. {string.Join(". ", highlights)}",
                    $"{Period(from, through)} · 🧾 {rows.Length}\n{table}");
            }
            return $"You spent {total} across {rows.Length} {count} ({label}). {lead.Key} accounted for {Share(lead.Total)}.\n{table}";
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
        string category, string merchant, CancellationToken ct, string item = "")
    {
        if (!Range(start, end, out var a, out var b) || !Range(otherStart, otherEnd, out var c, out var d)
            || category is not { Length: <= 60 } || merchant is not { Length: <= 60 })
        {
            return Clarify;
        }

        Memory.Filter = new(item == "" ? "total" : "items", c, d, category, merchant, 10, item);
        var first = RecordedTotal(await Items(a, b, category, merchant, ct, item.Length > 0), item);
        var second = RecordedTotal(await Items(c, d, category, merchant, ct, item.Length > 0), item);
        if (item.Length > 0)
        {
            return Render("Recorded item spending by period", $"{item} · {merchant}\n{Period(a, b)} · {Money(first)}\n{Period(c, d)} · {Money(second)}\nΔ {Money(second - first)}");
        }
        if (Spoken)
        {
            var sign = second > first ? "+" : second < first ? "−" : "";
            return SpokenReport("Spending comparison", Filter(category, merchant) +
                $"{Period(a, b)} — {Money(first)}. {Period(c, d)} — {Money(second)}. Δ {sign}{Money(Math.Abs(second - first))}");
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
