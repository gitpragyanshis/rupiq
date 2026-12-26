using Microsoft.EntityFrameworkCore;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Core.Bills;
using Rupiq.Infrastructure.Data;

internal static class ChatEndpoints
{
    public static void MapChat(this WebApplication app)
    {
        var voice = app.MapGroup("/api/chat/voice").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            if (http.Request.Headers["X-Rupiq-Client"] != "Blazor")
            {
                return Results.BadRequest();
            }
            try
            {
                return await next(context);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                return Results.StatusCode(429);
            }
            catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
            {
                return Results.StatusCode(502);
            }
        });
        voice.MapGet("/enabled", (LanguageService service) => service.Enabled);
        voice.MapPost("/transcribe", Transcribe)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(ChatLanguages.MaxAudioBytes));
        voice.MapPost("/speak", Speak)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(32000));

        app.MapPost("/api/chat", HandleAsync)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(300000));
    }

    private static async Task<IResult> Transcribe(HttpRequest request, LanguageService service, string language, CancellationToken ct)
    {
        var format = request.ContentType switch
        {
            "audio/webm" => "webm",
            "audio/mp4" => "mp4",
            "audio/ogg" => "ogg",
            _ => null
        };
        if (format == null || !ChatLanguages.Valid(language) || request.ContentLength is not (> 0 and <= ChatLanguages.MaxAudioBytes))
        {
            return Results.BadRequest();
        }
        if (!service.Enabled)
        {
            return Results.StatusCode(503);
        }
        using var audio = new MemoryStream();
        await request.Body.CopyToAsync(audio, ct);
        audio.Position = 0;
        return Results.Ok(await service.Transcribe(audio, format, language, ct));
    }

    private static async Task<IResult> Speak(SpeechRequest request, LanguageService service, CancellationToken ct)
    {
        if (!request.IsValid())
        {
            return Results.BadRequest();
        }
        if (!service.Enabled)
        {
            return Results.StatusCode(503);
        }
        return Results.File(await service.Speak(SpeechRequest.FromReply(request.Text, request.Language), ct), "audio/mpeg");
    }

    private static async Task<IResult> HandleAsync(ChatRequest question, SpendingChat chat, Ledger ledger,
        RupiqDbContext db, HttpContext context, CancellationToken ct)
    {
        if (context.Request.Headers["X-Rupiq-Client"] != "Blazor" || !question.IsValid())
        {
            return Results.BadRequest();
        }

        context.Response.Headers.CacheControl = "no-store";
        var (receipt, error) = await SelectedReceipt(db, ledger.Id, question.ReceiptId, ct);
        if (error != null)
        {
            return error;
        }
        var tools = new SpendingTools(new LedgerReader(db, ledger.Id), DateOnly.FromDateTime(DateTime.Today), receipt, context.RequestServices.GetRequiredService<ConversationStore>().Get(ledger.Id, question.ThreadId));
        try
        {
            var result = await chat.Localized(question, tools, ct);
            context.Response.Headers.ContentLanguage = result.Language;
            return Results.Ok(result.Stream);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            return Results.StatusCode(429);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException)
        {
            return Results.StatusCode(502);
        }
    }

    internal static async Task<(ReceiptFacts? Receipt, IResult? Error)> SelectedReceipt(
        RupiqDbContext db, Guid userId, Guid? id, CancellationToken ct)
    {
        if (id is null)
        {
            return (null, null);
        }
        var bill = await db.Bills.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId && x.Id == id, ct);
        if (bill is null)
        {
            return (null, Results.NotFound());
        }
        if (bill.Stage is not (BillStage.Completed or BillStage.AwaitingConfirmation))
        {
            return (null, Results.Conflict());
        }
        return (new ReceiptFacts(bill.Merchant, bill.BillDate, bill.TotalMinor, bill.Category,
            bill.Stage == BillStage.Completed, ReceiptLine.Read(bill.Metadata, bill.TotalMinor)), null);
    }

    internal sealed class LedgerReader(RupiqDbContext db, Guid userId) : ISpendingReader
    {
        public Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct) =>
            db.Expenses.AsNoTracking()
                .Where(e => e.UserId == userId && e.SpentOn >= from && e.SpentOn <= through)
                .Join(db.Categories, e => e.CategoryId, c => c.Id,
                    (e, c) => new ExpenseItem(e.Id, e.Merchant, c.Name, e.AmountMinor, e.SpentOn, ReceiptLine.Read(e.Metadata, e.AmountMinor)))
                .ToArrayAsync(ct);
    }
}
