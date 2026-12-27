using System.IO;
using System.Text.Json;

namespace PlanDeck.Services;

internal static class Paths
{
    private static (string? Env, string Dir)? _data;

    /// <summary>%AppData%\PlanDeck, or PLANDECK_DATA (tests). Created the first time it's asked for.</summary>
    public static string Data
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("PLANDECK_DATA");
            if (_data is { } d && d.Env == env) return d.Dir;
            var dir = string.IsNullOrWhiteSpace(env)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PlanDeck")
                : env;
            Directory.CreateDirectory(dir);
            _data = (env, dir);
            return dir;
        }
    }

    /// <summary>Writes a file whole or not at all (a temp file, then moved over it): a crash never leaves half a file.</summary>
    public static void WriteAtomic(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    public static string Settings => Path.Combine(Data, "settings.json");
    public static string Plan => Path.Combine(Data, "plan.json");
    public static string Backups
    {
        get
        {
            var dir = Path.Combine(Data, "backups");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
    public static string ErrorLog => Path.Combine(Data, "error.log");
    /// <summary>Left by "PlanDeck.exe --quit"; the running PlanDeck exits when it appears.</summary>
    public static string QuitRequest => Path.Combine(Data, "quit.request");

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
}

internal static class Log
{
    private static readonly object Gate = new();

    public static void Write(Exception error, string where) => Write($"{where}: {error}");

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                var path = Paths.ErrorLog;
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

/// <summary>PlanDeck's settings (settings.json in the data folder).</summary>
internal sealed class Settings
{
    /// <summary>The key combination that opens Quick add from any app (one of <c>Hotkey.Choices</c>, or "Off").</summary>
    public string QuickKey { get; set; } = "Ctrl+Alt+N";
    /// <summary>The page the window opens on last ("Today", "Calendar", "Tasks", "Notes").</summary>
    public string Page { get; set; } = "Today";
    /// <summary>The task list shown last.</summary>
    public string TaskList { get; set; } = "";
    /// <summary>New events get a reminder this many minutes before (null = none).</summary>
    public int? DefaultRemind { get; set; } = 15;
    /// <summary>Play a sound with reminders.</summary>
    public bool ReminderSound { get; set; } = true;
    /// <summary>Weeks start on Monday (else Sunday).</summary>
    public bool MondayFirst { get; set; } = true;
    /// <summary>The calendar shows "Month" or "Agenda".</summary>
    public string CalendarView { get; set; } = "Month";
    /// <summary>The kind Quick add starts on ("Task", "Note", "Event").</summary>
    public string QuickKind { get; set; } = "Task";
    /// <summary>A card with the day ahead, once a day at <see cref="MorningTime"/>.</summary>
    public bool MorningSummary { get; set; } = true;
    public string MorningTime { get; set; } = "08:00";
    /// <summary>The day the morning summary was last shown.</summary>
    public DateOnly? MorningShown { get; set; }
    /// <summary>The country whose public holidays the calendar shows ("" = none): see Holidays.Countries.</summary>
    public string Holidays { get; set; } = Services.Holidays.Default();
}

internal static class Store
{
    private static readonly object Gate = new();
    private static Settings? _current;

    /// <summary>A copy of the settings as they are now.</summary>
    public static Settings Current
    {
        get
        {
            lock (Gate)
            {
                _current ??= Load();
                return Copy(_current);
            }
        }
    }

    public static void Update(Action<Settings> change)
    {
        lock (Gate)
        {
            var s = Copy(_current ??= Load());
            change(s);
            _current = s;
            try { Paths.WriteAtomic(Paths.Settings, JsonSerializer.Serialize(s, Paths.Json)); }
            catch (Exception e) { Log.Write(e, "Settings"); }
        }
    }

    /// <summary>Forgets the settings read (tests switch the data folder).</summary>
    internal static void Reset() { lock (Gate) _current = null; }

    private static Settings Load()
    {
        try
        {
            if (File.Exists(Paths.Settings))
                return DeckUpdates.SafeFile.Load(Paths.Settings, f => JsonSerializer.Deserialize<Settings>(File.ReadAllText(f))) ?? new Settings();
        }
        catch (Exception e) { Log.Write(e, "Settings"); }
        return new Settings();
    }

    private static Settings Copy(Settings s) => JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
}
