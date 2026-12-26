using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

public sealed record InboxDecision(string Choice, double Confidence, string? SpendChoice, double? SpendConfidence,
    double DocumentThreshold, double CategoryThreshold)
{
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

    public async Task<InboxDecision> Classify(string subject, string body, CancellationToken ct)
    {
        if (http.BaseAddress != SarvamBills.Endpoint)
        {
            throw new InvalidOperationException("Unexpected inbox classifier endpoint.");
        }
        var request = new
        {
            model = settings.Models.Categorization,
            state = JsonSerializer.Serialize(new
            {
                subject = InboxText.NormalizeDigits(subject),
                body = InboxText.NormalizeDigits(body)
            }, StateOptions),
            questions = new
            {
                document = RupiqPrompts.EmailQuestion,
                spend = RupiqPrompts.SpendQuestion
            }
        };
        using var response = await http.PostAsJsonAsync("v2/systemone", request, ct);
        response.EnsureSuccessStatusCode();
        var answers = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("answers");
        var (choice, confidence) = ReadChoice(answers.GetProperty("document"));
        if (choice is not ("Bill" or "Skip" or "Statement"))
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
        return new(choice, confidence, category, score, thresholds.PrismInbox, thresholds.PrismCategory);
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
