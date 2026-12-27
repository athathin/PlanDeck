using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using PlanDeck.Services;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

using DeckUpdates;

namespace PlanDeck;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Updater.Init("PlanDeck", Paths.Data, args, enabled: Environment.GetEnvironmentVariable("PLANDECK_DATA") is not { Length: > 0 });

        if (args.Contains("--quit", StringComparer.OrdinalIgnoreCase)) { QuitRunning(); return 0; }
        var asked = Asked.Is(args);   // "--add task|note|event <words>"
        if (asked) Asked.Leave(args);

        // one PlanDeck per Windows user and data folder: a second start only brings the first one's window up
        // (a test copy with its own PLANDECK_DATA runs next to the user's)
        var key = Environment.GetEnvironmentVariable("PLANDECK_DATA") is { Length: > 0 } data
            ? "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToLowerInvariant())))[..12]
            : "";
        using var mutex = new Mutex(false, @"Local\PlanDeck-SingleInstance" + key);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PlanDeck-Show" + key);
        bool first;
        try { first = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            if (!asked) show.Set();
            return 0;
        }
        try
        {
            new App(startHidden: asked || args.Contains("--tray", StringComparer.OrdinalIgnoreCase), show).Run();
        }
        finally { mutex.ReleaseMutex(); }
        return 0;
    }

    /// <summary>"PlanDeck.exe --quit": asks the running PlanDeck (same data folder) to exit and waits up to 15 s for it to be gone.</summary>
    private static void QuitRunning()
    {
        var me = Environment.ProcessId;
        bool Running() => Process.GetProcessesByName("PlanDeck").Any(p => p.Id != me);
        if (!Running()) return;
        File.WriteAllText(Paths.QuitRequest, DateTime.UtcNow.ToString("O"));
        var until = DateTime.UtcNow.AddSeconds(15);
        while (Running() && DateTime.UtcNow < until) Thread.Sleep(200);
        try { File.Delete(Paths.QuitRequest); } catch { }
    }
}

/// <summary>PlanDeck: notes (also as stickies on the desktop), tasks and a calendar, all on this PC, with reminders from the tray.</summary>
internal sealed class App : Application
{
    public static string VersionText =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly bool _startHidden;
    private readonly EventWaitHandle _show;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _window;
    private TodayFlyout? _flyout;
    private QuickAdd? _quick;
    private Hotkey? _hotkey;
    private bool _toldAboutTray;
    private bool _exiting;
    private FileSystemWatcher? _quitWatcher;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(15) };
    private DateOnly _day = DateOnly.FromDateTime(DateTime.Now);

    public new static App Current => (App)Application.Current;

    public App(bool startHidden, EventWaitHandle show)
    {
        _startHidden = startHidden;
        _show = show;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanDeck;component/Theme.xaml") });
        // a new version installs first (and restarts as it); otherwise the start goes on
        Updater.Start(this, Asked.Rest(e.Args), quiet: _startHidden, then: Begin);
    }

    private void Begin()
    {
        Ui.DarkTextMenus();
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write(args.Exception, "UI");
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Write(args.Exception, "Task"); args.SetObserved(); };
        SessionEnding += (_, _) =>
        {
            Stickies.Exiting = true;
            Stickies.SaveAll();
            Plan.Flush();
        };

        _window = new MainWindow();
        _window.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            _window.Hide();
            if (!_toldAboutTray)
            {
                _toldAboutTray = true;
                _tray?.ShowBalloonTip(3000, "PlanDeck is still running",
                    "Reminders keep coming. Click here for today, right-click to exit.", Forms.ToolTipIcon.None);
            }
        };

        CreateTray();
        _flyout = new TodayFlyout();
        _quick = new QuickAdd();
        try
        {
            _hotkey = new Hotkey(() => _quick?.Toggle());
            HotkeyWorks = _hotkey.Set(Store.Current.QuickKey);
        }
        catch (Exception ex) { Log.Write(ex, "Hotkey"); }

        Stickies.OpenAll();
        Phone.Server.Start();
        Asked.Watch(Dispatcher, args => QuickAdd.Save(args.ElementAtOrDefault(1) ?? "", string.Join(' ', args.Skip(2)), desktop: false));
        if (!_startHidden) ShowWindow();
        Updater.AfterStart(() => _window, quit: Quit);
        WatchForQuit();

        Plan.Changed += UpdateTray;
        UpdateTray();
        _clock.Tick += (_, _) => Tick();
        _clock.Start();
        Dispatcher.BeginInvoke(Tick, DispatcherPriority.ApplicationIdle);

        new Thread(() =>
        {
            while (true)
            {
                try { _show.WaitOne(); }
                catch (ObjectDisposedException) { return; }
                Dispatcher.BeginInvoke(ShowWindow);
            }
        }) { IsBackground = true, Name = "PlanDeck show" }.Start();
    }

    /// <summary>Every 15 seconds: shows reminders that came due, and redraws the pages when the day changed.</summary>
    private void Tick()
    {
        var now = DateTime.Now;
        try
        {
            var due = Reminders.Due(Plan.Data, now);
            Reminders.Shown(due, now);
            foreach (var r in due) ReminderWindow.Show(r);
        }
        catch (Exception e) { Log.Write(e, "Reminders"); }
        try { MorningSummary(now); }
        catch (Exception e) { Log.Write(e, "Morning summary"); }
        var today = DateOnly.FromDateTime(now);
        if (today != _day)
        {
            _day = today;
            _window?.Redraw();
            UpdateTray();
        }
    }

    /// <summary>
    /// Once a day at the chosen time (or when PlanDeck starts within three hours after it): a card with the day ahead, the
    /// events and the tasks due, overdue ones too.
    /// </summary>
    private static void MorningSummary(DateTime now)
    {
        var s = Store.Current;
        var today = DateOnly.FromDateTime(now);
        if (!s.MorningSummary || s.MorningShown == today || QuickParse.Time(s.MorningTime) is not { } at) return;
        var start = today.ToDateTime(at);
        if (now < start || now > start.AddHours(3)) return;
        Store.Update(x => x.MorningShown = today);
        var (title, detail) = Summary(now);
        ReminderWindow.Show(new Reminder("summary|" + today.ToString("yyyy-MM-dd"), title, detail, null, null, now));
    }

    /// <summary>"Today: 3 events, 2 tasks" and the first of them, one per line.</summary>
    public static (string Title, string Detail) Summary(DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var events = Plan.OnDay(today);
        var tasks = Plan.DueBy(today);
        var late = tasks.Count(t => t.Due < today);
        var parts = new List<string>();
        if (events.Count > 0) parts.Add(events.Count == 1 ? "1 event" : $"{events.Count} events");
        if (tasks.Count > 0) parts.Add(tasks.Count == 1 ? "1 task" : $"{tasks.Count} tasks");
        var title = parts.Count == 0 ? "Good morning: nothing planned today" : "Good morning: " + string.Join(", ", parts) + " today";
        var lines = events.Take(4).Select(o => (o.AllDay ? "All day" : Text.Time(o.Start)) + "  " + o.Event.Title)
            .Concat(tasks.Take(4).Select(t => (t.Due < today ? "Overdue  " : "Task  ") + t.Title)).ToList();
        if (late > 0 && lines.Count == 0) lines.Add(late == 1 ? "1 task is overdue" : $"{late} tasks are overdue");
        return (title, lines.Count == 0 ? Text.Day(today, now) + ", " + today.ToString("d MMMM") : string.Join("\n", lines));
    }

    private void CreateTray()
    {
        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/icon.ico"))!.Stream;
        var menu = new Forms.ContextMenuStrip();
        TrayMenu.Style(menu);
        menu.Items.Add(TrayMenu.Item("Open PlanDeck", TrayMenu.OpenGlyph, (_, _) => ShowWindow()));
        menu.Items.Add(TrayMenu.Item("Today", TrayMenu.TodayGlyph, (_, _) => _flyout?.Toggle()));
        menu.Items.Add(TrayMenu.Separator());
        menu.Items.Add(TrayMenu.Item("Quick add", TrayMenu.AddGlyph, (_, _) => _quick?.Open()));
        menu.Items.Add(TrayMenu.Item("New sticky note", TrayMenu.NoteGlyph, (_, _) => Stickies.New()));
        menu.Items.Add(TrayMenu.Item("New task", TrayMenu.TaskGlyph, (_, _) => _quick?.Open("Task")));
        menu.Items.Add(TrayMenu.Item("New event", TrayMenu.CalendarGlyph, (_, _) => _quick?.Open("Event")));
        menu.Items.Add(TrayMenu.Separator());
        menu.Items.Add(TrayMenu.Item("Exit", TrayMenu.ExitGlyph, (_, _) => Quit()));
        TrayMenu.Fit(menu);
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize),
            Text = "PlanDeck",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left) _flyout?.Toggle();
        };
        _tray.BalloonTipClicked += (_, _) => _flyout?.Toggle();
    }

    /// <summary>The tray icon's tooltip: what today holds (Windows allows 127 characters).</summary>
    private void UpdateTray()
    {
        if (_tray is null) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var now = DateTime.Now;
        var events = Plan.OnDay(today);
        var tasks = Plan.DueBy(today);
        var lines = new List<string> { "PlanDeck · " + DateTime.Now.ToString("ddd d MMM") };
        var next = events.FirstOrDefault(o => !o.AllDay && o.End > now);
        if (next.Event is not null) lines.Add(next.Start <= now ? $"Now: {next.Event.Title}" : $"Next: {Text.Time(next.Start)} {next.Event.Title}");
        var counts = new List<string>();
        if (events.Count > 0) counts.Add(events.Count == 1 ? "1 event" : $"{events.Count} events");
        if (tasks.Count > 0) counts.Add(tasks.Count == 1 ? "1 task due" : $"{tasks.Count} tasks due");
        lines.Add(counts.Count > 0 ? string.Join(", ", counts) + " today" : "Nothing planned today");
        var text = string.Join("\n", lines);
        _tray.Text = text.Length > 127 ? text[..126] + "…" : text;
    }

    /// <summary>"PlanDeck.exe --quit" leaves a request file: exit when it appears.</summary>
    private void WatchForQuit()
    {
        try
        {
            try { File.Delete(Paths.QuitRequest); } catch { }
            _quitWatcher = new FileSystemWatcher(Paths.Data, "*.request") { EnableRaisingEvents = true };
            void Seen(object _, FileSystemEventArgs e) => Dispatcher.BeginInvoke(() =>
            {
                if (!_exiting && string.Equals(e.FullPath, Paths.QuitRequest, StringComparison.OrdinalIgnoreCase)) Quit();
            });
            _quitWatcher.Created += Seen;
            _quitWatcher.Changed += Seen;
        }
        catch (Exception e) { Log.Write(e, "Quit watcher"); }
    }

    public void ShowWindow()
    {
        if (_window is null || _exiting) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Opens the window on a page ("Today", "Calendar", "Tasks", "Notes"), and on a day or item when given.</summary>
    public void ShowPage(string page, DateOnly? day = null, string? id = null)
    {
        ShowWindow();
        _window?.Go(page, day, id);
    }

    public MainWindow? Window => _window;

    /// <summary>Opens Quick add (on a kind when given: "Task", "Note", "Event").</summary>
    public void OpenQuickAdd(string? kind = null) => _quick?.Open(kind);

    /// <summary>The Quick add key combination is listened for (false: another app owns it).</summary>
    public static bool HotkeyWorks { get; private set; }

    /// <summary>Listens for another Quick add combination (Settings). False when another app owns it.</summary>
    public static bool SetHotkey(string name)
    {
        if (Current._hotkey is null) return false;
        HotkeyWorks = Current._hotkey.Set(name);
        return HotkeyWorks;
    }

    public void Quit()
    {
        _exiting = true;
        Stickies.Exiting = true;
        _clock.Stop();
        Stickies.SaveAll();
        Plan.Flush();
        _hotkey?.Dispose();
        Phone.Server.Stop();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Plan.Flush();
        base.OnExit(e);
    }

    /// <summary>Gives a window Windows' dark title bar.</summary>
    public static void DarkTitleBar(Window window) =>
        window.SourceInitialized += (_, _) => Native.DarkTitleBar(new System.Windows.Interop.WindowInteropHelper(window).Handle);

    // ---------- start with Windows (HKCU Run, "--tray") ----------

    public static bool StartsWithWindows
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue("PlanDeck") is string;
            }
            catch { return false; }
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value && Environment.ProcessPath is { } exe) key.SetValue("PlanDeck", $"\"{exe}\" --tray");
                else key.DeleteValue("PlanDeck", throwOnMissingValue: false);
            }
            catch (Exception e) { Log.Write(e, "Start with Windows"); }
        }
    }
}
