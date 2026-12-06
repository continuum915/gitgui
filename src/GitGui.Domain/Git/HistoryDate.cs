using System.Globalization;
using System.Text.RegularExpressions;

namespace GitGui.Domain.Git;

/// <summary>
/// The dates History's <c>since:</c> and <c>until:</c> understand. Git reads almost any text as some date (even "garbage" as
/// now), so the app reads them itself and hands Git an exact day: <c>2026-11-01</c>, <c>today</c>, <c>yesterday</c>, a weekday
/// (the most recent one, today included), <c>3 days ago</c> (days, weeks, months, years) and <c>last week</c> (month, year).
/// </summary>
public static partial class HistoryDate
{
    /// <summary>What to type, for the message when a date is not understood.</summary>
    public const string Forms = "2026-11-01, today, yesterday, monday, 3 days ago or last week";

    public static bool TryParse(string text, DateOnly today, out DateOnly date)
    {
        var value = text.Trim().ToLowerInvariant();
        date = default;
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        if (Ago().Match(value) is { Success: true } ago)
        {
            return Back(today, int.Parse(ago.Groups[1].Value, CultureInfo.InvariantCulture), ago.Groups[2].Value, out date);
        }

        if (value.StartsWith("last ", StringComparison.Ordinal))
        {
            return Back(today, 1, value[5..], out date);
        }

        if (Enum.TryParse<DayOfWeek>(value, ignoreCase: true, out var day) && !int.TryParse(value, out _))
        {
            date = today.AddDays(-(((int)today.DayOfWeek - (int)day + 7) % 7));
            return true;
        }

        return Named(value, today, out date);
    }

    private static bool Named(string value, DateOnly today, out DateOnly date)
    {
        date = value switch
        {
            "today" => today,
            "yesterday" => today.AddDays(-1),
            _ => default
        };
        return date != default;
    }

    private static bool Back(DateOnly today, int count, string unit, out DateOnly date)
    {
        date = unit.TrimEnd('s') switch
        {
            "day" => today.AddDays(-count),
            "week" => today.AddDays(-7 * count),
            "month" => today.AddMonths(-count),
            "year" => today.AddYears(-count),
            _ => default
        };
        return date != default;
    }

    [GeneratedRegex(@"^(\d{1,4})\s+([a-z]+)\s+ago$")]
    private static partial Regex Ago();
}
