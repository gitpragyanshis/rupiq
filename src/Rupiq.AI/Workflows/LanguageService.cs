using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

public sealed class LanguageService(HttpClient client, SarvamSettings? configuration = null)
{
    private readonly SarvamSettings settings = configuration ?? SarvamSettings.Default;

    public bool Enabled => client.BaseAddress == SarvamBills.Endpoint && client.DefaultRequestHeaders.Contains("api-subscription-key");

    private async Task<JsonElement> Post(string path, HttpContent body, CancellationToken ct)
    {
        using (body)
        {
            if (!Enabled)
            {
                throw new InvalidOperationException("Language services are disabled.");
            }
            using var response = await client.PostAsync(path, body, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
    }

    private static string Read(JsonElement json, string name) =>
        json.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String &&
        field.GetString()?.Trim() is { Length: > 0 } value ? value : throw new InvalidDataException();

    // Realtime Saaras uses or-IN, while the other Sarvam APIs use od-IN.
    internal static string SpeechLanguage(JsonElement result, string field)
    {
        var code = result.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        return code == "or-IN" ? "od-IN" : code != null && ChatLanguages.All.ContainsKey(code) ? code : "auto";
    }

    public async Task<Transcript> ResolveTranscript(Transcript transcript, string selection, CancellationToken ct)
    {
        if (selection != "auto")
        {
            return transcript with
            {
                Language = selection
            };
        }
        // Preserve Saaras' wider language coverage. English can also mean a Romanized transcript.
        if (transcript.Language is not ("en-IN" or "auto"))
        {
            return transcript;
        }
        try
        {
            return transcript with
            {
                Language = await Detect(transcript.Text, ct)
            };
        }
        catch (Exception ex) when (transcript.Language == "en-IN" && !ct.IsCancellationRequested &&
            ex is HttpRequestException or InvalidDataException or JsonException or TaskCanceledException)
        {
            return transcript;
        }
    }

    public async Task<string> Detect(string question, CancellationToken ct)
    {
        var input = question.Length <= 1000 ? question : question[..(char.IsHighSurrogate(question[999]) ? 999 : 1000)];
        var response = await Post("text-lid", JsonContent.Create(new
        {
            input
        }), ct);
        var code = SpeechLanguage(response, "language_code");
        return code != "auto" ? code : throw new InvalidDataException();
    }

    public static bool SameFigures(string original, string translated)
    {
        static IEnumerable<string> Figures(string value) =>
            System.Text.RegularExpressions.Regex.Matches(InboxText.NormalizeDigits(value), @"[0-9]+(?:[.,][0-9]+)*").Select(m => m.Value);
        return Figures(original).SequenceEqual(Figures(translated));
    }

    public async Task<string> Translate(string input, string source, string target, CancellationToken ct)
    {
        if (input.Length > 2000)
        {
            throw new InvalidDataException();
        }
        var result = await Post("translate", JsonContent.Create(new
        {
            model = settings.Models.Translation,
            input,
            source_language_code = source,
            target_language_code = target,
            mode = "formal"
        }), ct);
        return Read(result, "translated_text");
    }

    public async Task<Transcript> Transcribe(Stream audio, string format, string language, CancellationToken ct)
    {
        using var file = new StreamContent(audio);
        file.Headers.ContentType = new("audio/" + format);
        using var form = new MultipartFormDataContent
        {
            { file, "file", "question." + format },
            { new StringContent(settings.Models.SpeechToText), "model" },
            { new StringContent("transcribe"), "mode" }
        };
        if (language != "auto")
        {
            form.Add(new StringContent(language), "language_code");
        }
        var result = await Post("speech-to-text", form, ct);
        var text = Read(result, "transcript");
        if (text.Length > 2000)
        {
            throw new InvalidDataException();
        }
        return await ResolveTranscript(new(text, SpeechLanguage(result, "language_code")), language, ct);
    }

    public async Task<byte[]> Speak(SpeechRequest request, CancellationToken ct)
    {
        if (!request.IsValid())
        {
            throw new ArgumentException(nameof(request));
        }
        var response = await Post("text-to-speech", JsonContent.Create(new
        {
            model = settings.Models.TextToSpeech,
            text = request.Text,
            language_code = request.Language,
            speaker = settings.Speaker(request.Language),
            output_audio_codec = "mp3"
        }), ct);
        if (!response.TryGetProperty("audios", out var clips) || clips.ValueKind != JsonValueKind.Array ||
            clips.GetArrayLength() != 1 || clips[0].ValueKind != JsonValueKind.String ||
            !clips[0].TryGetBytesFromBase64(out var bytes) || bytes.Length == 0)
        {
            throw new InvalidDataException();
        }
        return bytes;
    }
}
