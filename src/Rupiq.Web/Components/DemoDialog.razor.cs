using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Rupiq.Contracts.Bills;

namespace Rupiq.Web.Components;

public partial class DemoDialog
{
    [Inject] private IHttpClientFactory Clients { get; set; } = default!;

    private Task OnKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape" && !busy)
        {
            return Closed.InvokeAsync();
        }

        return Task.CompletedTask;
    }

    [Parameter]
    public EventCallback Closed
    {
        get; set;
    }
    [Parameter]
    public EventCallback<Guid[]> Queued
    {
        get; set;
    }
    DemoDocument[] documents = [];
    readonly HashSet<DemoDocument> selected = [];
    readonly Dictionary<DemoDocument, Guid> queued = [];
    bool busy, canScan;
    string error = "";
    int Remaining => selected.Count - queued.Count;

    protected override Task OnInitializedAsync() => Shuffle();

    void Toggle(DemoDocument doc, bool include)
    {
        if (include)
        {
            selected.Add(doc);
        }
        else
        {
            selected.Remove(doc);
        }
    }

    async Task Shuffle()
    {
        busy = true;
        error = "";
        try
        {
            using var client = Clients.CreateClient("api");
            var batch = await client.GetFromJsonAsync<DemoBatch>("api/demo/documents") ?? throw new System.Text.Json.JsonException();
            canScan = batch.CanScan;
            documents = batch.Documents;
            if (!canScan)
            {
                error = "Rupiq AI scanning isn’t configured. You can still preview the samples.";
            }

            selected.Clear();
            selected.UnionWith(documents);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            error = "Couldn’t generate the previews. Try Shuffle again.";
        }
        finally { busy = false; }
    }

    Task Review() => Queued.InvokeAsync(queued.Values.ToArray());

    async Task Scan()
    {
        if (busy || !canScan || Remaining == 0)
        {
            return;
        }

        busy = true;
        error = "";
        try
        {
            using var client = Clients.CreateClient("api");
            client.DefaultRequestHeaders.Add("X-Rupiq-Client", "Blazor");
            client.DefaultRequestHeaders.Add("X-Rupiq-Sample", "true");
            foreach (var doc in documents.Where(d => selected.Contains(d) && !queued.ContainsKey(d)))
            {
                using var form = new MultipartFormDataContent();
                form.Add(new ByteArrayContent(doc.Image), "file", $"{doc.Title}-{doc.Date:yyyy-MM-dd}.jpg");
                using var response = await client.PostAsync($"api/bills?language=en-IN&handwritten={doc.Handwritten}&camera=false", form);
                response.EnsureSuccessStatusCode();
                var bill = await response.Content.ReadFromJsonAsync<Receipt>() ?? throw new System.Text.Json.JsonException();
                queued.Add(doc, bill.Id);
            }
            await Review();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            error = "Some uploads didn’t finish. Retry the remaining files or check Recent receipts in Chat.";
        }
        finally { busy = false; }
    }
}
