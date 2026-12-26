using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rupiq.Contracts;

// The amount is the printed total for the line, never a unit price.
public sealed record ReceiptLine(string Name, long AmountMinor, string? Alias = null)
{
    public static ReceiptLine[] Validate(ReceiptLine[]? lines, long? total)
    {
        if (lines is not { Length: > 0 and <= 100 } || total is null ||
            lines.Any(x => x is null || string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > 100 ||
                x.Name.Any(char.IsControl) || x.Alias is { Length: > 100 } || x.Alias?.Any(char.IsControl) == true ||
                x.AmountMinor is <= 0 or > Inr.MaxExpenseMinor) || lines.Sum(x => x.AmountMinor) != total)
        {
            return [];
        }
        return lines;
    }

    public static ReceiptLine[] Read(JsonElement? metadata, long? total)
    {
        if (metadata is not { ValueKind: JsonValueKind.Object } data || !data.TryGetProperty("items", out var array))
        {
            return [];
        }
        try
        {
            return Validate(array.Deserialize<ReceiptLine[]>(), total);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static JsonElement? Store(JsonElement? metadata, ReceiptLine[]? lines, long? total)
    {
        var valid = Validate(lines, total);
        if (valid.Length == 0)
        {
            return metadata;
        }
        var data = metadata?.Deserialize<JsonObject>() ?? new JsonObject();
        data["items"] = JsonSerializer.SerializeToNode(valid);
        return JsonSerializer.SerializeToElement(data);
    }
}
