using Rupiq.Contracts;
using System.Text.RegularExpressions;

namespace Rupiq.AI.Workflows;

public sealed partial class SpendingTools
{
    internal string? OriginalText
    {
        get; set;
    }

    private static long RecordedTotal(ExpenseItem[] rows, string item) => item.Length == 0 ? rows.Sum(x => x.AmountMinor) :
        rows.SelectMany(e => ReceiptLine.Validate(e.Items, e.AmountMinor)).Where(x => ProductMatches(x, item)).Sum(x => x.AmountMinor);

    // Preserve script marks and word boundaries. A named item may be part of a longer
    // receipt label, but "tea" must never count "steak" or "teapot".
    private static string Words(string value) =>
        Regex.Replace(value.Normalize().ToLowerInvariant(), @"[^\p{L}\p{M}\p{Nd}]+", " ").Trim();

    private static bool ProductMatches(ReceiptLine line, string item)
    {
        if (item == "")
        {
            return true;
        }
        var phrase = Words(item);
        var key = MerchantKey(item);
        bool MatchesName(string name) => MerchantKey(name) == key ||
            (phrase.Length >= 2 && $" {Words(name)} ".Contains($" {phrase} ", StringComparison.Ordinal));
        return key.Length > 0 && (MatchesName(line.Name) || line.Alias != null && MatchesName(line.Alias));
    }

    internal async Task<string> SelectedItem(string label, CancellationToken ct)
    {
        if (Memory.Filter is not { View: "items" } prior || !Memory.ItemLabels.Contains(label))
        {
            return Clarify;
        }
        var rows = await Items(prior.From, prior.Through, prior.Category, prior.Merchant, ct, true);
        var selection = prior with
        {
            Item = label
        };
        Memory.Filter = selection;
        return await Purchases(rows, selection, ct, exact: true);
    }

    private async Task<string> Purchases(ExpenseItem[] rows, SpendingFilter filter, CancellationToken ct, bool exact = false)
    {
        if (OriginalText is not null && filter.Item.Length > 0)
        {
            var recorded = rows.SelectMany(x => ReceiptLine.Validate(x.Items, x.AmountMinor)).ToArray();
            if (!recorded.Any(line => ProductMatches(line, filter.Item)))
            {
                var matches = recorded.Select(x => x.Name).Where(name => name.Length >= 2 &&
                    OriginalText.Contains(name, StringComparison.OrdinalIgnoreCase) &&
                    !filter.Merchant.Contains(name, StringComparison.OrdinalIgnoreCase)).Distinct().Take(2).ToArray();
                if (matches.Length == 1)
                {
                    filter = filter with
                    {
                        Item = matches[0]
                    };
                    Memory.Filter = filter;
                }
            }
        }
        var period = Period(filter.From, filter.Through);
        var label = Filter(filter.Category, filter.Merchant) + filter.Item + " " + period;
        var ordered = rows.OrderByDescending(x => x.SpentOn).ThenBy(x => x.Id).ToArray();
        var lines = ordered.SelectMany(e => ReceiptLine.Validate(e.Items, e.AmountMinor)
            .Where(line => exact ? (line.Alias ?? line.Name).Normalize().Trim().Equals(filter.Item, StringComparison.OrdinalIgnoreCase)
                : ProductMatches(line, filter.Item)).Select(line => (Expense: e, Line: line))).ToArray();
        if (lines.Length == 0)
        {
            if (exact)
            {
                return Render("No matching recorded items in that period.", label.Trim());
            }
            if (ordered.Length == 0 || filter.Item.Length > 0)
            {
                return await Missing(filter, ct, ordered.Any(e => ReceiptLine.Validate(e.Items, e.AmountMinor).Length == 0));
            }
            var recent = ordered[0];
            return Render("No item details are available. Latest transaction total",
                $"{label.Trim()}\n{recent.SpentOn:dd MMM yyyy} · {recent.Merchant} · {Money(recent.AmountMinor)}");
        }
        var incomplete = ordered.Any(e => ReceiptLine.Validate(e.Items, e.AmountMinor).Length == 0);
        var total = Money(lines.Sum(x => x.Line.AmountMinor));
        if (filter.Item.Length > 0)
        {
            var matches = lines.Take(filter.Limit).Select(x => $"{x.Expense.SpentOn:dd MMM yyyy} · {x.Expense.Merchant} · {x.Line.Name} · {Money(x.Line.AmountMinor)}");
            if (Style is { } style)
            {
                var names = lines.Select(x => x.Line.Alias ?? x.Line.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
                var stores = lines.Select(x => x.Expense.Merchant).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
                var subject = names.Length == 1 ? names[0] : filter.Item;
                var location = stores.Length == 1 ? $" · {stores[0]}" : "";
                var when = style.Period(filter.From, filter.Through, today, ReplyLanguage);
                var caveat = incomplete ? " " + PurchaseSummary.Incomplete(ReplyLanguage) : "";
                return Say($"{subject}{location} — " + string.Format(style.Spent, when, total) + caveat,
                    $"{label.Trim()}\n" + string.Join("\n", matches));
            }
            return Render(incomplete ? "Here’s what I found on the itemized receipts. Some receipts lack details." : "Here’s what you spent on this item.",
                $"{label.Trim()}\nΣ {total}\n" + string.Join("\n", matches));
        }

        // Count distinct purchases, even if the same product appears twice on one bill.
        var products = lines.GroupBy(x => (x.Line.Alias ?? x.Line.Name).Normalize().Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                Name = PurchaseSummary.Name(g.Key, ReplyLanguage),
                Original = g.First().Line.Name,
                Key = g.Key,
                Amount = g.Sum(x => x.Line.AmountMinor),
                Count = g.Select(x => x.Expense.Id).Distinct().Count()
            }).OrderByDescending(x => x.Amount).ThenBy(x => x.Name, StringComparer.Ordinal).ToArray();
        Memory.ItemLabels = products.Take(filter.Limit).Select(p => p.Key).ToArray();
        var breakdown = products.Take(filter.Limit).Select(x =>
            (x.Name == x.Original ? x.Name : $"{x.Name} / {x.Original}") + $" · {Money(x.Amount)}" + (x.Count > 1 ? $" · 🧾 {x.Count}" : ""));
        var merchant = ordered.Select(x => x.Merchant).Distinct().Take(2).ToArray();
        var title = merchant.Length == 1 ? $"{merchant[0]} · {period}" : label.Trim();
        var more = products.Length > filter.Limit ? $" · {filter.Limit}/{products.Length}" : "";
        var details = $"{title}{more}\n" + string.Join("\n", breakdown);
        if (!incomplete && products.Length > 1 && Style != null)
        {
            var top = products[0];
            var highlights = string.Join(", ", products.Take(Math.Min(3, filter.Limit)).Select(p => p.Name));
            var intro = $"{highlights}. " + PurchaseSummary.Describe(ReplyLanguage, total, top.Name, Money(top.Amount));
            return Say(intro, details);
        }
        if (!incomplete && products.Length > 1)
        {
            return Breakdown([
                ("You spent a total of",total),
                ("You spent the most on",$"{products[0].Name} · {Money(products[0].Amount)}"),
                ("Here’s what you bought",details)
            ]);
        }
        var heading = incomplete ? "Here’s what I found on the itemized receipts. Some purchases lack details." :
            "Here’s what you bought.";
        return Render(heading, $"Σ {total}\n{details}");
    }

    private async Task<string> Missing(SpendingFilter filter, CancellationToken ct, bool incomplete = false)
    {
        var label = Filter(filter.Category, filter.Merchant) + filter.Item + " " + Period(filter.From, filter.Through);
        if (filter.Merchant.Length > 0 || filter.Item.Length > 0 || filter.Category.Length > 0)
        {
            var history = await Items(today.AddYears(-1), today, filter.Category, filter.Merchant, ct, filter.View == "items");
            foreach (var expense in history.OrderByDescending(e => e.SpentOn).ThenBy(e => e.Id))
            {
                if (expense.SpentOn >= filter.From && expense.SpentOn <= filter.Through)
                {
                    continue;
                }
                var amount = filter.Item == "" ? expense.AmountMinor : ReceiptLine.Validate(expense.Items, expense.AmountMinor)
                    .Where(line => ProductMatches(line, filter.Item)).Sum(line => line.AmountMinor);
                if (amount > 0)
                {
                    return Render(incomplete ? "No matching recorded items. Some receipts lack details. Latest match in the past year" : "No matching purchase in that period. Latest match in the past year",
                        $"{label.Trim()}\n{expense.SpentOn:dd MMM yyyy} · {expense.Merchant} · {expense.Category} · {Money(amount)}");
                }
            }
        }
        return Render(incomplete ? "No matching recorded items. Some receipts lack details." : "No matching expenses", label.Trim());
    }
}
