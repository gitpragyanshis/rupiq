using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Rupiq.Contracts;
using Rupiq.Core;

namespace Rupiq.AI.Workflows;

public sealed class SarvamBills : IBillIngestionWorkflow
{
    public static Uri Endpoint { get; } = new("https://api.sarvam.ai/");
    private readonly HttpClient http;
    private readonly SarvamSettings settings;
    private readonly ConfidenceThresholds thresholds;

    public SarvamBills(HttpClient http, ConfidenceThresholds thresholds, SarvamSettings? configuration = null)
    {
        if (http.BaseAddress != Endpoint)
        {
            throw new InvalidOperationException("Receipt processing requires the official Sarvam API.");
        }

        this.http = http;
        settings = configuration ?? SarvamSettings.Default;
        this.thresholds = thresholds;
    }

    public bool IsConfigured => http.DefaultRequestHeaders.Contains("api-subscription-key");

    public async Task<string?> CategorizeAsync(string merchant, string? description, CancellationToken ct)
    {
        var request = new
        {
            model = settings.Models.Categorization,
            state = JsonSerializer.Serialize(new
            {
                merchant,
                description
            }),
            questions = new
            {
                spend = RupiqPrompts.SpendQuestion
            }
        };
        using var response = await http.PostAsJsonAsync("v2/systemone", request, ct);
        var answers = (await ReadAsync(response, ct)).GetProperty("answers");
        return ReadCategory(answers, thresholds);
    }

    internal static string? ReadCategory(JsonElement answers, ConfidenceThresholds thresholds)
    {
        var spend = answers.GetProperty("spend");
        var category = spend.GetProperty("choice").GetString();
        if (category is not ("Groceries" or "Dining" or "Shopping" or "Travel" or "Bills"))
        {
            return null;
        }

        return spend.GetProperty("probabilities").GetProperty(category).GetDouble() >= thresholds.PrismCategory ? category : null;
    }

    public async Task<string> StartAsync(Bill bill, byte[] document, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(document);
        file.Headers.ContentType = new(bill.ContentType!);
        form.Add(file, "file", "receipt" + Path.GetExtension(bill.BlobName));
        form.Add(new StringContent(RupiqPrompts.ReceiptSchema), "schema");
        form.Add(new StringContent("json"), "output_format");
        form.Add(new StringContent(bill.Language ?? "indic"), "language");
        form.Add(new StringContent("true"), "auto_orient");
        form.Add(new StringContent(bill.Handwritten ? "advanced" : "basic"), "mode");
        form.Add(new StringContent(RupiqPrompts.ReceiptInstructions), "instructions");
        using var response = await http.PostAsync("doc-ai/v1/job/extract", form, ct);
        var job = (await ReadAsync(response, ct)).GetProperty("job_id").GetString();
        return !string.IsNullOrWhiteSpace(job) ? job : throw new InvalidDataException();
    }

    public async Task<ExtractedBill?> PollAsync(string jobId, CancellationToken ct)
    {
        var path = $"doc-ai/v1/job/{Uri.EscapeDataString(jobId)}";
        using var statusResponse = await http.GetAsync($"{path}/status", ct);
        var status = (await ReadAsync(statusResponse, ct)).GetProperty("status").GetString();
        if (status is "failed" or "rejected" or "cancelled")
        {
            throw new InvalidDataException();
        }

        if (status is not ("completed" or "partially_completed"))
        {
            return null;
        }

        using var response = await http.GetAsync($"{path}/results", ct);
        var result = (await ReadAsync(response, ct)).GetProperty("result");
        string? Field(string name) => result.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() : null;
        var currency = Field("currency")?.ToUpperInvariant();
        long? total = currency == "INR" && result.TryGetProperty("total", out var number) &&
            number.ValueKind == JsonValueKind.Number && number.TryGetDecimal(out var rupees) &&
            Inr.TryToPaise(rupees, out var minor) ? minor : null;
        DateOnly? date = DateOnly.TryParseExact(Field("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsed) && parsed <= DateOnly.FromDateTime(DateTime.Today) ? parsed : null;
        var merchant = Field("merchant");
        if (merchant is not { Length: > 0 and <= 60 } || merchant.Contains('\0'))
        {
            merchant = null;
        }

        var type = Field("document_type")?.ToLowerInvariant();
        if (type is not ("receipt" or "invoice" or "unrelated"))
        {
            type = "unclear";
        }

        var handwritten = result.TryGetProperty("handwritten", out var flag) && flag.ValueKind == JsonValueKind.True;
        var description = Field("description");
        var utr = Field("utr");
        var invoice = Field("invoice_number");
        var reference = utr is { Length: 12 } && utr.All(char.IsAsciiDigit) ? utr :
            invoice is { Length: >= 5 and <= 64 } && invoice.Any(char.IsAsciiDigit) &&
            invoice.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/') ? "invoice:" + invoice.ToUpperInvariant() : null;
        List<ReceiptLine> lines = [];
        if (status == "completed" && result.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() <= 100)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
                    !item.TryGetProperty("amount", out var price) || price.ValueKind != JsonValueKind.Number ||
                    !price.TryGetDecimal(out var value) || !Inr.TryToPaise(value, out var paise))
                {
                    lines.Clear();
                    break;
                }
                lines.Add(new(name.GetString()!.Trim(), paise));
            }
        }
        return new(merchant, date, total, currency,
            status != "completed" || merchant is null || date is null || total is null,
            type, handwritten, description is { Length: <= 300 } ? description : null, reference, ReceiptLine.Validate(lines.ToArray(), total));
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }
}
