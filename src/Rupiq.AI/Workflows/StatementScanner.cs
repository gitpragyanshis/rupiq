using System.Net.Http.Json;
using System.Globalization;
using Rupiq.Contracts;
using System.Text.Json;

namespace Rupiq.AI.Workflows;

// Statements have multiple rows and must never be scanned as single-total invoices.
public sealed class StatementScanner(HttpClient http)
{
    public async Task<string> Start(byte[] pdf, CancellationToken ct)
    {
        if (http.BaseAddress != SarvamBills.Endpoint)
        {
            throw new InvalidOperationException("Unexpected document endpoint.");
        }
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new("application/pdf");
        form.Add(file, "file", "statement.pdf");
        form.Add(new StringContent(RupiqPrompts.StatementSchema), "schema");
        form.Add(new StringContent("json"), "output_format");
        form.Add(new StringContent("en-IN"), "language");
        form.Add(new StringContent("basic"), "mode");
        form.Add(new StringContent(RupiqPrompts.StatementInstructions), "instructions");
        using var response = await http.PostAsync("doc-ai/v1/job/extract", form, ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return result.GetProperty("job_id").GetString() ?? throw new InvalidDataException();
    }

    public async Task<List<Purchase>?> Poll(string job, DateOnly today, CancellationToken ct)
    {
        if (http.BaseAddress != SarvamBills.Endpoint)
        {
            throw new InvalidOperationException("Unexpected document endpoint.");
        }
        var path = $"doc-ai/v1/job/{Uri.EscapeDataString(job)}";
        var status = (await http.GetFromJsonAsync<JsonElement>($"{path}/status", ct)).GetProperty("status").GetString();
        if (status is "failed" or "cancelled" or "partially_completed" or "rejected")
        {
            throw new InvalidDataException();
        }
        if (status != "completed")
        {
            return null;
        }
        var result = (await http.GetFromJsonAsync<JsonElement>($"{path}/results", ct)).GetProperty("result");
        var rows = new List<Purchase>();
        foreach (var row in result.GetProperty("rows").EnumerateArray())
        {
            string Text(string name) => row.GetProperty(name).GetString()?.Trim() ?? throw new InvalidDataException();
            var kind = Text("type");
            if (kind is "Credit" or "Refund" or "Transfer")
            {
                continue;
            }
            var reference = InboxText.NormalizeDigits(Text("utr"));
            if (kind != "Debit" || reference.Length != 12 || !reference.All(char.IsAsciiDigit) || reference.All(c => c == '0') ||
                !DateOnly.TryParseExact(Text("date"), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                !Inr.TryToPaise(row.GetProperty("amount").GetDecimal(), out var amount))
            {
                throw new InvalidDataException();
            }
            // Prism assigns the category after the complete statement passes reconciliation checks.
            var expense = new CreateExpense(Text("description"), "Unknown", amount, date);
            if (!expense.IsValid(today))
            {
                throw new InvalidDataException();
            }
            rows.Add(new(expense, reference));
        }
        return rows;
    }
}
