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
        voice.MapPost("/draft", async Task<IResult> (ExpenseCommand command, ExpenseDrafts drafts,
            LanguageService service, RupiqDbContext db, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            if (!service.Enabled || command.Text is not { Length: > 0 and <= 2000 } ||
                command.Pending is not { Length: <= 8 } || command.Pending.Any(x => x == null || !x.IsValid(today)))
            {
                return Results.BadRequest();
            }
            var categories = await db.Categories.Select(x => x.Name).ToArrayAsync(ct);
            try
            {
                return Results.Ok(await drafts.Parse(command, categories, today, ct));
            }
            catch (Exception ex) when (ex is InvalidDataException or KeyNotFoundException or InvalidOperationException or System.Text.Json.JsonException)
            {
                return Results.UnprocessableEntity();
            }
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(32000));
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

    private static async Task<IResult> HandleAsync(ChatRequest question, ConversationFlow flow, Ledger ledger,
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
        try
        {
            var stream = context.Request.Headers.Accept.Contains("application/x-ndjson");
            Guid? searchId = null;
            async Task Write(ChatEvent frame, CancellationToken token)
            {
                var response = context.Response;
                if (!response.HasStarted)
                {
                    response.ContentType = "application/x-ndjson";
                }
                await response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(frame, System.Text.Json.JsonSerializerOptions.Web) + "\n", token);
                await response.Body.FlushAsync(token);
            }
            var result = await flow.Answer(question, receipt, ct,
                (product, listings, at) => searchId = Wishlist.Remember(context, ledger.Id, product, listings, at),
                stream ? (text, token) => Write(new("preview", text), token) : null);
            if (stream)
            {
                await foreach (var chunk in result.Stream.WithCancellation(ct))
                {
                    await Write(new("delta", chunk), ct);
                }
                await Write(new("done", "", result.Language, result.Shopping, result.Prompt, searchId), ct);
                return Results.Empty;
            }
            if (searchId.HasValue)
            {
                context.Response.Headers["X-Rupiq-Search"] = searchId.ToString();
            }
            if (result.Shopping)
            {
                context.Response.Headers["X-Rupiq-Smart-Buy"] = "true";
            }
            if (result.Prompt is { } prompt)
            {
                context.Response.Headers["X-Rupiq-Prompt"] = Convert.ToBase64String(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        prompt.Product,
                        prompt.Limit,
                        prompt.Plan,
                        prompt.Models
                    }));
            }
            context.Response.Headers.ContentLanguage = result.Language;
            return Results.Ok(result.Stream);
        }
        catch (HttpRequestException ex) when (!context.Response.HasStarted && ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            return Results.StatusCode(429);
        }
        catch (Exception ex) when (!context.Response.HasStarted && ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException)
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
