using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// PlanDeck's window: the pages on the left (Today, Calendar, Tasks with its lists, Notes, Settings), the page on the right.
/// Every page is drawn again from the data when something changes (cheap: a person's notes, tasks and events).
/// </summary>
internal sealed partial class MainWindow : Window
{
    private readonly Grid _right = new();
    private readonly StackPanel _nav = new() { Margin = new Thickness(10, 0, 10, 10) };
    private string _page = "Today";
    private readonly System.Windows.Threading.DispatcherTimer _redrawSoon = new() { Interval = TimeSpan.FromMilliseconds(60) };

    public MainWindow()
    {
        Title = "PlanDeck";
        Width = 1180;
        Height = 800;
        MinWidth = 820;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.R("Bg");
        Foreground = Ui.R("Text");
        FontFamily = new FontFamily("Segoe UI");
        UseLayoutRounding = true;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/icon.ico"));
        App.DarkTitleBar(this);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var sidebar = new Border { Background = Ui.R("Panel"), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 0, 1, 0), Child = Sidebar() };
        body.Children.Add(sidebar);
        Grid.SetColumn(_right, 1);
        body.Children.Add(_right);
        Content = body;

        _page = Store.Current.Page is "Today" or "Calendar" or "Tasks" or "Notes" ? Store.Current.Page : "Today";
        _taskList = Store.Current.TaskList;
        _calendarView = Store.Current.CalendarView is "Agenda" or "Week" or "Year" ? Store.Current.CalendarView : "Month";
        Plan.Changed += () => { _redrawSoon.Stop(); _redrawSoon.Start(); };
        _redrawSoon.Tick += (_, _) =>
        {
            _redrawSoon.Stop();
            Redraw();
        };
        Keys();
        Redraw();
    }

    private void Keys()
    {
        void Key(Key key, ModifierKeys mods, Action run) => InputBindings.Add(new KeyBinding(new Command(run), key, mods));
        Key(System.Windows.Input.Key.D1, ModifierKeys.Control, () => Go("Today"));
        Key(System.Windows.Input.Key.D2, ModifierKeys.Control, () => Go("Calendar"));
        Key(System.Windows.Input.Key.D3, ModifierKeys.Control, () => Go("Tasks"));
        Key(System.Windows.Input.Key.D4, ModifierKeys.Control, () => Go("Notes"));
        Key(System.Windows.Input.Key.N, ModifierKeys.Control, NewForPage);
        Key(System.Windows.Input.Key.F, ModifierKeys.Control, FocusSearch);
    }

    /// <summary>Ctrl+N: a new thing of the page's kind.</summary>
    private void NewForPage()
    {
        switch (_page)
        {
            case "Calendar": NewEvent(_selectedDay); break;
            case "Notes": NewNote(); break;
            default: FocusAddTask(); break;
        }
    }

    /// <summary>Goes to a page (and a day or an item on it).</summary>
    public void Go(string page, DateOnly? day = null, string? id = null)
    {
        _page = page;
        if (day is { } d)
        {
            _selectedDay = d;
            _month = new DateOnly(d.Year, d.Month, 1);
        }
        if (page == "Notes" && id is not null) _openNote = id;
        if (page == "Tasks" && id is not null && Plan.Data.Tasks.FirstOrDefault(t => t.Id == id) is { } task) _taskList = task.ListId;
        Store.Update(s => s.Page = page is "Settings" ? s.Page : page);
        Redraw();
    }

    /// <summary>Draws the side bar's buttons and the page again.</summary>
    public void Redraw()
    {
        SaveNoteNow();
        FillNav();
        _right.Children.Clear();
        UIElement page;
        try
        {
            page = _page switch
            {
                "Calendar" => CalendarPage(),
                "Tasks" => TasksPage(),
                "Notes" => NotesPage(),
                "Settings" => SettingsPage(),
                _ => TodayPage()
            };
        }
        catch (Exception e)
        {
            // a page that can't be drawn says so (and the log has why), instead of staying empty
            Log.Write(e, "Page " + _page);
            page = Page(_page, Ui.Muted("This page couldn't be shown: " + e.Message + " (details in error.log in the data folder).", 14));
        }
        _right.Children.Add(page);
        if (_refocusAddTask)
        {
            _refocusAddTask = false;
            Dispatcher.BeginInvoke(() => _addTaskBox?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    // ---------- the left side ----------

    private UIElement Sidebar()
    {
        var dock = new DockPanel();
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 18, 12, 18) };
        title.Children.Add(new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/icon-256.png")), Width = 28, Height = 28 });
        title.Children.Add(new TextBlock { Text = "PlanDeck", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(title, Dock.Top);
        dock.Children.Add(title);

        var bottom = new StackPanel { Margin = new Thickness(10, 8, 10, 12) };
        _settingsButton = NavButton("", "Settings", () => Go("Settings"), false);
        bottom.Children.Add(_settingsButton);
        var version = Ui.Muted("PlanDeck " + App.VersionText + "  ·  nothing leaves your home", 11.5, new Thickness(12, 8, 0, 0));
        bottom.Children.Add(version);
        var bottomBorder = new Border { BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Child = bottom };
        DockPanel.SetDock(bottomBorder, Dock.Bottom);
        dock.Children.Add(bottomBorder);
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _nav });
        return dock;
    }

    private Button? _settingsButton;

    private void FillNav()
    {
        _nav.Children.Clear();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var dueCount = Plan.DueBy(today).Count;
        _nav.Children.Add(NavButton("", "Today", () => Go("Today"), _page == "Today", dueCount > 0 ? dueCount.ToString() : null));
        _nav.Children.Add(NavButton("", "Calendar", () => Go("Calendar"), _page == "Calendar"));
        _nav.Children.Add(NavButton("", "Tasks", () => { _taskList = SmartAll; Go("Tasks"); }, _page == "Tasks" && _taskList == SmartAll));

        // the task lists, under Tasks
        var lists = new StackPanel { Margin = new Thickness(18, 0, 0, 4) };
        void ListButton(string id, string glyph, string name, int count)
        {
            var b = NavButton(glyph, name, () => { _taskList = id; Go("Tasks"); }, _page == "Tasks" && _taskList == id, count > 0 ? count.ToString() : null, small: true);
            if (id.Length > 0 && !id.StartsWith('*')) b.ContextMenu = ListMenu(id);
            lists.Children.Add(b);
        }
        var open = Plan.Data.Tasks.Where(t => !t.Done).ToList();
        ListButton(SmartImportant, "", "Important", open.Count(t => t.Important));
        ListButton(SmartPlanned, "", "Planned", open.Count(t => t.Due is not null));
        foreach (var list in Plan.Data.Lists) ListButton(list.Id, "", list.Name, open.Count(t => t.ListId == list.Id));
        var add = new Button { Content = Ui.IconText("", "New list", Ui.R("Muted"), 12.5), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 6, 12, 6), Background = Brushes.Transparent };
        Ui.AutomationName(add, "New list");
        add.Click += (_, _) => NewList();
        lists.Children.Add(add);
        _nav.Children.Add(lists);

        var notes = Plan.Data.Notes.Count;
        _nav.Children.Add(NavButton("", "Notes", () => Go("Notes"), _page == "Notes", notes > 0 ? notes.ToString() : null));
        if (_settingsButton is not null) _settingsButton.Background = _page == "Settings" ? Ui.R("Card") : Brushes.Transparent;
    }

    /// <summary>A page's button: icon, name and a count on the right.</summary>
    private static Button NavButton(string glyph, string label, Action click, bool current, string? count = null, bool small = false)
    {
        var row = new DockPanel();
        if (count is not null)
        {
            var c = new TextBlock { Text = count, FontSize = 12, Foreground = Ui.R("Muted"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(c, Dock.Right);
            row.Children.Add(c);
        }
        var icon = Ui.Glyph(glyph, small ? 13 : 15, current ? Ui.R("Text") : Ui.R("Muted"));
        icon.Width = 22;
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = label, FontSize = small ? 13 : 14, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var b = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = small ? new Thickness(12, 6, 12, 6) : new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 2),
            Background = current ? Ui.R("Card") : Brushes.Transparent
        };
        Ui.AutomationName(b, label);
        b.Click += (_, _) => click();
        return b;
    }

    // ---------- shared page pieces ----------

    /// <summary>A page: a title row (with buttons on the right), then its content, scrolling when <paramref name="scroll"/>.</summary>
    private static UIElement Page(string title, UIElement content, bool scroll = true, params UIElement[] buttons)
    {
        var dock = new DockPanel { Margin = new Thickness(32, 24, 32, 0) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in buttons)
        {
            if (b is FrameworkElement fe) fe.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(b);
        }
        DockPanel.SetDock(right, Dock.Right);
        head.Children.Add(right);
        head.Children.Add(Ui.PageTitle(title));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        // a page with a greatest width keeps to the left, under its title, and narrows with the window
        if (content is FrameworkElement { MaxWidth: < double.PositiveInfinity } narrow)
        {
            var column = new Grid();
            column.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = narrow.MaxWidth });
            column.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) });
            narrow.MaxWidth = double.PositiveInfinity;
            narrow.HorizontalAlignment = HorizontalAlignment.Stretch;
            column.Children.Add(narrow);
            content = column;
        }
        if (scroll)
        {
            if (content is FrameworkElement f) f.Margin = new Thickness(0, 0, 0, 28);
            dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content });
        }
        else
        {
            if (content is FrameworkElement f) f.Margin = new Thickness(0, 0, 0, 24);
            dock.Children.Add(content);
        }
        return dock;
    }

    private static Button AccentButton(string glyph, string text, Action click)
    {
        var b = new Button { Content = Ui.IconText(glyph, text, Brushes.White, 13), Style = Ui.S("AccentButton"), Padding = new Thickness(14, 8, 14, 8) };
        Ui.AutomationName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    private static Button PlainButton(string glyph, string text, Action click)
    {
        var b = new Button { Content = Ui.IconText(glyph, text, null, 13), Padding = new Thickness(12, 8, 12, 8) };
        Ui.AutomationName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A section heading inside a page ("Overdue", "Today", "Completed").</summary>
    private static TextBlock Section(string text, Brush? brush = null) => new()
    {
        Text = text,
        FontSize = 13,
        FontWeight = FontWeights.SemiBold,
        Foreground = brush ?? Ui.R("Muted"),
        Margin = new Thickness(2, 18, 0, 8)
    };

    private void FocusSearch()
    {
        if (_page == "Notes") _noteSearch?.Focus();
        else if (_page != "Settings")
        {
            Go("Notes");
            _noteSearch?.Focus();
        }
    }

    private static void OpenFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write(e, "Open folder"); }
    }
}
