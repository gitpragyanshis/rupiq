using System.Net.Http.Json;
using System.Text.Json;

namespace Rupiq.AI.Workflows;

public sealed class ClefScreening : IReceiptScreening
{
    private readonly HttpClient http;
    private readonly ConfidenceThresholds thresholds;

    public ClefScreening(HttpClient http, ConfidenceThresholds thresholds)
    {
        if (http.BaseAddress != SarvamBills.Endpoint)
        {
            throw new InvalidOperationException("Clef screening requires the official Sarvam API.");
        }

        this.http = http;
        this.thresholds = thresholds;
    }

    public async Task<ScanDecision> DecideAsync(byte[] document, CancellationToken ct)
    {
        var preview = ReceiptPreview.Create(document);
        var request = new
        {
            model = "clef",
            state = RupiqPrompts.PreScanState,
            images = new[] { "data:image/jpeg;base64," + Convert.ToBase64String(preview.Jpeg) },
            questions = new
            {
                document = RupiqPrompts.PreScanQuestion
            }
        };
        using var response = await http.PostAsJsonAsync("v2/systemone", request, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var answer = result.GetProperty("answers").GetProperty("document");
        var choice = answer.GetProperty("choice").GetString() ?? throw new InvalidDataException();
        var probability = answer.GetProperty("probabilities").GetProperty(choice).GetDouble();
        if (probability is < 0 or > 1)
        {
            throw new InvalidDataException();
        }

        return choice switch
        {
            "bill" when probability >= thresholds.ClefAccept => ScanDecision.Scan,
            // A PDF cover page may hide a valid receipt on a later page.
            "unrelated" when probability >= thresholds.ClefReject && preview.Type != "application/pdf" => ScanDecision.Reject,
            _ => ScanDecision.Review
        };
    }
}
