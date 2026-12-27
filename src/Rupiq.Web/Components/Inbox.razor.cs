using Microsoft.AspNetCore.Components;
using Rupiq.Contracts;
using System.Text.Json;

namespace Rupiq.Web.Components;

public partial class Inbox
{
    [Parameter, EditorRequired] public string[] Categories { get; set; } = [];
    [Parameter]
    public DateOnly Today
    {
        get; set;
    }
    Guid? reviewing;
    bool refreshPending;
    string receiptNotice = "";

    async Task FinishReview(string notice)
    {
        reviewing = null;
        receiptNotice = notice;
        refreshPending = true;
        await Refresh();
    }

    [Parameter]
    public EventCallback<string> Ask
    {
        get; set;
    }
    const string Path = "api/demo/inbox";
    readonly string[] tabs = ["All", "Extracted", "Coupon", "Review", "Skipped"];
    readonly CancellationTokenSource lifetime = new();
    InboxSnapshot? data;
    string filter = "All", error = "";
    bool busy;
    bool Processing => data?.Messages.Any(m => m.Status == "Processing") == true;
    IEnumerable<InboxMessage> Messages(string tab) => data!.Messages.Where(m => tab == "All" || m.Status == tab);

    [Parameter]
    public EventCallback ConfigureEmails
    {
        get; set;
    }

    protected override Task OnInitializedAsync() => Refresh();

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(lifetime.Token))
            {
                if (!busy && (refreshPending || (Processing && error == "")))
                {
                    await Refresh();
                    StateHasChanged();
                }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
    }

    Guid? previewId;
    string preview = "";

    static string Summary(InboxLine[] lines, long total)
    {
        var added = lines.Where(l => !l.Linked).ToArray();
        var largest = added.MaxBy(l => l.AmountMinor);
        var summary = $"Your inbox added {added.Length} purchases totalling ₹{Inr.ToRupees(total):N2}. " +
            $"{lines.Length - added.Length} were linked to existing expenses and counted only once.";
        return largest is null ? summary : summary +
            $" The largest new expense was ₹{Inr.ToRupees(largest.AmountMinor):N2} at {largest.Merchant}.";
    }

    async Task Preview(Guid id)
    {
        if (previewId == id)
        {
            previewId = null;
            return;
        }
        try
        {
            busy = true;
            using var client = Clients.CreateClient();
            var bytes = await client.GetByteArrayAsync($"api/bills/{id}/preview", lifetime.Token);
            preview = "data:image/jpeg;base64," + Convert.ToBase64String(bytes);
            previewId = id;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            error = "Attachment preview unavailable.";
        }
        finally
        {
            busy = false;
        }
    }

    Task Refresh() => Run(null);
    Task Resolve(Guid line, Guid decision) => Run($"{Path}/resolve/{line}", new MatchDecision(decision));
    Task Action(Guid email, string action) => Run($"{Path}/{email}/{action}");

    async Task Run(string? url, MatchDecision? decision = null)
    {
        if (busy)
        {
            return;
        }
        busy = true;
        error = "";
        try
        {
            using var client = Clients.CreateClient();
            if (url is not null)
            {
                using var response = await client.PostAsJsonAsync(url, decision, lifetime.Token);
                response.EnsureSuccessStatusCode();
            }
            do
            {
                refreshPending = false;
                data = await client.GetFromJsonAsync<InboxSnapshot>(Path, lifetime.Token);
            }
            while (refreshPending && !lifetime.IsCancellationRequested);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            error = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized }
                ? "Demo expired. Reload the page to start again." : "Couldn’t update the inbox. Refresh to check your emails.";
        }
        finally
        {
            busy = false;
        }
    }

    public void Dispose() => lifetime.Cancel();
}
