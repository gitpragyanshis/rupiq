using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Xunit;

public class ChatLanguageTests
{
    private sealed class Provider : HttpMessageHandler
    {
        public Queue<HttpResponseMessage> Responses { get; } = new();
        public List<(string Path, string Type, string Body)> Calls { get; } = [];

        public void Add(object body) => Responses.Enqueue(new(HttpStatusCode.OK) { Content = JsonContent.Create(body) });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("api.sarvam.ai", request.RequestUri!.Host);
            var body = request.Content!;
            Calls.Add((request.RequestUri.AbsolutePath, body.Headers.ContentType!.MediaType!, await body.ReadAsStringAsync(ct)));
            return Responses.Dequeue();
        }
    }

    private sealed class Reader : ISpendingReader
    {
        public Task<ExpenseItem[]> ReadAsync(DateOnly from, DateOnly through, CancellationToken ct) =>
            Task.FromResult<ExpenseItem[]>([new(Guid.NewGuid(), "Shop 24", "Dining", 12345, through)]);
    }

    private static HttpClient Client(Provider provider)
    {
        var client = new HttpClient(provider) { BaseAddress = SarvamBills.Endpoint };
        client.DefaultRequestHeaders.Add("api-subscription-key", "offline");
        return client;
    }

    [Fact]
    public void CapabilitiesAreSpecificToEachModel()
    {
        Assert.Equal(23, ChatLanguages.All.Count);
        Assert.Equal("bn-IN en-IN gu-IN hi-IN kn-IN ml-IN mr-IN od-IN pa-IN ta-IN te-IN",
            string.Join(" ", ChatLanguages.All.Keys.Where(ChatLanguages.CanSpeak).Order(StringComparer.Ordinal)));
        Assert.False(new ChatRequest("test", [], Language: "xx").IsValid());
        Assert.False(new SpeechRequest("test", "ur-IN").IsValid());
        Assert.False(new SpeechRequest(new string('a', 2501), "en-IN").IsValid());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TranslationNeverReceivesOrRewritesLedgerFacts(bool failOutput)
    {
        var provider = new Provider();
        provider.Add(new
        {
            language_code = "ur-IN"
        });
        provider.Add(new
        {
            translated_text = "Biggest purchase"
        });
        if (failOutput)
        {
            provider.Responses.Enqueue(new(HttpStatusCode.ServiceUnavailable));
        }
        else
        {
            provider.Add(new
            {
                translated_text = "سب سے بڑی خریداری"
            });
        }

        using var client = Client(provider);
        var tools = new SpendingTools(new Reader(), new(2026, 12, 24), null);
        var result = await new SpendingChat(client).Localized(new("سب سے بڑی خریداری؟", []), tools, default);
        var answer = Assert.Single(await result.Stream.ToListAsync());
        Assert.Equal(failOutput ? "en-IN" : "ur-IN", result.Language);
        Assert.StartsWith(failOutput ? "Translation unavailable" : "سب سے بڑی خریداری", answer);
        Assert.Contains("₹123.45 · Shop 24 · 24 Dec 2026", answer);
        Assert.Equal("/text-lid", provider.Calls[0].Path);
        Assert.Equal(3, provider.Calls.Count);
        foreach (var call in provider.Calls.Skip(1))
        {
            Assert.Equal("/translate", call.Path);
            var json = JsonSerializer.Deserialize<JsonElement>(call.Body);
            Assert.Equal("sarvam-translate:v1", json.GetProperty("model").GetString());
            Assert.DoesNotContain("Shop", call.Body);
            Assert.DoesNotContain("123", call.Body);
        }
        Assert.Contains("Largest purchases", provider.Calls.Last().Body);
    }

    [Fact]
    public async Task LimitedChatCanStillUseOfflineTools()
    {
        var provider = new Provider();
        provider.Responses.Enqueue(new(HttpStatusCode.TooManyRequests));
        using var client = Client(provider);
        var chat = new SpendingChat(client);
        var tools = new SpendingTools(new Reader(), new(2026, 12, 24), null);
        var blocked = await chat.Localized(new("Compare these months", [], Language: "en-IN"), tools, default);
        Assert.Contains("limit reached", Assert.Single(await blocked.Stream.ToListAsync()));
        var local = await chat.Localized(new("Biggest purchase", []), tools, default);
        Assert.Contains("Shop 24", Assert.Single(await local.Stream.ToListAsync()));
        Assert.Single(provider.Calls);
    }

    [Fact]
    public async Task EnglishShortcutsStayOffline()
    {
        var provider = new Provider();
        using var client = Client(provider);
        var result = await new SpendingChat(client).Localized(new("Biggest purchase", []),
            new(new Reader(), new(2026, 12, 24), null), default);
        Assert.Contains("Shop 24", Assert.Single(await result.Stream.ToListAsync()));
        Assert.Empty(provider.Calls);
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("od-IN")]
    public async Task TranscriptionUsesAudioAndOptionalLanguage(string language)
    {
        var provider = new Provider();
        provider.Add(new
        {
            transcript = "ମୋ ଖର୍ଚ୍ଚ",
            language_code = "od-IN"
        });
        using var client = Client(provider);
        using var stream = new MemoryStream([1, 2, 3]);
        var result = await new LanguageService(client).Transcribe(stream, "mp4", language, default);
        Assert.Equal("od-IN", result.Language);
        var call = Assert.Single(provider.Calls);
        Assert.Equal("/speech-to-text", call.Path);
        Assert.Equal("multipart/form-data", call.Type);
        Assert.Contains("audio/mp4", call.Body);
        Assert.Contains("saaras:v4", call.Body);
        Assert.Contains("transcribe", call.Body);
        Assert.Equal(language != "auto", call.Body.Contains("language_code"));
    }

    [Fact]
    public async Task PlaybackOnlySendsRequestedReply()
    {
        var provider = new Provider();
        provider.Add(new
        {
            audios = new[] { "AQID" }
        });
        using var client = Client(provider);
        var service = new LanguageService(client);
        await Assert.ThrowsAsync<ArgumentException>(() => service.Speak(new("test", "as-IN"), default));
        Assert.Equal(new byte[] { 1, 2, 3 }, await service.Speak(new("नमस्ते", "hi-IN"), default));
        var call = Assert.Single(provider.Calls);
        Assert.Equal("/text-to-speech", call.Path);
        var json = JsonSerializer.Deserialize<JsonElement>(call.Body);
        Assert.Equal("sanchita_hi_assistant", json.GetProperty("speaker").GetString());
        Assert.Equal("bulbul:v4-flash", json.GetProperty("model").GetString());
        Assert.Equal("hi-IN", json.GetProperty("language_code").GetString());
        Assert.Equal("नमस्ते", json.GetProperty("text").GetString());
        Assert.Equal("mp3", json.GetProperty("output_audio_codec").GetString());
    }

    [Fact]
    public async Task BothPlaybackPathsHonorTheSameRegionalOverride()
    {
        var settings = new SarvamSettings(overrides: new Dictionary<string, string>
        {
            ["od-IN"] = "niranjan_or_companion"
        });
        var provider = new Provider();
        provider.Add(new
        {
            audios = new[] { "AQID" }
        });
        provider.Responses.Enqueue(new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 2])
        });
        using var client = Client(provider);
        var speech = new SpeechRequest("ମୋ ଖର୍ଚ୍ଚ", "od-IN");
        await new LanguageService(client, settings).Speak(speech, default);
        await LiveSpeech.Synthesize(client, speech, default, settings).ToListAsync();
        Assert.Equal(2, provider.Calls.Count);
        foreach (var call in provider.Calls)
        {
            var body = JsonSerializer.Deserialize<JsonElement>(call.Body);
            Assert.Equal("niranjan_or_companion", body.GetProperty("speaker").GetString());
            Assert.Equal("bulbul:v4-flash", body.GetProperty("model").GetString());
            Assert.Equal("od-IN", body.GetProperty("language_code").GetString());
        }
        Assert.Equal(SarvamSettings.Default.Speaker("hi-IN"), settings.Speaker("hi-IN"));
    }

    [Fact]
    public void SettingsRestrictModelsAndVoiceFormats()
    {
        Assert.Throws<InvalidOperationException>(() => new SarvamSettings(new() { ToolCalling = "clef" }));
        Assert.Throws<InvalidOperationException>(() => new SarvamSettings(new() { TextToSpeech = "another-tts" }));
        Assert.Throws<InvalidOperationException>(() => new SarvamSettings(overrides: new Dictionary<string, string> { ["en-IN"] = "shubh" }));
        Assert.Throws<InvalidOperationException>(() => new SarvamSettings(overrides: new Dictionary<string, string> { ["ur-IN"] = "roopa_hi_companion" }));
        foreach (var code in ChatLanguages.All.Keys.Where(ChatLanguages.CanSpeak))
        {
            Assert.NotEmpty(SarvamSettings.Default.Speaker(code));
        }
    }

    [Fact]
    public async Task ExplicitLegacySettingsChangeOutgoingRequests()
    {
        var settings = new SarvamSettings(new()
        {
            TextToSpeech = "bulbul:v3",
            SpeechToText = "saaras:v3",
            RealtimeSpeechToText = "saaras:v3-realtime"
        });
        var provider = new Provider();
        provider.Add(new
        {
            audios = new[] { "AQID" }
        });
        provider.Add(new
        {
            transcript = "Hello",
            language_code = "en-IN"
        });
        using var client = Client(provider);
        var service = new LanguageService(client, settings);
        await service.Speak(new("Hello", "en-IN"), default);
        using var clip = new MemoryStream([1, 2, 3]);
        await service.Transcribe(clip, "mp4", "en-IN", default);
        Assert.Contains("bulbul:v3", provider.Calls[0].Body);
        Assert.Contains("shubh", provider.Calls[0].Body);
        Assert.Contains("saaras:v3", provider.Calls[1].Body);
        Assert.Contains("model=saaras:v3-realtime", LiveSpeech.RecognitionEndpoint("auto", settings).Query);
    }

    [Fact]
    public async Task SpokenTotalsUseLocalPhrasingAndKeepExactPaiseInEveryVoiceLanguage()
    {
        var provider = new Provider();
        using var client = Client(provider);
        var chat = new SpendingChat(client);
        foreach (var language in ChatLanguages.All.Keys.Where(ChatLanguages.CanSpeak))
        {
            var tools = new SpendingTools(new Reader(), new(2026, 12, 24), null);
            var reply = await chat.Localized(new("How much did I spend this month?", [], Language: language), tools, default);
            var display = Assert.Single(await reply.Stream.ToListAsync());
            var spoken = SpeechRequest.FromReply(display, language);
            Assert.Equal(language, reply.Language);
            Assert.Contains("24 Dec 2026", display);
            Assert.Contains("₹123.45", spoken.Text);
            Assert.DoesNotContain("2026", spoken.Text);
            Assert.DoesNotContain("·", spoken.Text);
            Assert.DoesNotContain("{", spoken.Text);
            if (language == "od-IN")
            {
                Assert.Equal("ଏ ମାସରେ ଏଯାଏଁ ଆପଣଙ୍କର ₹123.45 ଖର୍ଚ୍ଚ ହେଇଛି।", spoken.Text);
            }
        }
        Assert.Empty(provider.Calls);
    }

    [Fact]
    public async Task OdiaQuestionOnlyNeedsInboundTranslationForLocalReport()
    {
        var provider = new Provider();
        provider.Add(new
        {
            translated_text = "Biggest purchase last month"
        });
        using var client = Client(provider);
        var chat = new SpendingChat(client);
        var reply = await chat.Localized(new("ଗତ ମାସରେ ସବୁଠୁ ବଡ଼ ଖର୍ଚ୍ଚ କଣ ଥିଲା?", [], Language: "od-IN"),
            new(new Reader(), new(2026, 12, 24), null), default);
        var text = Assert.Single(await reply.Stream.ToListAsync());
        Assert.Contains("ଗତ ମାସରେ", text);
        Assert.Contains("Shop 24", text);
        Assert.Contains("30 Nov 2026", text);
        Assert.DoesNotContain("Shop 24", Assert.Single(provider.Calls).Body);
    }

    [Theory]
    [InlineData("Mun ehi masare kete kharchha karichhi?", "od-IN")]
    [InlineData("Maine kitna kharch kiya?", "hi-IN")]
    [InlineData("Indha maasam evlo selavu aachu?", "ta-IN")]
    [InlineData("How much did I spend?", "en-IN")]
    public async Task AutoRechecksEnglishSpeechWithSarvamTextDetection(string text, string language)
    {
        var provider = new Provider();
        provider.Add(new
        {
            language_code = language,
            script_code = "Latn"
        });
        using var client = Client(provider);
        var detected = await new LanguageService(client).ResolveTranscript(new(text, "en-IN"), "auto", default);
        Assert.Equal(new Transcript(text, language), detected);
        var call = Assert.Single(provider.Calls);
        Assert.Equal("/text-lid", call.Path);
        Assert.Equal(text, JsonSerializer.Deserialize<JsonElement>(call.Body).GetProperty("input").GetString());
    }

    [Fact]
    public async Task SaarasLanguagesAndManualSelectionsTakePriority()
    {
        var provider = new Provider();
        using var client = Client(provider);
        var service = new LanguageService(client);
        foreach (var code in ChatLanguages.All.Keys)
        {
            var transcript = new Transcript("test", code);
            Assert.Equal(transcript, await service.ResolveTranscript(new("test", "en-IN"), code, default));
            if (code != "en-IN")
            {
                Assert.Equal(transcript, await service.ResolveTranscript(transcript, "auto", default));
            }
        }
        Assert.Empty(provider.Calls);
    }

    [Fact]
    public async Task RecordedChatChecksMissingSpeechLanguageAndKeepsKnownLanguageOnDetectorFailure()
    {
        var provider = new Provider();
        provider.Add(new
        {
            transcript = "Nanna kharchu eshtu?"
        });
        provider.Add(new
        {
            language_code = "kn-IN"
        });
        provider.Responses.Enqueue(new(HttpStatusCode.ServiceUnavailable));
        using var client = Client(provider);
        var service = new LanguageService(client);
        using var stream = new MemoryStream([1, 2, 3]);
        var recorded = await service.Transcribe(stream, "webm", "auto", default);
        Assert.Equal("kn-IN", recorded.Language);
        var fallback = await service.ResolveTranscript(new("My spending", "en-IN"), "auto", default);
        Assert.Equal("en-IN", fallback.Language);
    }
}
