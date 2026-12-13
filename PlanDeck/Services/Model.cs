namespace PlanDeck.Services;

/// <summary>How often something repeats. None = once.</summary>
internal enum Frequency { None, Daily, Weekly, Monthly, Yearly }

/// <summary>
/// A repeat rule (a small part of the calendar standard's RRULE): every <see cref="Interval"/> days/weeks/months/years, on
/// <see cref="Days"/> (weekly), on the nth weekday of the month (<see cref="WeekOfMonth"/>, -1 = last), until a date or a number of times.
/// </summary>
internal sealed class Repeat
{
    public Frequency Every { get; set; }
    public int Interval { get; set; } = 1;
    /// <summary>Weekly: the days it happens on (empty = the first one's day). Monthly with <see cref="WeekOfMonth"/>: the weekday.</summary>
    public List<DayOfWeek> Days { get; set; } = [];
    /// <summary>Monthly: the 1st..5th (or -1 = last) <see cref="Days"/>[0] of the month, instead of the same date.</summary>
    public int? WeekOfMonth { get; set; }
    /// <summary>The last day it can happen on (included).</summary>
    public DateOnly? Until { get; set; }
    /// <summary>How many times in all (the first one included).</summary>
    public int? Count { get; set; }

    public Repeat Clone() => new() { Every = Every, Interval = Interval, Days = [.. Days], WeekOfMonth = WeekOfMonth, Until = Until, Count = Count };
}

/// <summary>A note: plain text (its first line is its title), a color, and, when it's on the desktop, its sticky window's place.</summary>
internal sealed class Note
{
    public string Id { get; set; } = NewId();
    public string Text { get; set; } = "";
    public string Color { get; set; } = "Yellow";
    public bool Pinned { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Updated { get; set; } = DateTime.Now;
    /// <summary>Shown as a sticky note on the desktop.</summary>
    public bool OnDesktop { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public double Width { get; set; } = 300;
    public double Height { get; set; } = 300;
    /// <summary>The sticky stays over other windows.</summary>
    public bool OnTop { get; set; }
    /// <summary>Its place on the Notes page once notes were dragged into an order of the user's own (smaller = earlier); null = newest first.</summary>
    public double? Order { get; set; }
    /// <summary>Pictures pasted into the note: file names in the data folder's "images" (this PC only).</summary>
    public List<string> Images { get; set; } = [];

    public string Title => Text.Split('\n', 2)[0].Trim() is { Length: > 0 } first ? first : "Empty note";

    internal static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

internal sealed class TaskList
{
    public string Id { get; set; } = Note.NewId();
    public string Name { get; set; } = "";
}

/// <summary>A small step inside a task ("steps", as in To Do).</summary>
internal sealed class Step
{
    public string Id { get; set; } = Note.NewId();
    public string Title { get; set; } = "";
    public bool Done { get; set; }
}

internal sealed class TaskItem
{
    public string Id { get; set; } = Note.NewId();
    public string ListId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateOnly? Due { get; set; }
    /// <summary>A reminder on the due day at this time (needs <see cref="Due"/>).</summary>
    public TimeOnly? RemindAt { get; set; }
    /// <summary>A repeating task: ticking it off makes the next one (with the next due date).</summary>
    public Repeat? Repeat { get; set; }
    public bool Important { get; set; }
    public List<Step> Steps { get; set; } = [];
    public bool Done { get; set; }
    public DateTime? DoneAt { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
}

internal sealed class CalEvent
{
    public string Id { get; set; } = Note.NewId();
    public string Title { get; set; } = "";
    /// <summary>Local time. All-day events start at midnight.</summary>
    public DateTime Start { get; set; }
    /// <summary>Local time, not included: an all-day event on the 5th ends on the 6th at midnight.</summary>
    public DateTime End { get; set; }
    public bool AllDay { get; set; }
    public string Location { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Color { get; set; } = "Purple";
    public Repeat? Repeat { get; set; }
    /// <summary>Starts of repeats that were deleted or moved (local time).</summary>
    public List<DateTime> Skip { get; set; } = [];
    /// <summary>Minutes before the start for a reminder (null = none). All-day events: negative = that many minutes after midnight on the day.</summary>
    public int? RemindMinutes { get; set; }
    /// <summary>The calendar file's id for it (imported events), so importing the same file again updates instead of doubling.</summary>
    public string? Uid { get; set; }
    /// <summary>A moved repeat from a calendar file: the start it replaces in the event with the same <see cref="Uid"/>.</summary>
    public DateTime? ReplacesStart { get; set; }

    public TimeSpan Length => End > Start ? End - Start : AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
}

/// <summary>Everything PlanDeck keeps (plan.json).</summary>
internal sealed class PlanData
{
    public List<Note> Notes { get; set; } = [];
    public List<TaskList> Lists { get; set; } = [];
    public List<TaskItem> Tasks { get; set; } = [];
    public List<CalEvent> Events { get; set; } = [];
    /// <summary>Reminders already shown (key → when), so they show once; old ones are dropped.</summary>
    public Dictionary<string, DateTime> Fired { get; set; } = [];
    /// <summary>Snoozed reminders: key → when to show again.</summary>
    public Dictionary<string, DateTime> Snoozed { get; set; } = [];
    /// <summary>When reminders were last looked for (those missed while PlanDeck was off show at start, up to a day back).</summary>
    public DateTime? LastCheck { get; set; }
}

/// <summary>One time something happens: an event's repeat, with its own start and end.</summary>
internal readonly record struct Occurrence(CalEvent Event, DateTime Start, DateTime End)
{
    public bool AllDay => Event.AllDay;
}
