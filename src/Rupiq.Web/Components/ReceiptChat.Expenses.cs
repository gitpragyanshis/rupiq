using Rupiq.Contracts;

namespace Rupiq.Web.Components;

public partial class ReceiptChat
{
    private bool expenseMode;
    private CreateExpense[] entries = [];
    private string entryLanguage = "en-IN";
    private ChatTurn? readback;

    private void ExitExpenses()
    {
        expenseMode = false;
        entries = [];
        readback = null;
        draft = "";
        detectedLanguage = null;
        error = "";
    }

    private void ChangeCategory(CreateExpense entry, string? category)
    {
        if (!busy && category != null && Categories.Contains(category))
        {
            ReviewEntries(entries.Select(x => ReferenceEquals(entry, x) ? x with { Category = category } : x).ToArray());
        }
    }

    private void ReviewEntries(CreateExpense[] items)
    {
        entries = items;
        readback = new("", string.Join(". ", items.Select(x => $"{x.Merchant} ₹{Inr.ToRupees(x.AmountMinor):0.##}")), entryLanguage);
    }

    private Task PreviewExpenses() => Run(async () =>
    {
        if (string.IsNullOrWhiteSpace(draft))
        {
            error = "Speak or type your expenses first.";
            return;
        }
        using var response = await api.PostAsJsonAsync("api/chat/voice/draft", new ExpenseCommand(draft, entries), lifetime.Token);
        if (!response.IsSuccessStatusCode)
        {
            error = "Couldn’t verify every entry. Use digits for each amount and repeat the exact item name for corrections. For other dates use Add expense on Overview.";
            return;
        }
        var items = await response.Content.ReadFromJsonAsync<CreateExpense[]>(lifetime.Token);
        if (items is not { Length: > 0 })
        {
            error = "No expenses identified.";
            return;
        }
        entryLanguage = chatLanguage != "auto" ? chatLanguage : detectedLanguage ?? ChatLanguages.DominantScriptLanguage(draft) ?? entryLanguage;
        ReviewEntries(items);
        draft = "";
        detectedLanguage = null;
    });

    private Task SaveEntries() => Run(async () =>
    {
        if (!expenseMode || entries.Length == 0 || draft.Length > 0)
        {
            return;
        }
        try
        {
            using var response = await api.PostAsJsonAsync("api/expenses/batch", entries, lifetime.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                var match = await response.Content.ReadFromJsonAsync<CreateExpense>(lifetime.Token);
                error = $"Possible duplicate at {match?.Merchant}. Nothing saved. Remove it and use Add expense on Overview to resolve the match.";
                return;
            }
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            error = "Couldn’t verify the save. Check Transactions before retrying.";
            return;
        }
        var date = entries.Max(x => x.SpentOn);
        ExitExpenses();
        await Saved.InvokeAsync(date);
    });
}
