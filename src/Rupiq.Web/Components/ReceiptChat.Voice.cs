using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Rupiq.Contracts;

namespace Rupiq.Web.Components;

public partial class ReceiptChat
{
    private bool voiceEnabled, recording;
    private string chatLanguage = "auto", voiceStatus = "", replyLanguage = "en-IN";
    private string? detectedLanguage;
    private ChatTurn? playing;
    private ElementReference player, playbackHint;

    private async Task SetLanguage()
    {
        detectedLanguage = null;
        await JS.InvokeVoidAsync("rupiqVoice.remember", chatLanguage);
    }

    private Task RecordVoice() => Run(async () =>
    {
        playing = null;
        voiceStatus = "Waiting for microphone…";
        try
        {
            var type = await JS.InvokeAsync<string>("rupiqVoice.start", lifetime.Token, root);
            recording = true;
            voiceStatus = "Listening · stops after 28 seconds";
            StateHasChanged();
            var ready = await JS.InvokeAsync<bool>("rupiqVoice.read", lifetime.Token, root);
            recording = false;
            if (!ready)
            {
                return;
            }
            voiceStatus = "Transcribing…";
            StateHasChanged();
            await using var audio = await JS.InvokeAsync<IJSStreamReference>("rupiqVoice.takeAudio", lifetime.Token, root);
            await using var stream = await audio.OpenReadStreamAsync(ChatLanguages.MaxAudioBytes, lifetime.Token);
            using var body = new StreamContent(stream);
            body.Headers.ContentType = new(type);
            body.Headers.ContentLength = audio.Length;
            using var response = await api.PostAsync($"api/chat/voice/transcribe?language={chatLanguage}", body, lifetime.Token);
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<Transcript>(lifetime.Token);
            if (result == null || (draft + " " + result.Text).Trim().Length > 2000)
            {
                error = "Try a shorter recording or shorten your draft.";
                return;
            }
            draft = (draft + " " + result.Text).Trim();
            detectedLanguage = result.Language;
        }
        catch (JSException)
        {
            error = "Microphone unavailable. Use HTTPS or localhost and allow microphone access, or type instead.";
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            error = "AI usage limit reached. Try later or use basic English spending questions.";
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            error = "Couldn’t transcribe that clip. Try again or type your question.";
        }
        finally
        {
            recording = false;
            voiceStatus = "";
        }
    });

    private Task StopVoice(bool discard) => JS.InvokeVoidAsync("rupiqVoice.stop", root, discard).AsTask();

    private Task Listen(ChatTurn turn) => Run(async () =>
    {
        playing = turn;
        voiceStatus = "Preparing audio…";
        StateHasChanged();
        try
        {
            using var response = await api.PostAsJsonAsync("api/chat/voice/speak", new SpeechRequest(turn.Answer, turn.Language), lifetime.Token);
            response.EnsureSuccessStatusCode();
            using var audio = new DotNetStreamReference(await response.Content.ReadAsStreamAsync(lifetime.Token));
            await JS.InvokeVoidAsync("rupiqVoice.play", lifetime.Token, player, audio, playbackHint);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            playing = null;
            error = "Audio limit reached. You can still read the reply.";
        }
        catch (Exception ex) when (ex is JSException or IOException or HttpRequestException or OperationCanceledException)
        {
            playing = null;
            error = "Audio unavailable. You can still read the reply.";
        }
        finally
        {
            voiceStatus = "";
        }
    });
}
