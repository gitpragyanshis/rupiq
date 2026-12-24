using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Rupiq.Contracts;
using Rupiq.Contracts.Bills;

namespace Rupiq.Web.Components;

public partial class ReceiptChat
{
    [Parameter, EditorRequired] public string[] Categories { get; set; } = [];
    [Parameter] public DateOnly Today { get; set; }
    [Parameter] public EventCallback<DateOnly> Saved { get; set; }

    private readonly CancellationTokenSource lifetime = new();
    private HttpClient api = default!;
    private Receipt[] history = [];
    private Receipt? current;
    private bool busy, handwritten, verified;
    private string error = "", preview = "", language = "indic", merchant = "", category = "";
    private DateOnly? spentOn;
    private decimal? amount;
    private int picker;

    protected override async Task OnInitializedAsync()
    {
        api = Clients.CreateClient("api");
        api.DefaultRequestHeaders.Add("X-Rupiq-Client", "Blazor");
        await Refresh();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(lifetime.Token))
            {
                if (busy || !history.Any(Processing)) continue;
                await Refresh();
                StateHasChanged();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    private static bool Processing(Receipt r) => r.Stage is "Uploaded" or "ReadyToExtract" or "Extracting";

    private static string StageText(Receipt r) => r.Stage switch
    {
        "Uploaded" or "ReadyToExtract" or "Extracting" => r.Handwritten ? "Reading handwriting" : "Reading bill details",
        "NeedsClarification" => "Confirm before scanning",
        "AwaitingConfirmation" => "Ready for review",
        "Completed" => "Saved",
        "Rejected" => "Not a receipt",
        "Failed" => "Needs attention",
        _ => r.Stage
    };

    private void Reset()
    {
        current = null;
        preview = error = "";
    }

    private void Select(Receipt receipt)
    {
        Reset();
        current = receipt;
        merchant = receipt.Merchant ?? "";
        amount = receipt.TotalMinor is long value ? Inr.ToRupees(value) : null;
        spentOn = receipt.BillDate;
        category = receipt.Category is string c && Categories.Contains(c) ? c : "";
        verified = false;
    }

    private async Task Run(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        error = "";
        try { await action(); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
        {
            error = "Couldn’t complete that request. Refresh recent receipts to check its status.";
        }
        finally { busy = false; }
    }

    private Task Refresh() => Run(LoadHistory);

    private async Task LoadHistory()
    {
        history = await api.GetFromJsonAsync<Receipt[]>("api/bills", lifetime.Token) ?? [];
        if (current is { } old && history.FirstOrDefault(r => r.Id == old.Id) is { } latest &&
            old.Stage != latest.Stage)
            Select(latest with { Duplicate = old.Duplicate });
    }

    private Task Upload(InputFileChangeEventArgs e, bool camera) => Run(async () =>
    {
        if (e.FileCount != 1 || e.File.Size is <= 0 or > BillUpload.MaxBytes)
        {
            error = "Choose one file up to 10 MB.";
            picker++;
            return;
        }
        var ct = lifetime.Token;
        using var form = new MultipartFormDataContent();
        form.Add(new StreamContent(e.File.OpenReadStream(BillUpload.MaxBytes, ct)), "file", e.File.Name);
        using var reply = await api.PostAsync($"api/bills?language={language}&handwritten={handwritten}&camera={camera}", form, ct);
        picker++;
        if (reply.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            error = "Please upload a readable JPG, PNG or unlocked PDF of up to five pages.";
            return;
        }
        await Handle(reply);
    });

    private Task Act(string action) => Run(async () =>
    {
        using var reply = await api.PostAsync($"api/bills/{current!.Id}/actions/{action}", null, lifetime.Token);
        await Handle(reply);
    });

    private async Task Handle(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var item = await response.Content.ReadFromJsonAsync<Receipt>(lifetime.Token);
        if (item is null || item.Stage == "Discarding") Reset();
        else Select(item);
        await LoadHistory();
    }

    private Task TogglePreview() => Run(async () =>
    {
        preview = preview.Length > 0 ? "" : "data:image/jpeg;base64," +
            Convert.ToBase64String(await api.GetByteArrayAsync($"api/bills/{current!.Id}/preview", lifetime.Token));
    });

    private Task Confirm() => Run(async () =>
    {
        if (!verified || amount is null || !Inr.TryToPaise(amount.Value, out var paise) || spentOn is null)
        {
            error = "Check the amount, date and confirmation.";
            return;
        }
        var expense = new CreateExpense(merchant, category, paise, spentOn.Value);
        if (!expense.IsValid(Today))
        {
            error = "Check the merchant, category and date.";
            return;
        }
        using var response = await api.PostAsJsonAsync($"api/bills/{current!.Id}/confirm", expense, lifetime.Token);
        response.EnsureSuccessStatusCode();
        await Saved.InvokeAsync(expense.SpentOn);
    });

    public void Dispose()
    {
        lifetime.Cancel();
        api.Dispose();
    }
}
