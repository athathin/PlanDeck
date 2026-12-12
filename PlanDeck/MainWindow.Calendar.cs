using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// The Calendar page: a week (MainWindow.Week.cs), a month (each day shows its first events; click a day to see it on the
/// right, double-click to add one), a year (MainWindow.Year.cs) or an agenda of the coming weeks. Import reads a Google Calendar export.
/// </summary>
internal sealed partial class MainWindow
{
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateOnly _selectedDay = DateOnly.FromDateTime(DateTime.Today);
    private string _calendarView = "Month";
    private int _agendaDays = 60;

    private UIElement CalendarPage()
    {
        var views = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var v in new[] { "Week", "Month", "Year", "Agenda" })
        {
            var b = new Button { Content = v, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 4, 0), Background = _calendarView == v ? Ui.R("Card") : Brushes.Transparent };
            Ui.AutomationName(b, v + " view");
            b.Click += (_, _) => SetCalendarView(v);
            views.Children.Add(b);
        }
        var import = PlainButton("", "Import", ImportCalendar);
        import.ToolTip = "Bring in a calendar file (.ics or Google's .zip export)";
        var add = AccentButton("", "New event", () => NewEvent(_selectedDay));
        var nav = _calendarView switch
        {
            "Week" => CalendarNav("week", n =>
            {
                _selectedDay = _selectedDay.AddDays(7 * n);
                _month = new DateOnly(_selectedDay.Year, _selectedDay.Month, 1);
            }),
            "Year" => CalendarNav("year", n => _month = _month.AddYears(n)),
            "Month" => CalendarNav("month", n => _month = _month.AddMonths(n)),
            _ => null
        };
        UIElement[] buttons = nav is null ? [views, import, add] : [nav, views, import, add];
        return _calendarView switch
        {
            "Agenda" => Page("Calendar", Agenda(), true, buttons),
            "Week" => Page("Calendar", Week(), false, buttons),
            "Year" => Page("Calendar", Year(), false, buttons),
            _ => Page("Calendar", Month(), false, buttons)
        };
    }

    // ---------- month ----------

    private UIElement Month()
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var mondayFirst = Store.Current.MondayFirst;

        var outer = new Grid();
        outer.ColumnDefinitions.Add(new ColumnDefinition());
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });

        var left = new DockPanel { Margin = new Thickness(0, 0, 18, 0) };
        left.Children.Add(CalendarHead(_month.ToString("MMMM yyyy")));

        var names = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 4) };
        for (var i = 0; i < 7; i++)
            names.Children.Add(new TextBlock { Text = ((DayOfWeek)((i + (mondayFirst ? 1 : 0)) % 7)).ToString()[..3], FontSize = 12, Foreground = Ui.R("Muted"), Margin = new Thickness(8, 0, 0, 0) });
        DockPanel.SetDock(names, Dock.Top);
        left.Children.Add(names);

        var offset = mondayFirst ? Repeats.MondayFirst(_month.DayOfWeek) : (int)_month.DayOfWeek;
        var first = _month.AddDays(-offset);
        var weeks = (offset + DateTime.DaysInMonth(_month.Year, _month.Month) + 6) / 7;
        var all = Plan.Between(first.ToDateTime(TimeOnly.MinValue), first.AddDays(7 * weeks).ToDateTime(TimeOnly.MinValue));
        var dueTasks = Plan.Data.Tasks.Where(t => !t.Done && t.Due is not null).GroupBy(t => t.Due!.Value).ToDictionary(g => g.Key, g => g.Count());

        var grid = new UniformGrid { Columns = 7, Rows = weeks };
        for (var i = 0; i < 7 * weeks; i++)
        {
            var day = first.AddDays(i);
            var start = day.ToDateTime(TimeOnly.MinValue);
            var onDay = all.Where(o => o.Start < start.AddDays(1) && (o.End > start || o.Start == start)).OrderBy(o => !o.AllDay).ThenBy(o => o.Start).ToList();
            grid.Children.Add(DayCell(day, onDay, dueTasks.GetValueOrDefault(day), today));
        }
        left.Children.Add(grid);
        outer.Children.Add(left);

        var side = DayPanel(_selectedDay, now);
        Grid.SetColumn(side, 1);
        outer.Children.Add(side);

        // the mouse wheel turns the months
        left.PreviewMouseWheel += (_, e) =>
        {
            _month = _month.AddMonths(e.Delta > 0 ? -1 : 1);
            e.Handled = true;
            Redraw();
        };
        return outer;
    }

    private Border DayCell(DateOnly day, List<Occurrence> events, int tasks, DateOnly today)
    {
        var inMonth = day.Month == _month.Month;
        var selected = day == _selectedDay;
        var panel = new StackPanel();
        var number = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(6, 1, 6, 1),
            CornerRadius = new CornerRadius(9),
            Background = day == today ? Ui.R("Accent") : Brushes.Transparent,
            Margin = new Thickness(0, 0, 0, 3),
            Child = new TextBlock
            {
                Text = day.Day == 1 ? day.ToString("d MMM") : day.Day.ToString(),
                FontSize = 12.5,
                FontWeight = day == today ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = day == today ? Brushes.White : inMonth ? Ui.R("Text") : Ui.R("Muted")
            }
        };
        var top = new DockPanel();
        if (tasks > 0)
        {
            var t = new TextBlock { FontSize = 10.5, Foreground = Ui.R("Muted"), VerticalAlignment = VerticalAlignment.Center, ToolTip = tasks == 1 ? "1 task due" : $"{tasks} tasks due" };
            t.Inlines.Add(new System.Windows.Documents.Run("") { FontFamily = Ui.Icons });
            t.Inlines.Add(new System.Windows.Documents.Run(" " + tasks) { FontFamily = new FontFamily("Segoe UI") });
            DockPanel.SetDock(t, Dock.Right);
            top.Children.Add(t);
        }
        top.Children.Add(number);
        panel.Children.Add(top);
        const int shown = 3;
        foreach (var o in events.Take(events.Count > shown + 1 ? shown : shown + 1))
            panel.Children.Add(Chip(o, day));
        if (events.Count > shown + 1)
            panel.Children.Add(new TextBlock { Text = $"+{events.Count - shown} more", FontSize = 11.5, Foreground = Ui.R("Muted"), Margin = new Thickness(4, 1, 0, 0) });

        var cell = new Border
        {
            BorderBrush = selected ? Ui.R("Accent") : Ui.R("Line"),
            BorderThickness = new Thickness(selected ? 1.5 : 0.5),
            Background = inMonth ? Ui.R("Panel") : Ui.R("Bg"),
            Padding = new Thickness(5, 4, 5, 4),
            Margin = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            Child = panel,
            Cursor = Cursors.Hand
        };
        Ui.AutomationName(cell, "Day " + day.ToString("d MMMM yyyy"));
        cell.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) NewEvent(day);
            else
            {
                _selectedDay = day;
                if (day.Month != _month.Month) _month = new DateOnly(day.Year, day.Month, 1);
                Redraw();
            }
            e.Handled = true;
        };
        cell.MouseEnter += (_, _) => { if (!selected) cell.BorderBrush = Ui.R("Muted"); };
        cell.MouseLeave += (_, _) => { if (!selected) cell.BorderBrush = Ui.R("Line"); };
        return cell;
    }

    /// <summary>An event's line in a day of the month: a colored block for all-day ones, a dot and the time for the rest.</summary>
    private Border Chip(Occurrence o, DateOnly day)
    {
        var e = o.Event;
        var allDay = o.AllDay || o.End - o.Start >= TimeSpan.FromDays(1);
        var row = new DockPanel();
        if (!allDay)
        {
            var dot = Ui.Dot(e.Color, 7);
            dot.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(dot);
            if (DateOnly.FromDateTime(o.Start) == day)
                row.Children.Add(new TextBlock { Text = Text.Short(o.Start) + " ", FontSize = 11.5, Foreground = Ui.R("Muted") });
        }
        row.Children.Add(new TextBlock { Text = e.Title, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = allDay ? Brushes.White : Ui.R("Text") });
        var chip = new Border
        {
            Child = row,
            Padding = new Thickness(allDay ? 5 : 3, 1, 3, 1),
            Margin = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(4),
            Background = allDay ? Ui.Tint(e.Color) : Brushes.Transparent,
            BorderBrush = allDay ? Ui.Strong(e.Color) : null,
            BorderThickness = new Thickness(allDay ? 2 : 0, 0, 0, 0),
            ToolTip = $"{e.Title}\n{(o.AllDay ? "All day" : Text.Span(o.Start, o.End))}{(e.Location.Length > 0 ? "\n" + e.Location : "")}"
        };
        chip.MouseLeftButtonDown += (_, ev) =>
        {
            if (ev.ClickCount == 1)
            {
                ev.Handled = true;
                OpenEvent(o);
            }
        };
        return chip;
    }

    /// <summary>The chosen day on the right: its events, the tasks due on it, and New event.</summary>
    private UIElement DayPanel(DateOnly day, DateTime now)
    {
        var panel = new StackPanel();
        panel.Children.Add(Ui.Heading(Text.Day(day, now) is var d && d.Length < 10 ? d + ", " + day.ToString("d MMMM") : day.ToString("dddd d MMMM"), 16));
        if (day.Year != now.Year) panel.Children.Add(Ui.Muted(day.Year.ToString(), 12.5));
        var events = Plan.OnDay(day);
        panel.Children.Add(Section("Events"));
        if (events.Count == 0) panel.Children.Add(Rows.Empty("No events."));
        foreach (var o in events) panel.Children.Add(Rows.Event(o, now, () => OpenEvent(o)));
        var add = PlainButton("", "New event on this day", () => NewEvent(day));
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(add);
        var tasks = Plan.Data.Tasks.Where(t => t.Due == day && !t.Done).ToList();
        if (tasks.Count > 0)
        {
            panel.Children.Add(Section("Tasks due"));
            foreach (var t in tasks) panel.Children.Add(Rows.Task(t, now, () => OpenTask(t)));
        }
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
    }

    /// <summary>A view's title (what Previous / Next above step through), docked on top.</summary>
    private static TextBlock CalendarHead(string title)
    {
        var head = Ui.Heading(title, 18);
        head.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(head, Dock.Top);
        return head;
    }

    /// <summary>Previous / Today / Next for the week, month or year shown (next to the view buttons, so they read as "another week").</summary>
    private StackPanel CalendarNav(string unit, Action<int> step)
    {
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
        nav.Children.Add(Ui.IconButton("\uE76B", "Previous " + unit, () => { step(-1); Redraw(); }, 12));
        var todayButton = new Button { Content = "Today", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(4, 0, 4, 0) };
        Ui.AutomationName(todayButton, "Go to today");
        todayButton.Click += (_, _) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            _selectedDay = today;
            _month = new DateOnly(today.Year, today.Month, 1);
            Redraw();
        };
        nav.Children.Add(todayButton);
        nav.Children.Add(Ui.IconButton("\uE76C", "Next " + unit, () => { step(1); Redraw(); }, 12));
        return nav;
    }

    // ---------- agenda ----------

    private UIElement Agenda()
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var panel = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        var from = today.ToDateTime(TimeOnly.MinValue);
        var list = Plan.Between(from, from.AddDays(_agendaDays));
        if (list.Count == 0) panel.Children.Add(Rows.Empty($"Nothing in the next {_agendaDays} days."));
        foreach (var group in list.GroupBy(o => o.Start < from ? today : DateOnly.FromDateTime(o.Start)))
        {
            var h = Section(Text.Day(group.Key, now) is var dd && dd.Length < 10 ? dd + ", " + group.Key.ToString("ddd d MMMM") : group.Key.ToString("dddd d MMMM"), group.Key == today ? Ui.R("AccentHover") : null);
            panel.Children.Add(h);
            foreach (var o in group) panel.Children.Add(Rows.Event(o, now, () => OpenEvent(o)));
        }
        var more = new Button { Content = "Show more", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
        Ui.AutomationName(more, "Show more");
        more.Click += (_, _) => { _agendaDays += 90; Redraw(); };
        panel.Children.Add(more);
        return panel;
    }

    // ---------- events ----------

    private void NewEvent(DateOnly day) => NewEvent(day, null);

    private void NewEvent(DateOnly day, TimeOnly? at)
    {
        var now = DateTime.Now;
        // the next whole hour today, 9:00 on other days (or the hour clicked in the week)
        var start = at is { } t ? day.ToDateTime(t)
            : day == DateOnly.FromDateTime(now) && now.Hour < 23 ? day.ToDateTime(new TimeOnly(now.Hour + 1, 0)) : day.ToDateTime(new TimeOnly(9, 0));
        var e = new CalEvent { Start = start, End = start.AddHours(1), RemindMinutes = Store.Current.DefaultRemind, Color = "Purple" };
        if (EventDialog.Edit(this, e, null, isNew: true)) _selectedDay = DateOnly.FromDateTime(e.Start);
    }

    private void OpenEvent(Occurrence o) => EventDialog.Edit(this, o.Event, o.Start, isNew: false);

    private void ImportCalendar()
    {
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import a calendar",
            Filter = "Calendar files (*.ics, *.zip)|*.ics;*.zip|All files|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads"
        };
        if (pick.ShowDialog(this) != true) return;
        try
        {
            var events = Ics.ReadFile(pick.FileName, out var simplified);
            if (events.Count == 0)
            {
                Dialog.Tell(this, "No events found", "That file has no calendar events in it.");
                return;
            }
            ImportResult? result = null;
            Plan.Change(d => result = Ics.Apply(d, events, simplified));
            var r = result!;
            var text = $"{r.Added} new {(r.Added == 1 ? "event" : "events")}";
            if (r.Updated > 0) text += $", {r.Updated} updated (they were imported before)";
            text += ".";
            if (r.Simplified > 0) text += $" {r.Simplified} repeating {(r.Simplified == 1 ? "event has" : "events have")} a rule PlanDeck can't follow: only the first time was kept.";
            if (r.Skipped > 0) text += $" {r.Skipped} without a date were left out.";
            Dialog.Tell(this, "Calendar imported", text);
        }
        catch (Exception e)
        {
            Log.Write(e, "Import");
            Dialog.Tell(this, "Couldn't import", "That file couldn't be read as a calendar: " + e.Message);
        }
    }
}
