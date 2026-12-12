using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PlanDeck.Services;

/// <summary>What an import did.</summary>
internal sealed record ImportResult(int Added, int Updated, int Skipped, int Simplified);

/// <summary>
/// Reads calendar files (.ics, the standard Google Calendar exports, also a Google .zip of several), into events. Repeats keep
/// what PlanDeck can follow (daily/weekly/monthly/yearly, interval, weekdays, nth weekday, until, count, skipped and moved
/// repeats); rarer rules keep their first time only and are counted as "simplified".
/// </summary>
internal static class Ics
{
    /// <summary>Reads a .ics or a .zip of .ics files. Each file's events get one color (in turn).</summary>
    public static List<CalEvent> ReadFile(string path, out int simplified)
    {
        simplified = 0;
        var events = new List<CalEvent>();
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            var i = 0;
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".ics", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.FullName))
            {
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                events.AddRange(Parse(reader.ReadToEnd(), Palette.Names[(i++ + 1) % Palette.Names.Length], out var s));
                simplified += s;
            }
            return events;
        }
        var list = Parse(File.ReadAllText(path, Encoding.UTF8), "Blue", out simplified);
        return list;
    }

    /// <summary>The events in a calendar file's text.</summary>
    public static List<CalEvent> Parse(string text, string color, out int simplified)
    {
        simplified = 0;
        var events = new List<CalEvent>();
        CalEvent? e = null;
        bool inAlarm = false, cancelled = false, hasEnd = false;
        TimeSpan? duration = null;
        foreach (var line in Unfold(text))
        {
            var (name, prms, value) = Split(line);
            if (name == "BEGIN" && value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                e = new CalEvent { Color = color };
                inAlarm = cancelled = hasEnd = false;
                duration = null;
                continue;
            }
            if (e is null) continue;
            if (name == "BEGIN" && value.Equals("VALARM", StringComparison.OrdinalIgnoreCase)) { inAlarm = true; continue; }
            if (name == "END" && value.Equals("VALARM", StringComparison.OrdinalIgnoreCase)) { inAlarm = false; continue; }
            if (name == "END" && value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (!hasEnd) e.End = duration is { } d ? e.Start + d : e.AllDay ? e.Start.AddDays(1) : e.Start;
                if (e.End < e.Start) e.End = e.Start;
                if (e.Title.Length == 0) e.Title = "(No title)";
                if (cancelled && e.ReplacesStart is null) { e = null; continue; }
                if (cancelled) e.Title = "\u0000cancelled";   // a cancelled repeat: only skips the time in the series
                events.Add(e);
                e = null;
                continue;
            }
            if (inAlarm)
            {
                // the first alarm that counts back from the start: "-PT10M", "-P1D", "-PT15H" (all-day: 9:00 the day before)
                if (name == "TRIGGER" && e.RemindMinutes is null && !prms.ContainsKey("VALUE") && Duration(value) is { } t && t <= TimeSpan.Zero)
                    e.RemindMinutes = (int)Math.Round(-t.TotalMinutes);
                continue;
            }
            switch (name)
            {
                case "SUMMARY": e.Title = Unescape(value).Trim(); break;
                case "DESCRIPTION": e.Notes = Unescape(value).Trim(); break;
                case "LOCATION": e.Location = Unescape(value).Trim(); break;
                case "UID": e.Uid = value.Trim(); break;
                case "STATUS": cancelled = value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "DTSTART":
                    if (Time(value, prms) is { } start)
                    {
                        e.Start = start.Time;
                        e.AllDay = start.DateOnly;
                    }
                    break;
                case "DTEND":
                    if (Time(value, prms) is { } end)
                    {
                        e.End = end.Time;
                        hasEnd = true;
                    }
                    break;
                case "DURATION": duration = Duration(value); break;
                case "RRULE":
                    e.Repeat = Rule(value, e.Start, out var exact);
                    if (!exact) simplified++;
                    break;
                case "EXDATE":
                    foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        if (Time(part, prms) is { } ex) e.Skip.Add(ex.Time);
                    break;
                case "RECURRENCE-ID":
                    if (Time(value, prms) is { } rid) e.ReplacesStart = rid.Time;
                    break;
            }
        }

        // a moved or cancelled repeat skips the time in its series (the moved one stays an event of its own)
        foreach (var moved in events.Where(x => x.ReplacesStart is not null).ToList())
        {
            if (events.FirstOrDefault(x => x.Uid == moved.Uid && x.ReplacesStart is null) is { } series && !series.Skip.Contains(moved.ReplacesStart!.Value))
                series.Skip.Add(moved.ReplacesStart.Value);
            if (moved.Title == "\u0000cancelled") events.Remove(moved);
        }
        // an all-day series' skipped days: the same midnight as its starts
        foreach (var x in events.Where(x => x.AllDay)) x.Skip = x.Skip.Select(s => s.Date).Distinct().ToList();
        return events;
    }

    /// <summary>
    /// Puts imported events into the plan: one already there with the same calendar id (and the same moved time) is updated
    /// (keeping its color), the rest are added.
    /// </summary>
    public static ImportResult Apply(PlanData data, List<CalEvent> imported, int simplified)
    {
        int added = 0, updated = 0, skipped = 0;
        var byKey = data.Events.Where(x => x.Uid is not null).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var e in imported)
        {
            if (e.Start == default) { skipped++; continue; }
            if (e.Uid is not null && byKey.TryGetValue(Key(e), out var old))
            {
                e.Id = old.Id;
                e.Color = old.Color;
                data.Events[data.Events.IndexOf(old)] = e;
                byKey[Key(e)] = e;
                updated++;
            }
            else
            {
                data.Events.Add(e);
                if (e.Uid is not null) byKey[Key(e)] = e;
                added++;
            }
        }
        return new ImportResult(added, updated, skipped, simplified);

        static string Key(CalEvent x) => x.Uid + "|" + x.ReplacesStart?.ToString("O");
    }

    // ---------- the file's pieces ----------

    /// <summary>Lines joined back where the file folded them (a line starting with a space or tab continues the one before).</summary>
    internal static IEnumerable<string> Unfold(string text)
    {
        var current = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t'))
            {
                current.Append(raw, 1, raw.Length - 1);
                continue;
            }
            if (current.Length > 0) yield return current.ToString();
            current.Clear().Append(raw);
        }
        if (current.Length > 0) yield return current.ToString();
    }

    /// <summary>"DTSTART;TZID=Europe/Athens:20261210T090000" → name, parameters, value. Quoted parameter values may hold ':' and ';'.</summary>
    internal static (string Name, Dictionary<string, string> Params, string Value) Split(string line)
    {
        var prms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        var quoted = false;
        var colon = -1;
        for (; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) { colon = i; break; }
        }
        if (colon < 0) return (line.ToUpperInvariant(), prms, "");
        var head = line[..colon];
        var parts = new List<string>();
        var sb = new StringBuilder();
        quoted = false;
        foreach (var c in head)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (c == ';' && !quoted) { parts.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(c);
        }
        parts.Add(sb.ToString());
        foreach (var p in parts.Skip(1))
        {
            var eq = p.IndexOf('=');
            if (eq > 0) prms[p[..eq]] = p[(eq + 1)..];
        }
        return (parts[0].ToUpperInvariant(), prms, line[(colon + 1)..]);
    }

    internal static string Unescape(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                var n = s[++i];
                sb.Append(n is 'n' or 'N' ? '\n' : n);
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    /// <summary>
    /// A date or date-time in local time: "20261210" (a day), "20261210T090000Z" (UTC), with TZID (that zone, IANA or Windows
    /// names), or floating (taken as local).
    /// </summary>
    internal static (DateTime Time, bool DateOnly)? Time(string value, Dictionary<string, string> prms)
    {
        value = value.Trim();
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return (day, true);
        var utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            return null;
        if (utc) return (DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime(), false);
        if (prms.TryGetValue("TZID", out var tzid) && Zone(tzid) is { } zone && zone.Id != TimeZoneInfo.Local.Id)
        {
            try { return (TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), zone, TimeZoneInfo.Local), false); }
            catch (ArgumentException) { }
        }
        return (DateTime.SpecifyKind(t, DateTimeKind.Unspecified), false);
    }

    private static TimeZoneInfo? Zone(string id)
    {
        id = id.Trim('"', '/');
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch { }
        try
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windows)) return TimeZoneInfo.FindSystemTimeZoneById(windows);
        }
        catch { }
        return null;
    }

    /// <summary>"-PT10M", "P1D", "PT1H30M", "P1W" → a span (negative for "-").</summary>
    internal static TimeSpan? Duration(string value)
    {
        value = value.Trim().ToUpperInvariant();
        var negative = value.StartsWith('-');
        value = value.TrimStart('-', '+');
        if (!value.StartsWith('P')) return null;
        var total = TimeSpan.Zero;
        var number = 0;
        var any = false;
        foreach (var c in value[1..])
        {
            if (char.IsDigit(c)) { number = number * 10 + (c - '0'); any = true; continue; }
            switch (c)
            {
                case 'W': total += TimeSpan.FromDays(7 * number); break;
                case 'D': total += TimeSpan.FromDays(number); break;
                case 'H': total += TimeSpan.FromHours(number); break;
                case 'M': total += TimeSpan.FromMinutes(number); break;
                case 'S': total += TimeSpan.FromSeconds(number); break;
                case 'T': break;
                default: return null;
            }
            number = 0;
        }
        if (!any) return null;
        return negative ? -total : total;
    }

    private static readonly Dictionary<string, DayOfWeek> DayCodes = new()
    {
        ["MO"] = DayOfWeek.Monday, ["TU"] = DayOfWeek.Tuesday, ["WE"] = DayOfWeek.Wednesday, ["TH"] = DayOfWeek.Thursday,
        ["FR"] = DayOfWeek.Friday, ["SA"] = DayOfWeek.Saturday, ["SU"] = DayOfWeek.Sunday
    };

    /// <summary>An RRULE as a <see cref="Repeat"/>; <paramref name="exact"/> is false when parts of it couldn't be kept (then: no repeat).</summary>
    internal static Repeat? Rule(string value, DateTime start, out bool exact)
    {
        exact = true;
        var parts = value.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim().ToUpperInvariant(), p => p[1].Trim().ToUpperInvariant());
        var r = new Repeat();
        r.Every = parts.GetValueOrDefault("FREQ") switch
        {
            "DAILY" => Frequency.Daily,
            "WEEKLY" => Frequency.Weekly,
            "MONTHLY" => Frequency.Monthly,
            "YEARLY" => Frequency.Yearly,
            _ => Frequency.None
        };
        if (r.Every == Frequency.None) { exact = false; return null; }
        if (parts.TryGetValue("INTERVAL", out var iv) && int.TryParse(iv, out var interval) && interval > 0) r.Interval = interval;
        if (parts.TryGetValue("COUNT", out var cv) && int.TryParse(cv, out var count) && count > 0) r.Count = count;
        if (parts.TryGetValue("UNTIL", out var uv) && Time(uv, []) is { } until) r.Until = DateOnly.FromDateTime(until.Time);

        if (parts.TryGetValue("BYDAY", out var byDay))
        {
            var codes = byDay.Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (r.Every == Frequency.Weekly)
            {
                foreach (var code in codes)
                {
                    if (DayCodes.TryGetValue(code, out var d)) r.Days.Add(d);
                    else exact = false;
                }
            }
            else if (r.Every == Frequency.Monthly && codes.Length == 1 && codes[0].Length > 2 && DayCodes.TryGetValue(codes[0][^2..], out var day)
                     && int.TryParse(codes[0][..^2], out var nth) && nth is >= -1 and <= 5 and not 0)
            {
                r.Days.Add(day);
                r.WeekOfMonth = nth;
            }
            else if (r.Every == Frequency.Monthly && codes.Length == 1 && DayCodes.TryGetValue(codes[0], out var only)
                     && parts.TryGetValue("BYSETPOS", out var pos) && int.TryParse(pos, out var setPos) && setPos is >= -1 and <= 5 and not 0)
            {
                r.Days.Add(only);
                r.WeekOfMonth = setPos;
            }
            else if (r.Every == Frequency.Daily && codes.Length > 0 && codes.All(DayCodes.ContainsKey))
            {
                // "every weekday" comes as daily on MO..FR: the same as weekly on those days
                r.Every = Frequency.Weekly;
                r.Days.AddRange(codes.Select(c => DayCodes[c]));
                if (r.Interval != 1) exact = false;
            }
            else exact = false;
        }
        if (parts.TryGetValue("BYMONTHDAY", out var md) && !(int.TryParse(md, out var mday) && mday == start.Day)) exact = false;
        if (parts.TryGetValue("BYMONTH", out var bm) && !(int.TryParse(bm, out var month) && month == start.Month)) exact = false;
        foreach (var unknown in new[] { "BYHOUR", "BYMINUTE", "BYYEARDAY", "BYWEEKNO" })
            if (parts.ContainsKey(unknown)) exact = false;
        if (parts.ContainsKey("BYSETPOS") && r.WeekOfMonth is null) exact = false;
        return exact ? r : null;
    }
}
