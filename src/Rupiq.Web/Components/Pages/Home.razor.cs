using Microsoft.AspNetCore.Components;
using Rupiq.Contracts;
using System.Net.Http.Json;
using System.Globalization;

namespace Rupiq.Web.Components.Pages;

public partial class Home
{
    [Inject] private IHttpClientFactory Clients { get; set; } = default!;
    record Group(string Name, decimal Amount, string Color);
    static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    static readonly string[] Sections = ["Overview", "Transactions", "Categories"];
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
    string section = "Overview", dialog = "", merchant = "", category = "", search = "", file = "";
    decimal? amount;
    int LastDay => offset == 0 ? today.Day : DateTime.DaysInMonth(month.Year, month.Month);
    string MonthName => month.ToString("MMMM", India);
    IEnumerable<ExpenseItem> Current => expenses.Where(e => InMonth(e, month)).OrderByDescending(e => e.SpentOn);
    decimal Total => Current.Sum(e => e.Amount);
    decimal Previous => expenses.Where(e => InMonth(e, month.AddMonths(-1)) && e.SpentOn.Day <= LastDay).Sum(e => e.Amount);
    IEnumerable<Group> Groups => Categories.Select((c,i) =>
        new Group(c, Current.Where(e => e.Category == c).Sum(e => e.Amount), Colors[i % Colors.Length])).OrderByDescending(g => g.Amount);
    static string Money(decimal value) => "₹" + value.ToString(value % 1 == 0 ? "N0" : "N2", India);
    static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    decimal Ceiling => Math.Ceiling(Math.Max(1, Math.Max(Total, Previous)) / 4000) * 4000;
    string Points(DateOnly period)
    {
        decimal sum = 0;
        return string.Join(" ", Enumerable.Range(1, LastDay).Select(d =>
        {
            sum += expenses.Where(e => InMonth(e, period) && e.SpentOn.Day == d).Sum(e => e.Amount);
            return $"{Number((d-1)*600m/Math.Max(1, LastDay-1))},{Number(200-200*sum/Ceiling)}";
        }));
    }
    string Ring()
    {
        if (Total == 0) return "#e6e5eb";
        decimal offset = 0;
        var segments = Groups.Select(g =>
        {
            var start = offset;
            offset += 100 * g.Amount / Total;
            return $"{g.Color} {Number(start)}% {Number(offset)}%";
        });
        return "conic-gradient(" + string.Join(",", segments) + ")";
    }
    protected override Task OnInitializedAsync() => LoadAsync();

    async Task LoadAsync()
    {
        loading = true;
        error = "";
        try
        {
            using var client = Clients.CreateClient("api");
            var dashboard = await client.GetFromJsonAsync<ExpenseDashboard>("api/expenses")
                ?? throw new System.Text.Json.JsonException();
            today = dashboard.Today;
            sample = dashboard.Sample;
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

    void Open(string name)
    {
        dialog = name;
        saveError = "";
        file = merchant = "";
        amount = null;
        day = LastDay;
    }
    async Task Save()
    {
        if (saving || amount is null || day < 1 || day > LastDay) return;
        var request = new CreateExpense(merchant, category, amount.Value, month.AddDays(day - 1));
        if (!request.IsValid(today))
        {
            saveError = "Check the merchant, amount and date.";
            return;
        }

        saving = true;
        saveError = "";
        try
        {
            using var client = Clients.CreateClient("api");
            using var response = await client.PostAsJsonAsync("api/expenses", request);
            response.EnsureSuccessStatusCode();
            var saved = await response.Content.ReadFromJsonAsync<ExpenseItem>()
                ?? throw new System.Text.Json.JsonException();
            expenses.Insert(0, saved);
            search = dialog = "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            saveError = "Could not confirm the save. Reload to check before trying again.";
        }
        finally { saving = false; }
    }
}
