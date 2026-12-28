using System.Text.RegularExpressions;

internal sealed record ShoppingLocation(string City, string Alias, string PinCode)
{
    // One deployment serves one delivery area. Load the entire snapshot before serving requests.
    private static ShoppingLocation? current;
    internal static ShoppingLocation Current => current ?? throw new InvalidOperationException("Missing shopping location.");

    internal static void Configure(IConfiguration section)
    {
        if (Interlocked.CompareExchange(ref current, Read(section), null) != null)
        {
            throw new InvalidOperationException("Shopping location already initialized.");
        }
    }

    internal static ShoppingLocation Read(IConfiguration section)
    {
        var city = section["City"]?.Trim() ?? "";
        var alias = section["Alias"]?.Trim() ?? city;
        var pin = section["PinCode"]?.Trim() ?? "";
        if (!Regex.IsMatch(city, @"^[\p{L}\p{M}][\p{L}\p{M} .-]{0,59}$") ||
            !Regex.IsMatch(alias, @"^[\p{L}\p{M}][\p{L}\p{M} .-]{0,59}$") ||
            !Regex.IsMatch(pin, @"^[1-9][0-9]{5}$"))
        {
            throw new InvalidOperationException("Shopping requires a city, optional alias and six-digit Indian PinCode.");
        }
        return new(city, alias, pin);
    }

    internal string Label => $"{City} {PinCode}".TrimEnd();
    internal string CityPattern => $@"\b(?:{Regex.Escape(City)}|{Regex.Escape(Alias)})\b";
    internal string Destination =>
        $@"(?:{CityPattern}[ ,–-]+)?(?:pin(?:\s*code)?\s*[:–-]?\s*)?\b{PinCode}\b";

    internal bool Scoped(string query) =>
        Regex.IsMatch(query, CityPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) &&
        Regex.IsMatch(query, $@"\b{PinCode}\b") && !ConflictingPin(query);

    internal bool ConflictingPin(string text) =>
        Regex.IsMatch(text, $@"\b(?!{PinCode}\b)[1-9][0-9]{{5}}\b");
}
