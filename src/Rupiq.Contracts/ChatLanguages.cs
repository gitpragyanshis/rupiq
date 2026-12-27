namespace Rupiq.Contracts;

public sealed record Transcript(string Text, string Language);
public sealed record SpeechRequest(string Text, string Language)
{
    // A financial reply can include a visual date/count footer after the spoken answer.
    private const string DetailSeparator = "\n\n📅 ";
    public static string WithDetails(string answer, string details) => answer + DetailSeparator + details;
    private const string EvidenceSeparator = "\n\n—\n";
    public static string WithEvidence(string summary, string evidence) => summary + EvidenceSeparator + evidence;
    public static SpeechRequest FromReply(string reply, string language)
    {
        var split = reply.LastIndexOf(DetailSeparator, StringComparison.Ordinal);
        if (split < 0)
        {
            split = reply.IndexOf(EvidenceSeparator, StringComparison.Ordinal);
        }
        return new(split < 0 ? reply : reply[..split], language);
    }

    public bool IsValid() => Text is { Length: > 0 and <= 2500 } && !string.IsNullOrWhiteSpace(Text)
        && ChatLanguages.CanSpeak(Language);
}

public static class ChatLanguages
{
    public const int MaxAudioBytes = 2 * 1024 * 1024;
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["as-IN"] = "Assamese",
        ["bn-IN"] = "Bengali",
        ["brx-IN"] = "Bodo",
        ["doi-IN"] = "Dogri",
        ["en-IN"] = "English",
        ["gu-IN"] = "Gujarati",
        ["hi-IN"] = "Hindi",
        ["kn-IN"] = "Kannada",
        ["ks-IN"] = "Kashmiri",
        ["kok-IN"] = "Konkani",
        ["mai-IN"] = "Maithili",
        ["ml-IN"] = "Malayalam",
        ["mni-IN"] = "Manipuri",
        ["mr-IN"] = "Marathi",
        ["ne-IN"] = "Nepali",
        ["od-IN"] = "Odia",
        ["pa-IN"] = "Punjabi",
        ["sa-IN"] = "Sanskrit",
        ["sat-IN"] = "Santali",
        ["sd-IN"] = "Sindhi",
        ["ta-IN"] = "Tamil",
        ["te-IN"] = "Telugu",
        ["ur-IN"] = "Urdu"
    };

    // Shared scripts (e.g. Bengali and Assamese) still need the language model.
    public static string? DominantScriptLanguage(string text)
    {
        var letters = text.Where(char.IsLetter).ToArray();
        var dominant = letters.GroupBy(c => c switch
        {
            >= '\u0A00' and <= '\u0A7F' => "pa-IN",
            >= '\u0A80' and <= '\u0AFF' => "gu-IN",
            >= '\u0B00' and <= '\u0B7F' => "od-IN",
            >= '\u0B80' and <= '\u0BFF' => "ta-IN",
            >= '\u0C00' and <= '\u0C7F' => "te-IN",
            >= '\u0C80' and <= '\u0CFF' => "kn-IN",
            >= '\u0D00' and <= '\u0D7F' => "ml-IN",
            _ => null
        }).FirstOrDefault(g => g.Count() > letters.Length / 2);
        return dominant?.Key;
    }

    // A spoken language identified by Saaras takes precedence over a short Latin-script follow-up.
    public static string VoiceLanguage(string text, string detected, string? previous) =>
        detected is "auto" or "en-IN" ? FollowUpLanguage(text, previous) ?? detected : detected;

    // Short Romanized replies provide little evidence for switching Indian languages.
    public static string? FollowUpLanguage(string text, string? previous)
    {
        if (previous == null || !All.ContainsKey(previous))
        {
            return null;
        }
        if (!text.Any(char.IsLetter))
        {
            return previous;
        }
        if (previous == "en-IN" || text.Any(c => char.IsLetter(c) && !char.IsAsciiLetter(c)))
        {
            return null;
        }
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length <= 8 ? previous : null;
    }

    public static bool Valid(string? code) => code == "auto" || code != null && All.ContainsKey(code);
    public static bool CanSpeak(string code) => code is "bn-IN" or "en-IN" or "gu-IN" or "hi-IN"
        or "kn-IN" or "ml-IN" or "mr-IN" or "od-IN" or "pa-IN" or "ta-IN" or "te-IN";
}
