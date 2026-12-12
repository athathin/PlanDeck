using System.IO;
using System.Text.Json;

namespace PlanDeck.Services;

/// <summary>
/// The notes, tasks and events, kept in memory and saved to plan.json (whole file, written atomically, half a second after the
/// last change). The first save of each day keeps yesterday's file in backups\ (the last 14 days). Every change goes through
/// <see cref="Change"/> on the window's thread; <see cref="Changed"/> follows it.
/// </summary>
internal static class Plan
{
    private static readonly object Gate = new();
    private static PlanData? _data;
    private static Timer? _saveTimer;
    private static bool _dirty;

    /// <summary>Something changed (raised after <see cref="Change"/>).</summary>
    public static event Action? Changed;

    /// <summary>Anything changed, quiet changes too (the phone connection wakes its waiting phones). Raised on the changing thread.</summary>
    public static event Action? Touched;

    /// <summary>The live data. Read freely; change only through <see cref="Change"/>.</summary>
    public static PlanData Data
    {
        get
        {
            lock (Gate) return _data ??= Load();
        }
    }

    /// <summary>Changes the data, saves it soon, and tells the windows (unless <paramref name="quiet"/>: reminders' bookkeeping).</summary>
    public static void Change(Action<PlanData> change, bool quiet = false)
    {
        lock (Gate)
        {
            change(_data ??= Load());
            _dirty = true;
            _saveTimer ??= new Timer(_ => Flush());
            _saveTimer.Change(500, Timeout.Infinite);
        }
        Touched?.Invoke();
        if (!quiet) Changed?.Invoke();
    }

    /// <summary>A small change saved with the next save or at exit, not on its own (the time reminders were last looked for).</summary>
    public static void ChangeLater(Action<PlanData> change)
    {
        lock (Gate)
        {
            change(_data ??= Load());
            _dirty = true;
        }
    }

    /// <summary>Saves now if anything changed (also at exit).</summary>
    public static void Flush()
    {
        lock (Gate)
        {
            if (!_dirty || _data is null) return;
            try
            {
                KeepBackup();
                Paths.WriteAtomic(Paths.Plan, JsonSerializer.Serialize(_data, Paths.Json));
                _dirty = false;
            }
            catch (Exception e) { Log.Write(e, "Save"); }
        }
    }

    /// <summary>Forgets what was read (tests switch the data folder).</summary>
    internal static void Reset()
    {
        lock (Gate)
        {
            _data = null;
            _dirty = false;
        }
    }

    private static PlanData Load()
    {
        PlanData data;
        try
        {
            data = File.Exists(Paths.Plan) ? JsonSerializer.Deserialize<PlanData>(File.ReadAllText(Paths.Plan)) ?? new PlanData() : new PlanData();
        }
        catch (Exception e)
        {
            // a broken file is kept aside, never overwritten: the newest backup is the way back
            Log.Write(e, "Load");
            try { File.Copy(Paths.Plan, Paths.Plan + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: false); } catch { }
            data = new PlanData();
        }
        if (data.Lists.Count == 0) data.Lists.Add(new TaskList { Name = "Tasks" });
        var first = data.Lists[0].Id;
        foreach (var t in data.Tasks.Where(t => data.Lists.All(l => l.Id != t.ListId))) t.ListId = first;
        return data;
    }

    private static void KeepBackup()
    {
        if (!File.Exists(Paths.Plan)) return;
        var today = Path.Combine(Paths.Backups, $"plan-{DateTime.Now:yyyy-MM-dd}.json");
        if (File.Exists(today)) return;
        File.Copy(Paths.Plan, today);
        foreach (var old in Directory.GetFiles(Paths.Backups, "plan-*.json").OrderByDescending(f => f).Skip(14))
            try { File.Delete(old); } catch { }
    }

    // ---------- questions the pages ask ----------

    /// <summary>Every event's times that overlap [from, to), by start.</summary>
    public static List<Occurrence> Between(DateTime from, DateTime to) =>
        Data.Events.SelectMany(e => Repeats.Between(e, from, to)).Concat(Holidays.Between(Holidays.Country, from, to))
            .OrderBy(o => o.Start).ThenBy(o => !o.AllDay).ThenBy(o => o.Event.Title).ToList();

    /// <summary>The events on one day (all-day ones first).</summary>
    public static List<Occurrence> OnDay(DateOnly day)
    {
        var from = day.ToDateTime(TimeOnly.MinValue);
        return Between(from, from.AddDays(1)).OrderBy(o => !o.AllDay).ThenBy(o => o.Start).ToList();
    }

    /// <summary>Tasks not done that are due on or before <paramref name="day"/> (overdue first).</summary>
    public static List<TaskItem> DueBy(DateOnly day) =>
        Data.Tasks.Where(t => !t.Done && t.Due is { } d && d <= day).OrderBy(t => t.Due).ThenBy(t => t.RemindAt).ThenBy(t => t.Created).ToList();

    public static TaskList? List(string id) => Data.Lists.FirstOrDefault(l => l.Id == id);

    /// <summary>
    /// Ticks a task off (or back on). A repeating task gets a new copy with the next due date, so the done one stays in Completed
    /// (as To Do does). Returns the new copy, if one was made.
    /// </summary>
    public static TaskItem? SetDone(TaskItem task, bool done)
    {
        TaskItem? next = null;
        Change(d => next = Tick(d, task, done));
        return next;
    }

    /// <summary>The work of <see cref="SetDone"/> on the data itself (also for changes from the phone).</summary>
    internal static TaskItem? Tick(PlanData d, TaskItem task, bool done, string? nextId = null)
    {
        task.Done = done;
        task.DoneAt = done ? DateTime.Now : null;
        if (!done || task.Repeat is not { Every: not Frequency.None } rule) return null;
        var due = task.Due ?? DateOnly.FromDateTime(DateTime.Today);
        if (Repeats.NextDue(due, rule) is not { } nextDue) return null;
        var next = new TaskItem
        {
            Id = nextId is { Length: > 0 } && d.Tasks.All(t => t.Id != nextId) ? nextId : Note.NewId(),
            ListId = task.ListId, Title = task.Title, Notes = task.Notes, Due = nextDue, RemindAt = task.RemindAt,
            Repeat = rule.Clone(), Important = task.Important,
            Steps = task.Steps.Select(s => new Step { Title = s.Title }).ToList()   // the next time starts with its steps open
        };
        if (next.Repeat.Count is { } c) next.Repeat.Count = c > 1 ? c - 1 : null;
        task.Repeat = null;   // the repeat moves on to the copy
        d.Tasks.Add(next);
        return next;
    }

    /// <summary>
    /// Deletes one time of a repeating event (only that one), or the event itself when it doesn't repeat or <paramref name="all"/>.
    /// </summary>
    public static void DeleteEvent(CalEvent e, DateTime? occurrence, bool all)
    {
        Change(d =>
        {
            if (all || e.Repeat is null || e.Repeat.Every == Frequency.None || occurrence is null)
            {
                d.Events.Remove(e);
                // its moved repeats from a calendar file go with it
                if (e.Uid is { } uid && e.ReplacesStart is null) d.Events.RemoveAll(x => x.Uid == uid && x.ReplacesStart is not null);
            }
            else e.Skip.Add(occurrence.Value);
        });
    }
}
