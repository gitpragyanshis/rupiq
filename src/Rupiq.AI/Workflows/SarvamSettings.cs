using System.Text.RegularExpressions;

namespace Rupiq.AI.Workflows;

public sealed record SarvamModels
{
    public string SpeechToText { get; init; } = "saaras:v4";
    public string RealtimeSpeechToText { get; init; } = "saaras:v4";
    public string TextToSpeech { get; init; } = "bulbul:v4-flash";
    public string ToolCalling { get; init; } = "sarvam-105b";
    public string Conversation { get; init; } = "sarvam-105b-conversations";
    public string Translation { get; init; } = "sarvam-translate:v1";
    public string Categorization { get; init; } = "sarvam-prism";

    internal void Validate()
    {
        Check(nameof(SpeechToText), SpeechToText, "saaras:v4", "saaras:v3");
        Check(nameof(RealtimeSpeechToText), RealtimeSpeechToText, "saaras:v4", "saaras:v3-realtime");
        Check(nameof(TextToSpeech), TextToSpeech, "bulbul:v4-flash", "bulbul:v3");
        Check(nameof(ToolCalling), ToolCalling, "sarvam-105b", "sarvam-105b-conversations");
        Check(nameof(Conversation), Conversation, "sarvam-105b-conversations", "sarvam-105b");
        Check(nameof(Translation), Translation, "sarvam-translate:v1");
        Check(nameof(Categorization), Categorization, "sarvam-prism");
    }

    private static void Check(string name, string value, params string[] allowed)
    {
        if (!allowed.Contains(value, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"Sarvam:Models:{name} must be one of {string.Join(", ", allowed)}.");
        }
    }
}

public sealed class SarvamSettings
{
    private static readonly Dictionary<string, string> FlashVoices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bn-IN"] = "roopa_bn_conversational",
        ["en-IN"] = "sanchita_en_companion",
        ["gu-IN"] = "pooja_gu_conversational",
        ["hi-IN"] = "sanchita_hi_assistant",
        ["kn-IN"] = "chaitra_kn_conversation",
        ["ml-IN"] = "anagha_ml_companion",
        ["mr-IN"] = "ishita_mr_conversational",
        ["od-IN"] = "rashmita_or_companion",
        ["pa-IN"] = "anand_pa_conversation",
        ["ta-IN"] = "nila_ta_customer",
        ["te-IN"] = "sravani_te_companion"
    };

    public static SarvamSettings Default { get; } = new();
    public SarvamModels Models
    {
        get;
    }
    private readonly Dictionary<string, string> voices = new(StringComparer.OrdinalIgnoreCase);

    public SarvamSettings(SarvamModels? models = null, IDictionary<string, string>? overrides = null)
    {
        Models = models ?? new();
        Models.Validate();
        var flash = Models.TextToSpeech == "bulbul:v4-flash";
        foreach (var (code, speaker) in FlashVoices)
        {
            voices[code] = flash ? speaker : "shubh";
        }
        if (overrides == null)
        {
            return;
        }
        foreach (var (code, speaker) in overrides)
        {
            var pattern = flash ? @"\A[a-z0-9]+_[a-z]{2,4}_[a-z0-9_]+\z" : @"\A[a-z]+\z";
            if (!voices.ContainsKey(code) || speaker is not { Length: > 0 and <= 100 } || !Regex.IsMatch(speaker, pattern))
            {
                throw new InvalidOperationException($"Check Sarvam:Voices:{code} and its compatibility with {Models.TextToSpeech}.");
            }
            voices[code] = speaker;
        }
    }

    public string Speaker(string language) => voices[language];
}
