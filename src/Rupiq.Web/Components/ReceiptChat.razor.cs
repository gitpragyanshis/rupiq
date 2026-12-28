using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using System.Text.Json;
using Rupiq.Contracts;
using Rupiq.Contracts.Bills;

namespace Rupiq.Web.Components;

public partial class ReceiptChat
{
    [Parameter, EditorRequired] public string[] Categories { get; set; } = [];
    [Parameter]
    public bool Sample
    {
        get; set;
    }
    [Parameter]
    public DateOnly Today
    {
        get; set;
    }
    [Parameter]
    public EventCallback<DateOnly> Saved
    {
        get; set;
    }

    [Parameter]
    public Guid? InlineReceipt
    {
        get; set;
    }
    [Parameter]
    public EventCallback Closed
    {
        get; set;
    }

    private readonly CancellationTokenSource lifetime = new();
    private HttpClient api = default!;
    private Receipt[] history = [];
    private Receipt? current;
    private ShoppingPrompt? nextPrompt;
    private Guid? searchId;

    private void RecordVoiceTurn((ChatTurn Turn, ShoppingPrompt? Prompt) result)
    {
        var turn = result.Turn;
        Session.Record(turn.Question, turn.Answer, turn.Language, turn.SmartBuy);
        Session.Active.FollowUp = result.Prompt;
    }

    private async Task EditSearch(ShoppingPrompt prompt)
    {
        draft = $"{BuyCommand} {prompt.Product}{prompt.Limit} ";
        await message.FocusAsync();
    }

    private bool busy, handwritten, verified, shoppingReply;
    private string error = "", preview = "", language = "indic", merchant = "", category = "";
    private DateOnly? spentOn;
    private decimal? amount;
    private static readonly Dictionary<string, string> MonthlyQuestions = new()
    {
        ["English"] = "How much did I spend this month?",
        ["हिन्दी"] = "इस महीने मैंने कितना खर्च किया?",
        ["ଓଡ଼ିଆ"] = "ଏହି ମାସରେ ମୁଁ କେତେ ଖର୍ଚ୍ଚ କରିଛି?",
        ["Hinglish"] = "Maine iss month kitna kharcha kiya?"
    };
    private string questionLanguage = "English";
    private static readonly string[] Prompts = ["How much did I spend?", "Where did my money go?"];
    private ElementReference root, message;
    private const string BuyCommand = "/smartbuy";
    private bool CanShop => staged is null && current is null;
    private bool SuggestShopping => !expenseMode && CanShop && draft.TrimStart().Length > 0 &&
        BuyCommand.StartsWith(draft.TrimStart(), StringComparison.OrdinalIgnoreCase);
    private bool ShoppingDraft => draft.TrimStart().StartsWith(BuyCommand + " ", StringComparison.OrdinalIgnoreCase)
        || draft.TrimStart().StartsWith("Smart Buy:", StringComparison.OrdinalIgnoreCase);

    private async Task StartShopping()
    {
        draft = BuyCommand + " ";
        error = "";
        detectedLanguage = null;
        await message.FocusAsync();
    }

    private int picker;
    private IBrowserFile? staged;
    private bool camera;
    private string draft = "", pending = "", partialReply = "", thumbnail = "";

    private Task NewChat() => SwitchChat(new ChatSession.Thread());

    private async Task SwitchChat(ChatSession.Thread thread)
    {
        Reset();
        RemoveFile();
        ExitExpenses();
        playing = null;
        detectedLanguage = null;
        Session.Active = thread;
        draft = thread.InitialDraft;
        thread.InitialDraft = "";
        if (thread.ReceiptId is not Guid id)
        {
            return;
        }

        await Run(async () =>
        {
            var bill = await api.GetFromJsonAsync<Receipt>($"api/bills/{id}", lifetime.Token);
            if (bill is null)
            {
                return;
            }

            Select(bill);
            await ResumeQuestion();
        });
    }

    private void Detach()
    {
        Reset();
        Session.Active.ReceiptId = null;
        Session.Active.WaitingQuestion = "";
    }

    private void RemoveFile()
    {
        staged = null;
        thumbnail = "";
        handwritten = false;
        language = "indic";
        picker++;
    }

    private Task Stage(InputFileChangeEventArgs e, bool fromCamera) => Run(async () =>
    {
        if (e.FileCount != 1 || e.File.Size is <= 0 or > BillUpload.MaxBytes ||
            e.File.ContentType is not ("image/jpeg" or "image/png" or "application/pdf"))
        {
            error = "Choose one JPG, PNG or PDF up to 10 MB.";
            RemoveFile();
            return;
        }
        staged = e.File;
        camera = fromCamera;
        if (staged.ContentType == "application/pdf")
        {
            return;
        }

        try
        {
            var image = await staged.RequestImageFileAsync("image/jpeg", 240, 240);
            using var buffer = new MemoryStream();
            await image.OpenReadStream(BillUpload.MaxBytes, lifetime.Token).CopyToAsync(buffer, lifetime.Token);
            if (image.ContentType == "image/jpeg" && buffer.Length is > 0 and < 500000)
            {
                thumbnail = "data:image/jpeg;base64," + Convert.ToBase64String(buffer.ToArray());
            }
        }
        catch (JSException) { /* Keep the filename when the browser cannot generate a preview. */ }
    });

    private void DraftEdited()
    {
        if (string.IsNullOrWhiteSpace(draft))
        {
            detectedLanguage = null;
        }
    }

    private Task Ask(string question)
    {
        detectedLanguage = null;
        draft = question;
        return Send();
    }

    private Task Send() => expenseMode ? PreviewExpenses() : SuggestShopping ? StartShopping() : Submit();

    private Task Submit() => Run(async () =>
    {
        var question = draft.Trim();
        if (question.StartsWith('/'))
        {
            if (!CanShop || !ShoppingDraft || question.Length <= BuyCommand.Length)
            {
                error = !CanShop ? "Close or remove the receipt before using Smart Buy."
                    : "Enter /smartbuy followed by a product and optional budget.";
                return;
            }
            question = "Smart Buy: " + question[BuyCommand.Length..].Trim();
        }
        if (question.Length == 0 && staged is null)
        {
            error = "Type a question or attach a receipt.";
            return;
        }
        if (staged is not null)
        {
            var file = staged;
            await Upload(file);
            if (current is null)
            {
                return;
            }

            RemoveFile();
            Session.Record($"Attached {file.Name}", StageText(current));
        }
        if (question.Length == 0)
        {
            return;
        }

        var language = chatLanguage == "auto" && detectedLanguage != null
            ? ChatLanguages.VoiceLanguage(question, detectedLanguage, Session.Active.Turns.LastOrDefault()?.Language)
            : chatLanguage;
        if (current is not null && current.Stage is not ("Completed" or "AwaitingConfirmation"))
        {
            if (current.Stage == "Rejected")
            {
                error = "This upload was rejected. Close the receipt to ask without it.";
                return;
            }
            Session.Active.WaitingLanguage = language;
            detectedLanguage = null;
            Session.Active.WaitingQuestion = question;
            draft = "";
            return;
        }
        await Answer(question, language);
    });

    private async Task Answer(string question, string code)
    {
        draft = "";
        pending = question;
        try
        {
            await StreamReply(code);
            if (string.IsNullOrWhiteSpace(partialReply))
            {
                throw new IOException();
            }

            lifetime.Token.ThrowIfCancellationRequested();
            Session.Record(question, partialReply, replyLanguage, shoppingReply, searchId);
            Session.Active.FollowUp = nextPrompt;
            detectedLanguage = null;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            error = "AI usage limit reached. Try later or use basic English spending questions.";
            draft = question;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or JsonException or OperationCanceledException)
        {
            draft = question;
            error = "Chat was interrupted. Your question is ready to retry.";
        }
        finally { pending = partialReply = ""; }
    }

    private async Task ResumeQuestion()
    {
        if (current is null || Session.Active.WaitingQuestion is not { Length: > 0 } question)
        {
            return;
        }

        if (current.Stage == "Rejected")
        {
            draft = question;
            Session.Active.WaitingQuestion = "";
            return;
        }
        if (current.Stage is not ("AwaitingConfirmation" or "Completed"))
        {
            return;
        }

        Session.Active.WaitingQuestion = "";
        await Answer(question, Session.Active.WaitingLanguage);
    }

    private async Task StreamReply(string code)
    {
        var turns = Session.Active.RecentTurns();
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/chat")
        {
            Content = JsonContent.Create(new ChatRequest(pending, turns, current?.Id, code, Session.Active.Id))
        };
        request.Headers.Accept.ParseAdd("application/x-ndjson");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        using var response = await api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
        var first = true;
        while (await reader.ReadLineAsync(timeout.Token) is { } line)
        {
            var frame = JsonSerializer.Deserialize<ChatEvent>(line, JsonSerializerOptions.Web) ?? throw new IOException();
            switch (frame.Type)
            {
                case "preview":
                    partialReply = frame.Text;
                    break;
                case "delta":
                    partialReply = first ? frame.Text : partialReply + frame.Text;
                    first = false;
                    break;
                case "done" when !first:
                    searchId = frame.SearchId;
                    nextPrompt = frame.Prompt;
                    shoppingReply = frame.Shopping;
                    replyLanguage = frame.Language ?? "en-IN";
                    return;
                default:
                    throw new IOException();
            }
            StateHasChanged();
        }
        throw new IOException("Incomplete answer.");
    }

    protected override async Task OnInitializedAsync()
    {
        api = Clients.CreateClient();
        api.DefaultRequestHeaders.Add("X-Rupiq-Client", "Blazor");
        if (InlineReceipt.HasValue)
        {
            await Refresh();
            return;
        }
        try
        {
            voiceEnabled = await api.GetFromJsonAsync<bool>("api/chat/voice/enabled", lifetime.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            voiceEnabled = false;
        }
        await Refresh();
        await SwitchChat(Session.Active);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        if (!InlineReceipt.HasValue)
        {
            await JS.InvokeVoidAsync("rupiqChat.bind", root);
            var preference = await JS.InvokeAsync<string?>("rupiqVoice.preference");
            if (voiceEnabled && preference != null && ChatLanguages.Valid(preference))
            {
                chatLanguage = preference;
                StateHasChanged();
            }
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(lifetime.Token))
            {
                if (busy || (!history.Any(Processing) && (current is null || !Processing(current))))
                {
                    continue;
                }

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
        matches = [];
        preview = error = "";
    }

    private void Select(Receipt receipt)
    {
        Reset();
        current = receipt;
        if (!InlineReceipt.HasValue)
        {
            Session.Active.ReceiptId = receipt.Id;
        }
        merchant = receipt.Merchant ?? "";
        amount = receipt.TotalMinor is long value ? Inr.ToRupees(value) : null;
        spentOn = receipt.BillDate;
        category = receipt.Category is string c && Categories.Contains(c) ? c : "";
        verified = false;
    }

    private async Task Run(Func<Task> action)
    {
        if (busy)
        {
            return;
        }

        busy = true;
        error = "";
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
        {
            error = InlineReceipt.HasValue ? "Couldn’t update the receipt. Close and reopen it to check its status."
                : "Couldn’t complete that request. Refresh recent receipts to check its status.";
        }
        finally { busy = false; }
    }

    private Task Refresh() => Run(LoadHistory);

    private async Task LoadHistory()
    {
        if (InlineReceipt is Guid id)
        {
            var receipt = await api.GetFromJsonAsync<Receipt>($"api/bills/{id}", lifetime.Token);
            if (receipt != null && current?.Stage != receipt.Stage)
            {
                Select(receipt);
            }
            return;
        }
        history = await api.GetFromJsonAsync<Receipt[]>("api/bills", lifetime.Token) ?? [];
        if (current is { } old)
        {
            var latest = history.FirstOrDefault(r => r.Id == old.Id)
                ?? await api.GetFromJsonAsync<Receipt>($"api/bills/{old.Id}", lifetime.Token);
            if (latest is not null && old.Stage != latest.Stage)
            {
                Select(latest with
                {
                    Duplicate = old.Duplicate
                });
            }
        }
        await ResumeQuestion();
    }

    private async Task Upload(IBrowserFile file)
    {
        var ct = lifetime.Token;
        using var form = new MultipartFormDataContent();
        form.Add(new StreamContent(file.OpenReadStream(BillUpload.MaxBytes, ct)), "file", file.Name);
        using var reply = await api.PostAsync($"api/bills?language={language}&handwritten={handwritten}&camera={camera}", form, ct);
        if (reply.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            error = "Please upload a readable JPG, PNG or unlocked PDF of up to five pages.";
            return;
        }
        await Handle(reply);
    }

    private Task Act(string action) => Run(async () =>
    {
        using var reply = await api.PostAsync($"api/bills/{current!.Id}/actions/{action}", null, lifetime.Token);
        await Handle(reply);
    });

    private async Task Handle(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var item = await response.Content.ReadFromJsonAsync<Receipt>(lifetime.Token);
        if (InlineReceipt.HasValue)
        {
            if (item is null || item.Stage is "Discarding" or "Rejected")
            {
                await Closed.InvokeAsync();
            }
            else
            {
                Select(item);
            }
            return;
        }
        if (item is null || item.Stage == "Discarding")
        {
            Detach();
        }
        else
        {
            Select(item);
        }

        await LoadHistory();
    }

    private Task TogglePreview() => Run(async () =>
    {
        preview = preview.Length > 0 ? "" : "data:image/jpeg;base64," +
            Convert.ToBase64String(await api.GetByteArrayAsync($"api/bills/{current!.Id}/preview", lifetime.Token));
    });

    private ExpenseItem[] matches = [];
    private (Guid Id, CreateExpense Request)? pendingExpense;
    private Task Confirm() => ConfirmWithDecision(null);
    private Task ConfirmWithDecision(Guid? decision) => Run(async () =>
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
        var candidate = (current!.Id, expense);
        var request = expense with
        {
            MatchId = pendingExpense == candidate ? decision : null
        };
        using var response = await api.PostAsJsonAsync($"api/bills/{current.Id}/confirm", request, lifetime.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            pendingExpense = candidate;
            matches = await response.Content.ReadFromJsonAsync<ExpenseItem[]>(lifetime.Token) ?? [];
            return;
        }
        response.EnsureSuccessStatusCode();
        await Saved.InvokeAsync(expense.SpentOn);
    });

    public void Dispose()
    {
        lifetime.Cancel();
        api.Dispose();
    }
}
