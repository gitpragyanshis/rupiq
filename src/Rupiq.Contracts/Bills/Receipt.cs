namespace Rupiq.Contracts.Bills;

public sealed record Receipt(Guid Id, string FileName, string Stage, string? DocumentType,
    bool Handwritten, string? Merchant, DateOnly? BillDate, long? TotalMinor, string? Category,
    string? Notice, bool Duplicate = false, ReceiptLine[]? Items = null);

public static class BillUpload
{
    public const int MaxBytes = 10 * 1024 * 1024;

    public static readonly IReadOnlyDictionary<string, string> Languages = new Dictionary<string, string>
    {
        ["indic"] = "Auto · Indian languages",
        ["en-IN"] = "English",
        ["hi-IN"] = "Hindi",
        ["bn-IN"] = "Bengali",
        ["gu-IN"] = "Gujarati",
        ["kn-IN"] = "Kannada",
        ["ml-IN"] = "Malayalam",
        ["mr-IN"] = "Marathi",
        ["od-IN"] = "Odia",
        ["pa-IN"] = "Punjabi",
        ["ta-IN"] = "Tamil",
        ["te-IN"] = "Telugu"
    };
}
