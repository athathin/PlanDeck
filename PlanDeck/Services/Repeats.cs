namespace PlanDeck.Services;

/// <summary>Works out when repeating events and tasks happen.</summary>
internal static class Repeats
{
    /// <summary>
    /// The starts of something first starting at <paramref name="first"/>, in order, following <paramref name="rule"/> (only the
    /// first when there is none). Starts earlier than <paramref name="near"/> may be jumped over (never when the rule has a Count,
    /// which needs every one counted). Months without the day (the 31st, 29 February) are left out, as calendars do.
    /// </summary>
    public static IEnumerable<DateTime> Starts(DateTime first, Repeat? rule, DateTime? near = null)
    {
        if (rule is null || rule.Every == Frequency.None)
        {
            yield return first;
            yield break;
        }
        var interval = Math.Max(1, rule.Interval);
        var count = 0;
        var jump = rule.Count is null && near is { } n && n > first ? n : (DateTime?)null;
        bool Over(DateTime s) => rule.Until is { } until && DateOnly.FromDateTime(s) > until;

        switch (rule.Every)
        {
            case Frequency.Daily:
            {
                long k = jump is { } j ? Math.Max(0, (long)((j - first).TotalDays / interval) - 1) : 0;
                for (; ; k++)
                {
                    var s = first.AddDays(k * interval);
                    if (Over(s) || s.Year > 9000) yield break;
                    yield return s;
                    if (rule.Count is { } c && ++count >= c) yield break;
                }
            }
            case Frequency.Weekly:
            {
                var days = rule.Days.Count > 0 ? rule.Days.Distinct().OrderBy(MondayFirst).ToList() : [first.DayOfWeek];
                var weekStart = first.Date.AddDays(-MondayFirst(first.DayOfWeek));
                long k = jump is { } j ? Math.Max(0, (long)((j - weekStart).TotalDays / 7 / interval) - 1) : 0;
                for (; ; k++)
                {
                    var week = weekStart.AddDays(7 * k * interval);
                    if (week.Year > 9000) yield break;
                    foreach (var d in days)
                    {
                        var s = week.AddDays(MondayFirst(d)) + first.TimeOfDay;
                        if (s < first) continue;
                        if (Over(s)) yield break;
                        yield return s;
                        if (rule.Count is { } c && ++count >= c) yield break;
                    }
                }
            }
            case Frequency.Monthly:
            case Frequency.Yearly:
            {
                var step = rule.Every == Frequency.Monthly ? interval : 12 * interval;
                long k = 0;
                if (jump is { } j)
                {
                    var months = (j.Year - first.Year) * 12 + j.Month - first.Month;
                    k = Math.Max(0, months / step - 1);
                }
                for (; ; k++)
                {
                    var month = new DateTime(first.Year, first.Month, 1).AddMonths((int)Math.Min(k * step, 100000));
                    if (month.Year > 9000) yield break;
                    DateTime? day;
                    if (rule.Every == Frequency.Monthly && rule.WeekOfMonth is { } nth)
                        day = NthWeekday(month.Year, month.Month, rule.Days.Count > 0 ? rule.Days[0] : first.DayOfWeek, nth);
                    else
                        day = first.Day <= DateTime.DaysInMonth(month.Year, month.Month) ? new DateTime(month.Year, month.Month, first.Day) : null;
                    if (day is not { } d) continue;
                    var s = d + first.TimeOfDay;
                    if (s < first) continue;
                    if (Over(s)) yield break;
                    yield return s;
                    if (rule.Count is { } c && ++count >= c) yield break;
                }
            }
        }
    }

    /// <summary>The times an event happens that overlap [from, to), in order (skipped repeats left out).</summary>
    public static IEnumerable<Occurrence> Between(CalEvent e, DateTime from, DateTime to)
    {
        var length = e.Length;
        var skip = e.Skip.Count > 0 ? e.Skip.ToHashSet() : null;
        foreach (var s in Starts(e.Start, e.Repeat, from - length))
        {
            if (s >= to) yield break;
            var end = s + length;
            if (end <= from && !(length == TimeSpan.Zero && s == from)) continue;
            if (skip?.Contains(s) == true) continue;
            yield return new Occurrence(e, s, end);
        }
    }

    /// <summary>The next due date of a repeating task after <paramref name="due"/> (null when the rule has ended).</summary>
    /// <remarks><paramref name="due"/> may be off the rule (an every-Monday task put off to Wednesday): the next Monday then.</remarks>
    public static DateOnly? NextDue(DateOnly due, Repeat rule) => rule.Count is <= 1 ? null :
        Starts(due.ToDateTime(TimeOnly.MinValue), rule).Select(d => (DateOnly?)DateOnly.FromDateTime(d)).FirstOrDefault(d => d > due);

    /// <summary>The nth (1..5, or -1 = last) <paramref name="day"/> of a month, or null when there isn't one (a 5th Monday).</summary>
    public static DateTime? NthWeekday(int year, int month, DayOfWeek day, int nth)
    {
        if (nth < 0)
        {
            var last = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            return last.AddDays(-(((int)last.DayOfWeek - (int)day + 7) % 7));
        }
        var first = new DateTime(year, month, 1);
        var d = first.AddDays(((int)day - (int)first.DayOfWeek + 7) % 7 + 7 * (nth - 1));
        return d.Month == month ? d : null;
    }

    /// <summary>Monday = 0 … Sunday = 6.</summary>
    public static int MondayFirst(DayOfWeek d) => ((int)d + 6) % 7;

    /// <summary>"Every 2 weeks on Mon, Thu until 5 Mar 2027", for the editors and lists.</summary>
    public static string Describe(Repeat? r)
    {
        if (r is null || r.Every == Frequency.None) return "Doesn't repeat";
        var unit = r.Every switch { Frequency.Daily => "day", Frequency.Weekly => "week", Frequency.Monthly => "month", _ => "year" };
        var text = r.Interval <= 1 ? "Every " + unit : $"Every {r.Interval} {unit}s";
        var weekdays = r.Days.Count == 5 && !r.Days.Contains(DayOfWeek.Saturday) && !r.Days.Contains(DayOfWeek.Sunday);
        if (r.Every == Frequency.Weekly && weekdays) text = r.Interval <= 1 ? "Every weekday" : $"Every {r.Interval} weeks on weekdays";
        else if (r.Every == Frequency.Weekly && r.Days.Count > 0)
            text += " on " + string.Join(", ", r.Days.OrderBy(MondayFirst).Select(d => d.ToString()[..3]));
        if (r.Every == Frequency.Monthly && r.WeekOfMonth is { } nth && r.Days.Count > 0)
            text += $" on the {(nth < 0 ? "last" : nth switch { 1 => "1st", 2 => "2nd", 3 => "3rd", _ => nth + "th" })} {r.Days[0]}";
        if (r.Until is { } u) text += " until " + u.ToString("d MMM yyyy");
        else if (r.Count is { } c) text += $", {c} times";
        return text;
    }
}
