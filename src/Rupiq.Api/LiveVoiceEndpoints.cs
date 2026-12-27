using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Rupiq.Infrastructure.Data;

internal static class LiveVoiceEndpoints
{
    private sealed record Turn(string Language, ChatTurn[] History, Guid ThreadId = default, Guid? ReceiptId = null);

    public static void MapLiveVoice(this WebApplication app)
    {
        app.Map("/api/chat/voice/turn", async (HttpContext context) =>
        {
            if (!context.WebSockets.IsWebSocketRequest || context.Request.Headers["X-Rupiq-Client"] != "Blazor")
            {
                context.Response.StatusCode = 403;
                return;
            }
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(95));
            try
            {
                await RunTurn(context.RequestServices, socket, timeout.Token);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (socket.State != WebSocketState.Open || timeout.IsCancellationRequested)
                {
                    return;
                }
                var limit = ex is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests };
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("LiveVoice")
                    .LogWarning("Voice turn stopped: {Reason}", ex.GetType().Name);
                await Notify(socket, "error", limit ? "Voice limit reached. Try again later." :
                    "Voice connection interrupted. Try again or use chat.", timeout.Token);
            }
            if (socket.State == WebSocketState.Open)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
            }
        });
    }

    private static Task Notify(WebSocket socket, string type, string text, CancellationToken ct) =>
        socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(new
        {
            type,
            text
        })),
            WebSocketMessageType.Text, true, ct);

    private static async Task<Turn> ReadTurn(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[128 * 1024];
        int length = 0;
        ValueWebSocketReceiveResult frame;
        do
        {
            frame = await socket.ReceiveAsync(buffer.AsMemory(length), ct);
            length += frame.Count;
            if (frame.MessageType != WebSocketMessageType.Text || length >= buffer.Length)
            {
                throw new InvalidDataException();
            }
        } while (!frame.EndOfMessage);
        var turn = JsonSerializer.Deserialize<Turn>(buffer.AsSpan(0, length), JsonSerializerOptions.Web);
        if (turn == null || !new ChatRequest("voice", turn.History, Language: turn.Language).IsValid())
        {
            throw new InvalidDataException();
        }
        return turn;
    }

    private static async Task RunTurn(IServiceProvider services, WebSocket socket, CancellationToken ct)
    {
        var turn = await ReadTurn(socket, ct);
        using var client = services.GetRequiredService<IHttpClientFactory>().CreateClient("Sarvam");
        if (!client.DefaultRequestHeaders.TryGetValues("api-subscription-key", out var keys))
        {
            await Notify(socket, "error", "Voice is unavailable. You can still use chat.", ct);
            return;
        }
        var transcript = await Transcribe(socket, keys.Single(), turn.Language, services.GetRequiredService<SarvamSettings>(), ct);
        await Notify(socket, "question", transcript.Text, ct);

        // The browser closes this one-turn connection on barge-in, mute or hangup.
        using var processing = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var watch = WatchDisconnect(socket, processing);
        try
        {
            await Answer(services, socket, client, turn, transcript, processing.Token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !processing.IsCancellationRequested)
        {
            var limited = ex is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests };
            await Notify(socket, "error", limited ? "Voice limit reached. Try again later." :
                "Could not complete the reply. Try again or use chat.", ct);
        }
        finally
        {
            processing.CancelAfter(TimeSpan.FromSeconds(3));
            if (!processing.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", ct);
            }
            await watch;
        }
    }

    private static async Task WatchDisconnect(WebSocket socket, CancellationTokenSource processing)
    {
        try
        {
            await socket.ReceiveAsync(new byte[1].AsMemory(), processing.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // Closing the transport cancels any pending model or speech request.
        }
        finally
        {
            processing.Cancel();
        }
    }

    private static async Task Answer(IServiceProvider services, WebSocket socket, HttpClient client,
        Turn turn, Transcript transcript, CancellationToken ct)
    {
        transcript = await services.GetRequiredService<LanguageService>().ResolveTranscript(transcript, turn.Language, ct);
        var db = services.GetRequiredService<RupiqDbContext>();
        var ledger = services.GetRequiredService<Ledger>();
        var (receipt, error) = await ChatEndpoints.SelectedReceipt(db, ledger.Id, turn.ReceiptId, ct);
        if (error != null)
        {
            await Notify(socket, "error", "The selected receipt is unavailable. Reopen chat to refresh it.", ct);
            return;
        }
        var memory = services.GetRequiredService<ConversationStore>().Get(ledger.Id, turn.ThreadId);
        var language = turn.Language == "auto"
            ? ChatLanguages.VoiceLanguage(transcript.Text, transcript.Language, memory.LastLanguage)
            : turn.Language;
        var result = await services.GetRequiredService<ConversationFlow>().Answer(
            new(transcript.Text, turn.History, turn.ReceiptId, language, turn.ThreadId), receipt, ct,
            preview: (text, token) => Notify(socket, "preview", text, token));
        if (result.Shopping)
        {
            await Notify(socket, "shopping", JsonSerializer.Serialize(result.Prompt, JsonSerializerOptions.Web), ct);
        }
        var answer = new StringBuilder();
        await foreach (var chunk in result.Stream.WithCancellation(ct))
        {
            answer.Append(chunk);
            await Notify(socket, "answer", chunk, ct);
        }
        // Commit the transcript before playback so interrupting audio keeps the completed answer.
        await Notify(socket, "completed", result.Language, ct);
        var speech = SpeechRequest.FromReply(answer.ToString(), result.Language);
        if (result.Prompt is { Models.Length: > 0 } choices)
        {
            var options = choices.Models.Select((model, i) => $"{i + 1}. {model}");
            speech = speech with
            {
                Text = speech.Text + " " + string.Join(". ", options)
            };
        }
        if (!speech.IsValid())
        {
            await Notify(socket, "written", "Written reply only. See transcript.", ct);
            return;
        }
        await foreach (var audio in LiveSpeech.Synthesize(client, speech, ct, services.GetRequiredService<SarvamSettings>()))
        {
            await socket.SendAsync(audio, WebSocketMessageType.Binary, true, ct);
        }
        await Notify(socket, "done", "", ct);
    }

    private static async Task<Transcript> Transcribe(WebSocket browser, string key, string language, SarvamSettings settings, CancellationToken ct)
    {
        using var recognizer = new ClientWebSocket();
        recognizer.Options.SetRequestHeader("api-subscription-key", key);
        using var recording = CancellationTokenSource.CreateLinkedTokenSource(ct);
        recording.CancelAfter(TimeSpan.FromSeconds(42));
        var token = recording.Token;
        await recognizer.ConnectAsync(LiveSpeech.RecognitionEndpoint(language, settings), token);
        await NotifyProvider("speech_start");
        var result = LiveSpeech.Recognize(recognizer, language,
            text => Notify(browser, "partial", text, token), token);
        try
        {
            // One reservation allows up to 28 seconds of 16 kHz mono PCM.
            var buffer = new byte[8192];
            int remaining = 28 * 16000 * 2;
            while (true)
            {
                int count = 0;
                ValueWebSocketReceiveResult frame;
                do
                {
                    frame = await browser.ReceiveAsync(buffer.AsMemory(count), token);
                    count += frame.Count;
                    if (frame.MessageType == WebSocketMessageType.Close || count >= buffer.Length)
                    {
                        throw new InvalidDataException();
                    }
                } while (!frame.EndOfMessage);
                if (frame.MessageType == WebSocketMessageType.Text && buffer.AsSpan(0, count).SequenceEqual("end"u8))
                {
                    break;
                }
                if (frame.MessageType != WebSocketMessageType.Binary || count == 0 || count > remaining || count % 2 != 0)
                {
                    throw new InvalidDataException();
                }
                remaining -= count;
                await recognizer.SendAsync(buffer.AsMemory(0, count), WebSocketMessageType.Binary, true, token);
            }
            await NotifyProvider("speech_end");
            var transcript = await result;
            await NotifyProvider("end");
            return transcript;
        }
        finally
        {
            recording.Cancel();
            if (!result.IsCompletedSuccessfully)
            {
                await ((Task)result).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }

        Task NotifyProvider(string name) => recognizer.SendAsync(
            new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(new
            {
                @event = name
            })),
            WebSocketMessageType.Text, true, token);
    }
}
