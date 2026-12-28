using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Rupiq.Contracts;
using System.Net.Http.Json;
using System.Globalization;

namespace Rupiq.Web.Components.Pages;

public partial class Home
{
    [Inject] private Workspace Clients { get; set; } = default!;
    record Group(string Name, long AmountMinor, string Color);
    static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    string[] Sections => sample ? ["Overview", "Transactions", "Inbox", "Categories", "Savings", "Chat"] : ["Overview", "Transactions", "Categories", "Savings", "Chat"];
    string[] Categories = [];
    List<ExpenseItem> expenses = [];
    bool loading = true, saving, sample;
    string error = "", saveError = "";
    DateOnly today;
    int offset, day;
    DateOnly month => new DateOnly(today.Year, today.Month, 1).AddMonths(-offset);
    IEnumerable<DateOnly> Months => expenses.Select(e => new DateOnly(e.SpentOn.Year, e.SpentOn.Month, 1))
        .Concat(Enumerable.Range(0, 12).Select(i => new DateOnly(today.Year, today.Month, 1).AddMonths(-i)))
        .Distinct().OrderDescending();
    int Offset(DateOnly date) => 12 * (today.Year - date.Year) + today.Month - date.Month;
    static bool InMonth(ExpenseItem e, DateOnly period) =>
        e.SpentOn.Year == period.Year && e.SpentOn.Month == period.Month;
    static readonly string[] Colors = ["#6454d9", "#269e97", "#518adf", "#eea044", "#cf6596"];
    string section = "Overview", dialog = "", merchant = "", category = "", search = "";
    decimal? amount;
    int LastDay => offset == 0 ? today.Day : DateTime.DaysInMonth(month.Year, month.Month);
    string MonthName => month.ToString("MMMM", India);
    IEnumerable<ExpenseItem> Current => expenses.Where(e => InMonth(e, month)).OrderByDescending(e => e.SpentOn);
    long Total => Current.Sum(e => e.AmountMinor);
    long Previous => expenses.Where(e => InMonth(e, month.AddMonths(-1)) && e.SpentOn.Day <= LastDay).Sum(e => e.AmountMinor);
    IEnumerable<Group> Groups => Categories.Select((c, i) =>
        new Group(c, Current.Where(e => e.Category == c).Sum(e => e.AmountMinor), Colors[i % Colors.Length])).OrderByDescending(g => g.AmountMinor);
    static string Money(long minor) => "₹" + Inr.ToRupees(minor).ToString(minor % Inr.PaisePerRupee == 0 ? "N0" : "N2", India);
    static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    const decimal ChartStep = 4_000m * Inr.PaisePerRupee;
    decimal Ceiling => Math.Ceiling(Math.Max(1, Math.Max(Total, Previous)) / ChartStep) * ChartStep;
    string Points(DateOnly period)
    {
        long sum = 0;
        return string.Join(" ", Enumerable.Range(1, LastDay).Select(d =>
        {
            sum += expenses.Where(e => InMonth(e, period) && e.SpentOn.Day == d).Sum(e => e.AmountMinor);
            return $"{Number((d - 1) * 600m / Math.Max(1, LastDay - 1))},{Number(200 - 200m * sum / Ceiling)}";
        }));
    }
    string Ring()
    {
        if (Total == 0)
        {
            return "#e6e5eb";
        }

        decimal offset = 0;
        var segments = Groups.Select(g =>
        {
            var start = offset;
            offset += 100m * g.AmountMinor / Total;
            return $"{g.Color} {Number(start)}% {Number(offset)}%";
        });
        return "conic-gradient(" + string.Join(",", segments) + ")";
    }
    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
        if (sample && Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query).TryGetValue("inbox", out var inbox) && inbox == "1")
        {
            section = "Inbox";
        }
        else if (sample && Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query).ContainsKey("savings"))
        {
            openCouponTab = true;
            section = "Savings";
        }
    }

    async Task LoadAsync()
    {
        loading = true;
        error = "";
        try
        {
            using var client = Clients.CreateClient();
            var dashboard = await client.GetFromJsonAsync<ExpenseDashboard>("api/expenses")
                ?? throw new System.Text.Json.JsonException();
            today = dashboard.Today;
            sample = dashboard.Sample;
            defaultEmailCount = dashboard.DefaultEmailCount;
            hasHistory = dashboard.HasHistory;
            Categories = dashboard.Categories;
            category = Categories[0];
            expenses = dashboard.Expenses.ToList();
            offset = sample && expenses.Count > 0 ? Offset(expenses[0].SpentOn) : 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            error = "Unable to load expenses. Check that the API is running.";
        }
        finally { loading = false; }
    }

    [Inject] private ChatSession Session { get; set; } = default!;

    async Task ReceiptSaved(DateOnly spentOn)
    {
        section = "Overview";
        await LoadAsync();
        if (error == "")
        {
            offset = Offset(spentOn);
        }
    }

    void OnDialogKeyDown(Microsoft.AspNetCore.Components.Web.KeyboardEventArgs e)
    {
        if (!saving && e.Key == "Escape")
        {
            dialog = "";
        }
    }

    Task PrepareQuestion(string question)
    {
        Session.Active = new()
        {
            InitialDraft = question
        };
        return Navigate("Chat");
    }

    Task Discuss(string summary)
    {
        Session.Active = new();
        Session.Record("What did my inbox add?", summary);
        return Navigate("Chat");
    }

    bool hasHistory;
    int emailCount, defaultEmailCount, inboxKey;

    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    bool starting, tourHidden, tourError;

    void TourInbox()
    {
        OpenEmails();
        emailCount = 50;
    }

    async Task StartDemo()
    {
        if (starting || !sample || hasHistory || expenses.Count != 0)
        {
            return;
        }
        starting = true;
        tourError = false;
        try
        {
            using var client = Clients.CreateClient();
            using var response = await client.PostAsync("api/demo/start", null);
            response.EnsureSuccessStatusCode();
            await LoadAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            tourError = true;
        }
        finally
        {
            starting = false;
        }
    }

    void OpenEmails()
    {
        saveError = "";
        emailCount = defaultEmailCount;
        dialog = "Generate sample emails";
    }

    WishCard[] couponTargets = [];
    Guid? couponTarget;

    async Task OpenCoupons()
    {
        saveError = "";
        emailCount = 10;
        couponTarget = null;
        couponTargets = [];
        dialog = "Generate sample coupon emails";
        if (sample)
        {
            try
            {
                using var client = Clients.CreateClient();
                couponTargets = await client.GetFromJsonAsync<WishCard[]>("api/wishlist") ?? [];
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                saveError = "Couldn’t load wishlist items. You can still generate a mix of coupons.";
            }
        }
    }

    void OpenReset()
    {
        saveError = "";
        dialog = "Reset sample workspace";
    }

    async Task ConfirmSimulation()
    {
        bool coupons = dialog == "Generate sample coupon emails";
        bool reset = dialog == "Reset sample workspace";
        bool targeted = coupons && sample && couponTarget.HasValue;
        if (saving || (!reset && !targeted && emailCount is < 1 or > 100))
        {
            return;
        }
        saving = true;
        saveError = "";
        try
        {
            string action = reset ? "reset" : targeted ? $"wishlist/{couponTarget}/coupon" : coupons ? $"coupons?count={emailCount}" : $"inbox?count={emailCount}";
            int status;
            if (sample && !reset)
            {
                using var client = Clients.CreateClient();
                using var response = await client.PostAsync($"api/demo/{action}", null);
                status = (int)response.StatusCode;
            }
            else
            {
                status = await JS.InvokeAsync<int>("rupiqSimulation", action);
            }
            if (status == 429)
            {
                saveError = coupons ? "This sample workspace holds 100 coupons. Choose fewer or reset the sample workspace." : "No email batches left. Reset the sample workspace to start again.";
                return;
            }
            if (status != (reset || targeted ? 204 : 202))
            {
                saveError = "Couldn’t update the sample workspace. Reload and try again.";
                return;
            }
            if (reset || !sample)
            {
                Navigation.NavigateTo(reset ? "/?sample=1" : coupons ? "/?sample=1&savings=1" : "/?sample=1&inbox=1", forceLoad: true);
                return;
            }
            inboxKey++;
            openCouponTab = coupons && !targeted;
            section = coupons ? "Savings" : "Inbox";
            dialog = "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JSException)
        {
            saveError = "Couldn’t update the sample workspace. Reload to check its status.";
        }
        finally
        {
            saving = false;
        }
    }

    async Task HistoryChanged()
    {
        if (!sample)
        {
            Navigation.NavigateTo("/?sample=1", forceLoad: true);
            return;
        }
        dialog = "";
        await LoadAsync();
    }

    async Task ClearHistory()
    {
        saving = true;
        try
        {
            using var client = Clients.CreateClient();
            using var response = await client.DeleteAsync("api/demo/history");
            response.EnsureSuccessStatusCode();
            await HistoryChanged();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            error = "Couldn’t clear generated history. Reload to check your expenses.";
        }
        finally
        {
            saving = false;
        }
    }

    void ReviewCategory(string name)
    {
        offset = 0;
        search = name;
        section = "Transactions";
    }

    ElementReference sampleTools;
    bool focusSamples;

    async Task ShowSamples()
    {
        await Navigate("Overview");
        focusSamples = section == "Overview" && error == "";
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (focusSamples && section == "Overview" && !loading && error == "")
        {
            focusSamples = false;
            await sampleTools.FocusAsync();
        }
    }

    bool openCouponTab;
    async Task Navigate(string target)
    {
        openCouponTab = false;
        var refresh = sample && target is "Overview" or "Transactions" or "Categories";
        section = target;
        search = "";
        if (refresh)
        {
            await LoadAsync();
        }
    }

    ExpenseItem[] matches = [];
    CreateExpense? pendingExpense;

    void Open(string name)
    {
        matches = [];
        dialog = name;
        saveError = "";
        merchant = "";
        amount = null;
        day = LastDay;
    }
    Task Save() => SaveWithDecision(null);

    async Task SaveWithDecision(Guid? decision)
    {
        if (saving || amount is null || day < 1 || day > LastDay)
        {
            return;
        }

        if (!Inr.TryToPaise(amount.Value, out var paise))
        {
            saveError = "Enter a positive rupee amount with at most two decimal places.";
            return;
        }
        var request = new CreateExpense(merchant, category, paise, month.AddDays(day - 1));
        if (!request.IsValid(today))
        {
            saveError = "Check the merchant, amount and date.";
            return;
        }

        request = request with
        {
            MatchId = request == pendingExpense ? decision : null
        };
        saving = true;
        saveError = "";
        try
        {
            using var client = Clients.CreateClient();
            using var response = await client.PostAsJsonAsync("api/expenses", request);
            if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                pendingExpense = request with
                {
                    MatchId = null
                };
                matches = await response.Content.ReadFromJsonAsync<ExpenseItem[]>() ?? [];
                return;
            }
            response.EnsureSuccessStatusCode();
            var saved = await response.Content.ReadFromJsonAsync<ExpenseItem>()
                ?? throw new System.Text.Json.JsonException();
            if (!expenses.Any(e => e.Id == saved.Id))
            {
                expenses.Insert(0, saved);
            }
            search = dialog = "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            saveError = "Could not confirm the save. Reload to check before trying again.";
        }
        finally { saving = false; }
    }
}
