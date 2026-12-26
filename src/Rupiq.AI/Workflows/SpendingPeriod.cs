using System.Globalization;
using System.Text.RegularExpressions;

namespace Rupiq.AI.Workflows;

internal readonly record struct SpendingPeriod(DateOnly From, DateOnly Through)
{
    public string Start => SpendingTools.Iso(From);
    public string End => SpendingTools.Iso(Through);
    private static readonly string[] Months = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[..12];
    private const string Relative = @"this month|last month|previous month|this year|last year|today|yesterday|this week|last week|(?:past|last) (?:one|two|three|six|seven|twelve|thirty|[0-9]{1,3}) (?:months|days)";
    internal static readonly Regex Suffix = new(
        @"(?:^| )(?:(?:in|for|during|over) )?(?:the )?(" + Relative + "|(?:" + string.Join("|", Months) + @")(?: [0-9]{4})?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static SpendingPeriod? Resolve(string period, DateOnly today, string question, SpendingFilter? prior)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var year = new DateOnly(today.Year, 1, 1);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var token = period.Trim().ToLowerInvariant().Replace('_', ' ');
        switch (token)
        {
            case "":
            case "default":
                return new(month.AddMonths(-1), today);
            case "this month":
                return new(month, today);
            case "previous month":
            case "last month":
                return new(month.AddMonths(-1), month.AddDays(-1));
            case "this year":
                return new(year, today);
            case "last year":
                return new(year.AddYears(-1), year.AddDays(-1));
            case "today":
                return new(today, today);
            case "yesterday":
                return new(today.AddDays(-1), today.AddDays(-1));
            case "last week":
                return new(monday.AddDays(-7), monday.AddDays(-1));
            case "this week":
                return new(monday, today);
            case "same":
                return prior == null ? null : new(prior.From, prior.Through);
        }
        var rolling = Regex.Match(token, @"^(?:past|last) (\w+) (days|months)$");
        if (rolling.Success)
        {
            var n = rolling.Groups[1].Value switch
            {
                "one" => 1,
                "two" => 2,
                "three" => 3,
                "six" => 6,
                "seven" => 7,
                "twelve" => 12,
                "thirty" => 30,
                var count => int.TryParse(count, out var number) ? number : 0
            };
            if (n is < 1 or > 366)
            {
                return null;
            }
            return rolling.Groups[2].Value == "days" ? new(today.AddDays(1 - n), today) : new(month.AddMonths(1 - n), today);
        }
        var since = token.StartsWith("since ", StringComparison.Ordinal);
        var parts = (since ? token[6..] : token).Split(' ');
        var index = Array.FindIndex(Months, m => m.Equals(parts[0], StringComparison.OrdinalIgnoreCase)) + 1;
        var input = InboxText.NormalizeDigits(question);
        if (index > 0 && parts.Length <= 2)
        {
            int y = today.Year - (index > today.Month ? 1 : 0);
            if (parts.Length == 2 && (!int.TryParse(parts[1], out y) || y is < 1 or > 9998 || !input.Contains(parts[1], StringComparison.Ordinal)))
            {
                return null;
            }
            var first = new DateOnly(y, index, 1);
            return first > today ? null : new(first, since || first == month ? today : first.AddMonths(1).AddDays(-1));
        }
        var dates = token.Split("..");
        if (dates.Length is 1 or 2 && dates.All(d => input.Contains(d, StringComparison.Ordinal)) &&
            DateOnly.TryParseExact(dates[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) &&
            DateOnly.TryParseExact(dates[^1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var through) &&
            from <= through && through <= today)
        {
            return new(from, through);
        }
        return null;
    }
}
