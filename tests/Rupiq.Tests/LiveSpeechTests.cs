using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Rupiq.AI.Workflows;
using Rupiq.Contracts;
using Xunit;

public class LiveSpeechTests
{
    [Fact]
    public void RealtimeUsesItsOwnOdiaCode()
    {
        var uri = LiveSpeech.RecognitionEndpoint("od-IN");
        Assert.Equal("wss://api.sarvam.ai/speech-to-text-realtime/ws", uri.GetLeftPart(UriPartial.Path));
        Assert.Contains("language_code=or-IN", uri.Query);
        Assert.Contains("model=saaras:v4", uri.Query);
        Assert.Contains("endpointing=manual", uri.Query);
        Assert.Throws<ArgumentException>(() => LiveSpeech.RecognitionEndpoint("auto&model=other"));
        var data = JsonSerializer.Deserialize<JsonElement>("""{"language":"or-IN","text":" ମୋ ଖର୍ଚ୍ଚ "}""");
        Assert.Equal(new Transcript("ମୋ ଖର୍ଚ୍ଚ", "od-IN"), LiveSpeech.Final(data, "auto"));
    }

    [Fact]
    public void RealtimePreservesSaarasLabelBeforeTextDetection()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            text = "Mun ehi masare kete kharchha karichhi?",
            language = "en-IN"
        });
        Assert.Equal("en-IN", LiveSpeech.Final(data, "auto").Language);
        Assert.Equal("ta-IN", LiveSpeech.Final(data, "ta-IN").Language);
    }

    [Fact]
    public async Task PartialUpdatesNeverBecomeFinalQuestions()
    {
        // Unmasked server frames exercise the actual WebSocket reader offline.
        using var frames = new MemoryStream();
        foreach (var value in new[]
        {
            """{"event":"session.begin"}""",
            """{"event":"transcript.partial","text":"my"}""",
            """{"event":"transcript.final","text":"my spending","language":"en-IN"}"""
        })
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            frames.WriteByte(0x81);
            frames.WriteByte((byte)bytes.Length);
            frames.Write(bytes);
        }
        frames.Position = 0;
        using var ws = WebSocket.CreateFromStream(frames, false, null, Timeout.InfiniteTimeSpan);
        var partials = new List<string>();
        var final = await LiveSpeech.Recognize(ws, "auto", text =>
        {
            partials.Add(text);
            return Task.CompletedTask;
        }, default);
        Assert.Equal("my", Assert.Single(partials));
        Assert.Equal("my spending", final.Text);
    }

    private sealed class SpeechProvider : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.sarvam.ai/text-to-speech/stream", request.RequestUri!.AbsoluteUri);
            var body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("rashmita_or_companion", body.GetProperty("speaker").GetString());
            Assert.Equal("bulbul:v4-flash", body.GetProperty("model").GetString());
            Assert.Equal("linear16", body.GetProperty("output_audio_codec").GetString());
            Assert.Equal(16000, body.GetProperty("speech_sample_rate").GetInt32());
            Assert.Equal("od-IN", body.GetProperty("language_code").GetString());
            Assert.Equal("ମୋ ଖର୍ଚ୍ଚ", body.GetProperty("text").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[9000]) };
        }
    }

    [Fact]
    public async Task SpeechStreamsPcmInBoundedFrames()
    {
        using var client = new HttpClient(new SpeechProvider()) { BaseAddress = SarvamBills.Endpoint };
        var lengths = new List<int>();
        await foreach (var pcm in LiveSpeech.Synthesize(client, new("ମୋ ଖର୍ଚ୍ଚ", "od-IN"), default))
        {
            lengths.Add(pcm.Length);
        }
        Assert.Equal(new[] { 8192, 808 }, lengths);
    }
}
