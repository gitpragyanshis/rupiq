using Microsoft.AspNetCore.Components;
using Rupiq.Contracts;
using System.Text.Json;

namespace Rupiq.Web.Components;

public partial class Inbox
{
    [Parameter]
    public EventCallback<Guid> Review
    {
        get; set;
    }
    [Parameter]
    public EventCallback<string> Ask
    {
        get; set;
    }
    const string Path = "api/demo/inbox";
    readonly string[] tabs = ["All", "Extracted", "Review", "Skipped"];
    readonly CancellationTokenSource lifetime = new();
    InboxSnapshot? data;
    string filter = "All", error = "";
    bool busy, confirmReset;
    bool Processing => data?.Messages.Any(m => m.Status == "Processing") == true;
    IEnumerable<InboxMessage> Messages(string tab) => data!.Messages.Where(m => tab == "All" || m.Status == tab);

    protected override async Task OnInitializedAsync()
    {
        await Refresh();
        if (Simulate && data is { Remaining: > 0 } && !Processing && !lifetime.IsCancellationRequested)
        {
            await Generate();
        }
    }

    [Parameter]
    public bool Simulate
    {
        get; set;
    }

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
                if (Processing && !busy && error == "")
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
    Task Generate()
    {
        filter = "All";
        return Run(Path);
    }
    Task Resolve(Guid line, Guid decision) => Run($"{Path}/resolve/{line}", new MatchDecision(decision));
    Task Action(Guid email, string action) => Run($"{Path}/{email}/{action}");
    Task Reset() => Run("api/demo/reset");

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
                if (url == "api/demo/reset")
                {
                    Navigation.NavigateTo("/", true);
                    return;
                }
            }
            data = await client.GetFromJsonAsync<InboxSnapshot>(Path, lifetime.Token);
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
