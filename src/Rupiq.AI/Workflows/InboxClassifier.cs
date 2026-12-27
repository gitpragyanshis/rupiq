using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

public sealed record InboxDecision(string Choice, double Confidence, string? SpendChoice, double? SpendConfidence,
    double DocumentThreshold, double CategoryThreshold)
{
    public Dictionary<string, string> Fields { get; } = [];
    public string Kind => Confidence >= DocumentThreshold ? Choice : "Review";
    public string? Category => SpendConfidence >= CategoryThreshold && SpendChoice != "Unknown" ? SpendChoice : null;
}

public sealed class InboxClassifier(HttpClient http, SarvamSettings settings, ConfidenceThresholds thresholds)
{
    // Keep Indic scripts readable inside the nested JSON text sent to Prism.
    private static readonly JsonSerializerOptions StateOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public bool Enabled => http.DefaultRequestHeaders.Contains("api-subscription-key");

    public async Task<InboxDecision> Classify(string subject, string body, CancellationToken ct, string sender = "", string? attachment = null)
    {
        if (http.BaseAddress != SarvamBills.Endpoint)
        {
            throw new InvalidOperationException("Unexpected inbox classifier endpoint.");
        }
        var fields = attachment == null ? InboxField.Candidates(sender, body) : [];
        var questions = fields.ToDictionary(pair => pair.Key, pair => pair.Value.Question());
        questions["document"] = RupiqPrompts.EmailQuestion;
        questions["spend"] = RupiqPrompts.SpendQuestion;
        var request = new
        {
            model = settings.Models.Categorization,
            state = JsonSerializer.Serialize(new
            {
                sender,
                attachment,
                subject = InboxText.NormalizeDigits(subject),
                body = InboxText.NormalizeDigits(body)
            }, StateOptions),
            questions
        };
        using var response = await http.PostAsJsonAsync("v2/systemone", request, ct);
        response.EnsureSuccessStatusCode();
        var answers = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("answers");
        var (choice, confidence) = ReadChoice(answers.GetProperty("document"));
        if (choice is not ("Bill" or "Skip" or "Statement" or "Coupon"))
        {
            throw new InvalidDataException();
        }
        string? category = null;
        double? score = null;
        if (answers.TryGetProperty("spend", out var spend) && spend.ValueKind == JsonValueKind.Object)
        {
            (category, score) = ReadChoice(spend);
            if (category is not ("Groceries" or "Dining" or "Shopping" or "Travel" or "Bills" or "Unknown"))
            {
                throw new InvalidDataException();
            }
        }
        var result = new InboxDecision(choice, confidence, category, score, thresholds.PrismInbox, thresholds.PrismCategory);
        foreach (var (name, field) in fields)
        {
            if (answers.TryGetProperty(name, out var answer))
            {
                var (key, probability) = ReadChoice(answer);
                if (probability >= thresholds.PrismInbox && key.StartsWith('v') && int.TryParse(key.AsSpan(1), out var index)
                    && index >= 0 && index < field.Values.Length && key == $"v{index}")
                {
                    result.Fields[name] = field.Values[index];
                }
            }
        }
        return result;
    }

    private static (string Choice, double Score) ReadChoice(JsonElement answer)
    {
        var choice = answer.GetProperty("choice").GetString() ?? throw new InvalidDataException();
        var score = answer.GetProperty("probabilities").GetProperty(choice).GetDouble();
        if (!double.IsFinite(score) || score is < 0 or > 1)
        {
            throw new InvalidDataException();
        }
        return (choice, score);
    }
}
