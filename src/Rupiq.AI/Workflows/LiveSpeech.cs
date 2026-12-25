using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

public static class LiveSpeech
{
    public static Uri RecognitionEndpoint(string language, SarvamSettings? configuration = null)
    {
        if (!ChatLanguages.Valid(language))
        {
            throw new ArgumentException(nameof(language));
        }
        // Realtime Saaras uses or-IN, whereas Translate and Bulbul use od-IN.
        var code = language == "od-IN" ? "or-IN" : language;
        var model = (configuration ?? SarvamSettings.Default).Models.RealtimeSpeechToText;
        return new Uri($"wss://api.sarvam.ai/speech-to-text-realtime/ws?model={model}" +
            $"&language_code={code}&mode=transcribe&encoding=linear16&sample_rate=16000&endpointing=manual");
    }

    public static Transcript Final(JsonElement data, string language)
    {
        var text = data.GetProperty("text").GetString()?.Trim();
        if (text is not { Length: > 0 and <= 2000 })
        {
            throw new InvalidDataException();
        }
        if (language == "auto")
        {
            language = LanguageService.SpeechLanguage(data, "language");
        }
        return new(text, language);
    }

    public static async Task<Transcript> Recognize(WebSocket socket, string language,
        Func<string, Task> partial, CancellationToken ct)
    {
        var buffer = new byte[65536];
        while (true)
        {
            int count = 0;
            ValueWebSocketReceiveResult frame;
            do
            {
                frame = await socket.ReceiveAsync(buffer.AsMemory(count), ct);
                count += frame.Count;
                if (frame.MessageType != WebSocketMessageType.Text || count >= buffer.Length)
                {
                    throw new InvalidDataException();
                }
            } while (!frame.EndOfMessage);

            using var json = JsonDocument.Parse(buffer.AsMemory(0, count));
            var data = json.RootElement;
            switch (data.GetProperty("event").GetString())
            {
                case "transcript.partial":
                    await partial(data.GetProperty("text").GetString() ?? "");
                    break;
                case "transcript.final":
                    return Final(data, language);
                case "error":
                case "session.end":
                    throw new InvalidDataException();
            }
        }
    }

    public static async IAsyncEnumerable<ReadOnlyMemory<byte>> Synthesize(HttpClient client,
        SpeechRequest request, [EnumeratorCancellation] CancellationToken ct, SarvamSettings? configuration = null)
    {
        if (client.BaseAddress != SarvamBills.Endpoint || !request.IsValid())
        {
            throw new ArgumentException(nameof(request));
        }
        var settings = configuration ?? SarvamSettings.Default;
        using var post = new HttpRequestMessage(HttpMethod.Post, "text-to-speech/stream")
        {
            Content = JsonContent.Create(new
            {
                model = settings.Models.TextToSpeech,
                text = request.Text,
                language_code = request.Language,
                speaker = settings.Speaker(request.Language),
                output_audio_codec = "linear16",
                speech_sample_rate = 16000
            })
        };
        using var response = await client.SendAsync(post, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[8192];
        int remaining = 0;
        while (await stream.ReadAsync(buffer.AsMemory(remaining), ct) is > 0 and var read)
        {
            int bytes = remaining + read;
            remaining = bytes % 2;
            if (bytes > 1)
            {
                yield return buffer.AsMemory(0, bytes - remaining);
            }
            if (remaining == 1)
            {
                buffer[0] = buffer[bytes - 1];
            }
        }
        if (remaining != 0)
        {
            throw new InvalidDataException();
        }
    }
}
