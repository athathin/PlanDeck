using System.Globalization;
using System.Text.RegularExpressions;

namespace PlanDeck.Services;

/// <summary>What Quick add understood: the title left over, and the day and times found in the text.</summary>
internal sealed record Parsed(string Title, DateOnly? Date, TimeOnly? Start, TimeOnly? End);

/// <summary>
/// Finds a day and a time in a line typed into Quick add ("dentist tomorrow 3pm", "pay rent on 1/1", "call mum fri 18:00-18:30")
/// and takes them out of the title. English words; dates as d/m or m/d following the PC's date format.
/// </summary>
internal static partial class QuickParse
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly string[] MonthNames = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private const string TimePart = @"\d{1,2}(?::[0-5]\d)?\s*(?:[ap]\.?m\.?)?";

    [GeneratedRegex(@"\b(?:from\s+|at\s+)?(?<a>" + TimePart + @")\s*(?:-|–|to|until|till)\s*(?<b>" + TimePart + @")(?![\w/.])", Opt)]
    private static partial Regex RangeRx();

    [GeneratedRegex(@"\b(?:at\s+|@\s*)?(?<h>\d{1,2})(?::(?<m>[0-5]\d))?\s*(?<ap>[ap])\.?m\.?(?!\w)", Opt)]
    private static partial Regex AmPmRx();

    [GeneratedRegex(@"(?<![\d/.:])(?:\bat\s+|@\s*)?(?<h>[01]?\d|2[0-3]):(?<m>[0-5]\d)(?![\d:])", Opt)]
    private static partial Regex ClockRx();

    [GeneratedRegex(@"\b(?:at|@)\s*(?<h>[01]?\d|2[0-3])\b(?![/.:]\d)", Opt)]
    private static partial Regex AtHourRx();

    [GeneratedRegex(@"\b(?:at\s+)?(?<w>noon|midday|midnight)\b", Opt)]
    private static partial Regex NoonRx();

    [GeneratedRegex(@"(?<![\d/.])(?:\b(?:on|by|due)\s+)?(?<y>\d{4})-(?<m>\d{1,2})-(?<d>\d{1,2})(?![\d/.])", Opt)]
    private static partial Regex IsoDateRx();

    [GeneratedRegex(@"(?<![\d/.:])(?:\b(?:on|by|due)\s+)?(?:(?<a>\d{1,2})/(?<b>\d{1,2})(?:/(?<y>\d{2}|\d{4}))?|(?<a>\d{1,2})\.(?<b>\d{1,2})\.(?<y>\d{2}|\d{4})|(?<=\b(?:on|by|due)\s+)(?<a>\d{1,2})\.(?<b>\d{1,2}))(?![\d/:])(?!\.\d)", Opt)]
    private static partial Regex NumDateRx();

    [GeneratedRegex(@"\b(?:(?:on|by|due)\s+)?(?<d>\d{1,2})(?:st|nd|rd|th)?\s+(?:of\s+)?(?<mon>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\b(?:\s+(?<y>\d{4}))?", Opt)]
    private static partial Regex DayMonthRx();

    [GeneratedRegex(@"\b(?:on\s+|by\s+|due\s+)?(?<mon>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\s+(?<d>\d{1,2})(?:st|nd|rd|th)?\b(?:,?\s+(?<y>\d{4}))?", Opt)]
    private static partial Regex MonthDayRx();

    [GeneratedRegex(@"\b(?:by\s+|due\s+)?(?<w>day after tomorrow|today|tonight|tomorrow|tmrw|tmr)\b", Opt)]
    private static partial Regex RelativeRx();

    [GeneratedRegex(@"\bin\s+(?<n>\d{1,3}|a|an|one|two|three)\s+(?<u>days?|weeks?|months?)\b", Opt)]
    private static partial Regex InRx();

    [GeneratedRegex(@"\b(?:on\s+|by\s+|due\s+)?(?<next>next\s+|this\s+)?(?<w>mon(?:day)?|tue(?:s(?:day)?)?|wed(?:nesday)?|thu(?:r(?:s(?:day)?)?)?|fri(?:day)?|sat(?:urday)?|sun(?:day)?)\b", Opt)]
    private static partial Regex WeekdayRx();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    /// <summary>Reads <paramref name="text"/> as of <paramref name="now"/>; <paramref name="dayFirst"/>: "3/4" is 3 April (else March 4).</summary>
    public static Parsed Parse(string text, DateTime now, bool? dayFirst = null)
    {
        var dmy = dayFirst ?? !CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern.TrimStart().StartsWith("M", StringComparison.OrdinalIgnoreCase);
        var today = DateOnly.FromDateTime(now);
        DateOnly? date = null;
        TimeOnly? start = null, end = null;
        var s = " " + text + " ";

        // times: a range first, then a single time
        var range = RangeRx().Match(s);
        if (range.Success && Clock(range.Groups["b"].Value, null, true) is { } b
            && (HasMark(range.Groups["a"].Value) || HasMark(range.Groups["b"].Value)))
        {
            // "3-4pm": the first takes the second's am/pm when it has none
            var first = Clock(range.Groups["a"].Value, Meridiem(range.Groups["b"].Value), true);
            if (first is { } f && f > b && Meridiem(range.Groups["a"].Value) is null && f.Hour >= 12) first = f.AddHours(-12);
            if (first is not null)
            {
                start = first;
                end = b;
                s = Cut(s, range);
            }
        }
        if (start is null)
        {
            Match m;
            if ((m = AmPmRx().Match(s)).Success && Hour12(int.Parse(m.Groups["h"].Value), m.Groups["m"].Value, m.Groups["ap"].Value) is { } t1)
            {
                start = t1;
                s = Cut(s, m);
            }
            else if ((m = ClockRx().Match(s)).Success)
            {
                start = new TimeOnly(int.Parse(m.Groups["h"].Value), int.Parse(m.Groups["m"].Value));
                s = Cut(s, m);
            }
            else if ((m = NoonRx().Match(s)).Success)
            {
                start = m.Groups["w"].Value.Equals("midnight", StringComparison.OrdinalIgnoreCase) ? new TimeOnly(0, 0) : new TimeOnly(12, 0);
                s = Cut(s, m);
            }
            else if ((m = AtHourRx().Match(s)).Success)
            {
                // "at 3" means the afternoon; "at 9" the morning
                var h = int.Parse(m.Groups["h"].Value);
                start = new TimeOnly(h is >= 1 and <= 7 ? h + 12 : h, 0);
                s = Cut(s, m);
            }
        }

        // the day
        Match d;
        if ((d = IsoDateRx().Match(s)).Success && Make(int.Parse(d.Groups["y"].Value), int.Parse(d.Groups["m"].Value), int.Parse(d.Groups["d"].Value)) is { } iso)
        {
            date = iso;
            s = Cut(s, d);
        }
        else if ((d = NumDateRx().Match(s)).Success)
        {
            int x = int.Parse(d.Groups["a"].Value), y = int.Parse(d.Groups["b"].Value);
            var (day, month) = dmy ? (x, y) : (y, x);
            if (Dated(day, month, d.Groups["y"].Value, today) is { } nd)
            {
                date = nd;
                s = Cut(s, d);
            }
        }
        if (date is null && ((d = DayMonthRx().Match(s)).Success || (d = MonthDayRx().Match(s)).Success))
        {
            var month = Array.IndexOf(MonthNames, d.Groups["mon"].Value[..3].ToLowerInvariant()) + 1;
            if (Dated(int.Parse(d.Groups["d"].Value), month, d.Groups["y"].Value, today) is { } md)
            {
                date = md;
                s = Cut(s, d);
            }
        }
        if (date is null && (d = RelativeRx().Match(s)).Success)
        {
            var w = d.Groups["w"].Value.ToLowerInvariant();
            date = w switch
            {
                "day after tomorrow" => today.AddDays(2),
                "today" or "tonight" => today,
                _ => today.AddDays(1)
            };
            if (w == "tonight" && start is null) start = new TimeOnly(20, 0);
            s = Cut(s, d);
        }
        if (date is null && (d = InRx().Match(s)).Success)
        {
            var nText = d.Groups["n"].Value.ToLowerInvariant();
            var n = nText switch { "a" or "an" or "one" => 1, "two" => 2, "three" => 3, _ => int.Parse(nText) };
            var u = d.Groups["u"].Value.ToLowerInvariant();
            date = u.StartsWith("day") ? today.AddDays(n) : u.StartsWith("week") ? today.AddDays(7 * n) : today.AddMonths(n);
            s = Cut(s, d);
        }
        if (date is null && (d = WeekdayRx().Match(s)).Success)
        {
            var target = Weekday(d.Groups["w"].Value);
            var ahead = ((int)target - (int)today.DayOfWeek + 7) % 7;
            // "next fri" on a Friday is a week away; otherwise the coming one
            if (ahead == 0 && d.Groups["next"].Value.Trim().Equals("next", StringComparison.OrdinalIgnoreCase)) ahead = 7;
            date = today.AddDays(ahead);
            s = Cut(s, d);
        }

        // a time with no day: today if it's still to come, else tomorrow
        if (date is null && start is { } st) date = st > TimeOnly.FromDateTime(now) ? today : today.AddDays(1);

        var title = Spaces().Replace(s, " ").Trim().Trim(',', ';', '-', '–').Trim();
        return new Parsed(title, date, start, end);
    }

    /// <summary>A time typed into a time box: "15:30", "3pm", "3:30 pm", "1530", "9" (9:00), "noon". Null when it isn't one.</summary>
    public static TimeOnly? Time(string text)
    {
        var t = text.Trim().ToLowerInvariant().Replace('.', ':');
        if (t is "noon" or "midday") return new TimeOnly(12, 0);
        if (t == "midnight") return new TimeOnly(0, 0);
        if (Regex.IsMatch(t, @"^\d{3,4}$"))
        {
            var n = int.Parse(t);
            return n / 100 <= 23 && n % 100 <= 59 ? new TimeOnly(n / 100, n % 100) : null;
        }
        return Clock(t, null, true);
    }

    private static string Cut(string s, Match m) => s[..m.Index] + " " + s[(m.Index + m.Length)..];

    private static bool HasMark(string t) => t.Contains(':') || Meridiem(t) is not null;

    private static string? Meridiem(string t)
    {
        var x = t.ToLowerInvariant().Replace(".", "");
        return x.EndsWith("am") ? "a" : x.EndsWith("pm") ? "p" : null;
    }

    /// <summary>"3", "3:30", "3pm", "15:00" → a time (<paramref name="ap"/> = "a"/"p" when the text has none of its own).</summary>
    private static TimeOnly? Clock(string t, string? ap, bool allowBare)
    {
        var m = Regex.Match(t.Trim(), @"^(?<h>\d{1,2})(?::(?<m>[0-5]\d))?\s*(?<ap>[ap])?\.?m?\.?$", Opt);
        if (!m.Success) return null;
        var mark = m.Groups["ap"].Success ? m.Groups["ap"].Value : ap;
        var h = int.Parse(m.Groups["h"].Value);
        if (mark is not null) return Hour12(h, m.Groups["m"].Value, mark);
        if (!allowBare || h > 23) return null;
        return new TimeOnly(h, m.Groups["m"].Success ? int.Parse(m.Groups["m"].Value) : 0);
    }

    private static TimeOnly? Hour12(int h, string minutes, string ap)
    {
        if (h is < 1 or > 12) return null;
        var pm = ap.StartsWith('p') || ap.StartsWith('P');
        h = h % 12 + (pm ? 12 : 0);
        return new TimeOnly(h, minutes.Length > 0 ? int.Parse(minutes) : 0);
    }

    private static DateOnly? Make(int y, int m, int d) =>
        m is >= 1 and <= 12 && y is >= 1900 and <= 9000 && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? new DateOnly(y, m, d) : null;

    /// <summary>A day and month (and maybe a year); with no year, the next time that day comes (today included).</summary>
    private static DateOnly? Dated(int day, int month, string year, DateOnly today)
    {
        if (year.Length > 0)
        {
            var y = int.Parse(year);
            if (y < 100) y += 2000;
            return Make(y, month, day);
        }
        if (Make(today.Year, month, day) is { } thisYear) return thisYear >= today ? thisYear : Make(today.Year + 1, month, day);
        return Make(today.Year + 1, month, day);
    }

    private static DayOfWeek Weekday(string w) => w[..2].ToLowerInvariant() switch
    {
        "mo" => DayOfWeek.Monday,
        "tu" => DayOfWeek.Tuesday,
        "we" => DayOfWeek.Wednesday,
        "th" => DayOfWeek.Thursday,
        "fr" => DayOfWeek.Friday,
        "sa" => DayOfWeek.Saturday,
        _ => DayOfWeek.Sunday
    };
}
