namespace PlanDeck.Services;

/// <summary>A reminder to show: an event's time or a task's, with the key that marks it shown.</summary>
internal sealed record Reminder(string Key, string Title, string Detail, CalEvent? Event, TaskItem? Task, DateTime At);

/// <summary>
/// Which reminders are due. Each is shown once (its key goes in <see cref="PlanData.Fired"/>); those that came due while PlanDeck
/// was off show at start, up to a day back. Snoozed ones come back at their new time.
/// </summary>
internal static class Reminders
{
    /// <summary>The reminders due now that haven't been shown yet.</summary>
    public static List<Reminder> Due(PlanData d, DateTime now)
    {
        var from = d.LastCheck is { } last ? (last < now.AddDays(-1) ? now.AddDays(-1) : last).AddMinutes(-1) : now.AddMinutes(-1);
        var list = new List<Reminder>();

        foreach (var e in d.Events)
        {
            if (e.RemindMinutes is not { } minutes) continue;
            var before = TimeSpan.FromMinutes(minutes);
            foreach (var o in Repeats.Between(e, from + before, now + before + TimeSpan.FromSeconds(1)))
            {
                var at = o.Start - before;
                if (at <= from || at > now) continue;
                var key = EventKey(e, o.Start);
                if (!d.Fired.ContainsKey(key) && !d.Snoozed.ContainsKey(key)) list.Add(ForEvent(key, o, at, now));
            }
        }
        foreach (var t in d.Tasks)
        {
            if (t.Done || t.Due is not { } due || t.RemindAt is not { } time) continue;
            var at = due.ToDateTime(time);
            if (at <= from || at > now) continue;
            var key = TaskKey(t, at);
            if (!d.Fired.ContainsKey(key) && !d.Snoozed.ContainsKey(key)) list.Add(ForTask(key, t, at, now));
        }
        foreach (var (key, until) in d.Snoozed)
        {
            if (until > now) continue;
            if (Find(d, key, now) is { } r) list.Add(r);
        }
        return list.OrderBy(r => r.At).ToList();
    }

    /// <summary>Marks a reminder shown, and notes the time looked (old marks are dropped). Call on the window's thread.</summary>
    public static void Shown(IReadOnlyCollection<Reminder> shown, DateTime now)
    {
        if (shown.Count == 0)
        {
            Plan.ChangeLater(d => d.LastCheck = now);
            return;
        }
        Plan.Change(d =>
        {
            foreach (var r in shown)
            {
                d.Fired[r.Key] = now;
                d.Snoozed.Remove(r.Key);
            }
            foreach (var old in d.Fired.Where(f => f.Value < now.AddDays(-3)).Select(f => f.Key).ToList()) d.Fired.Remove(old);
            d.LastCheck = now;
        }, quiet: true);
    }

    /// <summary>Shows it again in <paramref name="minutes"/>.</summary>
    public static void Snooze(Reminder r, int minutes) => Plan.Change(d => d.Snoozed[r.Key] = DateTime.Now.AddMinutes(minutes), quiet: true);

    internal static string EventKey(CalEvent e, DateTime start) => $"e|{e.Id}|{start:yyyy-MM-ddTHH:mm}";
    internal static string TaskKey(TaskItem t, DateTime at) => $"t|{t.Id}|{at:yyyy-MM-ddTHH:mm}";

    /// <summary>A snoozed reminder from its key (null when its event or task is gone or done).</summary>
    private static Reminder? Find(PlanData d, string key, DateTime now)
    {
        var parts = key.Split('|');
        if (parts.Length != 3 || !DateTime.TryParse(parts[2], out var time)) return null;
        if (parts[0] == "e" && d.Events.FirstOrDefault(e => e.Id == parts[1]) is { } ev)
            return ForEvent(key, new Occurrence(ev, time, time + ev.Length), now, now);
        if (parts[0] == "t" && d.Tasks.FirstOrDefault(t => t.Id == parts[1]) is { Done: false } task)
            return ForTask(key, task, now, now);
        return null;
    }

    private static Reminder ForEvent(string key, Occurrence o, DateTime at, DateTime now)
    {
        var e = o.Event;
        var when = o.AllDay ? Text.Day(DateOnly.FromDateTime(o.Start), now) + ", all day" : Text.Day(DateOnly.FromDateTime(o.Start), now) + " " + Text.Span(o.Start, o.End);
        if (!o.AllDay && o.Start > now) when += $"  ·  in {Text.Until(o.Start - now)}";
        if (e.Location.Length > 0) when += "  ·  " + e.Location;
        return new Reminder(key, e.Title, when, e, null, at);
    }

    private static Reminder ForTask(string key, TaskItem t, DateTime at, DateTime now)
    {
        var detail = "Task" + (t.Due is { } due ? ", due " + Text.Day(due, now).ToLowerInvariant() : "");
        if (Plan.List(t.ListId) is { } list) detail += "  ·  " + list.Name;
        return new Reminder(key, t.Title, detail, null, t, at);
    }
}

/// <summary>Dates and times in words, the same everywhere.</summary>
internal static class Text
{
    /// <summary>"Today", "Tomorrow", "Yesterday", "Fri 12 Dec", "Fri 12 Dec 2027" (another year).</summary>
    public static string Day(DateOnly day, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        if (day == today) return "Today";
        if (day == today.AddDays(1)) return "Tomorrow";
        if (day == today.AddDays(-1)) return "Yesterday";
        return day.Year == today.Year ? day.ToString("ddd d MMM") : day.ToString("ddd d MMM yyyy");
    }

    /// <summary>"15:00", in the PC's own short time format.</summary>
    public static string Time(DateTime t) => t.ToString("t");
    public static string Time(TimeOnly t) => t.ToString("t");

    /// <summary>A short time for the month's small chips: "9", "9:30" (24-hour PCs) or "9a", "9:30p" (12-hour ones).</summary>
    public static string Short(DateTime t)
    {
        var twelve = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('h');
        if (!twelve) return t.Minute == 0 ? t.Hour.ToString() : t.ToString("H:mm");
        var h = t.Hour % 12 == 0 ? 12 : t.Hour % 12;
        return (t.Minute == 0 ? h.ToString() : $"{h}:{t.Minute:00}") + (t.Hour < 12 ? "a" : "p");
    }

    /// <summary>"15:00 – 16:00" (an end on another day gets its date).</summary>
    public static string Span(DateTime start, DateTime end)
    {
        if (end <= start) return Time(start);
        if (end.Date == start.Date || end == start.Date.AddDays(1)) return $"{Time(start)} – {Time(end)}";
        return $"{Time(start)} – {end:ddd d MMM} {Time(end)}";
    }

    /// <summary>"5 min", "1 h 20 min", "2 days".</summary>
    public static string Until(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return "less than a minute";
        if (span.TotalHours < 1) return $"{(int)Math.Round(span.TotalMinutes)} min";
        if (span.TotalDays < 1) return span.Minutes == 0 ? $"{(int)span.TotalHours} h" : $"{(int)span.TotalHours} h {span.Minutes} min";
        var days = (int)Math.Round(span.TotalDays);
        return days == 1 ? "1 day" : $"{days} days";
    }

    /// <summary>A reminder choice in words: "15 minutes before", "On the day at 09:00".</summary>
    public static string Remind(int? minutes, bool allDay)
    {
        if (minutes is not { } m) return "No reminder";
        if (allDay)
        {
            if (m <= 0) return "On the day at " + Time(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(-m)));
            var daysBefore = (m + 1439) / 1440;
            var at = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(daysBefore * 1440 - m));
            return (daysBefore == 1 ? "The day before at " : $"{daysBefore} days before at ") + Time(at);
        }
        if (m == 0) return "At the start";
        if (m % 10080 == 0) return m == 10080 ? "1 week before" : $"{m / 10080} weeks before";
        if (m % 1440 == 0) return m == 1440 ? "1 day before" : $"{m / 1440} days before";
        if (m % 60 == 0) return m == 60 ? "1 hour before" : $"{m / 60} hours before";
        return $"{m} minutes before";
    }
}

/// <summary>A reminder of the user's own ("Custom…"): stored as minutes like the listed ones, shown as an amount and a unit.</summary>
internal static class CustomRemind
{
    /// <summary>The units a timed event's reminder can be given in, with their minutes.</summary>
    public static readonly (string Name, int Minutes)[] Units = [("minutes", 1), ("hours", 60), ("days", 1440), ("weeks", 10080)];

    /// <summary>The longest reminder ahead of an event: a year.</summary>
    public const int MaxMinutes = 366 * 1440;

    /// <summary>Minutes before a timed event in its biggest whole unit: 90 → (90, minutes), 120 → (2, hours).</summary>
    public static (int Amount, int Unit) Split(int minutes)
    {
        for (var u = Units.Length - 1; u > 0; u--)
            if (minutes > 0 && minutes % Units[u].Minutes == 0) return (minutes / Units[u].Minutes, u);
        return (Math.Max(0, minutes), 0);
    }

    /// <summary>An all-day event's reminder: so many days before (0 = on the day) at a time.</summary>
    public static int AllDay(int daysBefore, TimeOnly at)
    {
        var time = at.Hour * 60 + at.Minute;
        return daysBefore <= 0 ? -time : daysBefore * 1440 - time;
    }

    /// <summary>The other way round: -540 → (0, 09:00), 900 → (1, 09:00).</summary>
    public static (int DaysBefore, TimeOnly At) SplitAllDay(int minutes)
    {
        if (minutes <= 0) return (0, TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(Math.Min(-minutes, 1439))));
        var days = (minutes + 1439) / 1440;
        return (days, TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(days * 1440 - minutes)));
    }
}
