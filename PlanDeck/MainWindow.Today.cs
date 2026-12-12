using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>The Today page: today's events and the next few days', the tasks due (overdue first), and the pinned notes.</summary>
internal sealed partial class MainWindow
{
    private TextBox? _addTaskBox;
    private bool _refocusAddTask;

    private UIElement TodayPage()
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });

        // left: the day's events, then the coming week's
        var left = new StackPanel();
        left.Children.Add(Ui.Muted(now.ToString("dddd d MMMM yyyy"), 14, new Thickness(2, 0, 0, 4)));
        left.Children.Add(Section("Schedule"));
        var events = Plan.OnDay(today);
        if (events.Count == 0) left.Children.Add(Rows.Empty("Nothing on the calendar today."));
        foreach (var o in events) left.Children.Add(Rows.Event(o, now, () => OpenEvent(o)));
        var add = PlainButton("", "New event", () => NewEvent(today));
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 6, 0, 0);
        left.Children.Add(add);

        var soon = Plan.Between(today.AddDays(1).ToDateTime(TimeOnly.MinValue), today.AddDays(8).ToDateTime(TimeOnly.MinValue))
            .Where(o => DateOnly.FromDateTime(o.Start) > today && !Routine(o.Event)).Take(8).ToList();
        if (soon.Count > 0)
        {
            left.Children.Add(Section("Coming up"));
            foreach (var o in soon) left.Children.Add(Rows.Event(o, now, () => OpenEvent(o), withDay: true));
        }

        // right: tasks due, then pinned notes
        var right = new StackPanel();
        right.Children.Add(AddTaskBox("Add a task for today", today, Plan.Data.Lists[0].Id));
        var due = Plan.DueBy(today);
        var overdue = due.Where(t => t.Due < today).ToList();
        var todays = due.Where(t => t.Due == today).ToList();
        if (overdue.Count > 0)
        {
            right.Children.Add(Section("Overdue", Ui.R("Danger")));
            foreach (var t in overdue) right.Children.Add(Rows.Task(t, now, () => OpenTask(t)));
        }
        right.Children.Add(Section("Due today"));
        if (todays.Count == 0) right.Children.Add(Rows.Empty(overdue.Count == 0 ? "No tasks due today." : "Nothing else due today."));
        foreach (var t in todays) right.Children.Add(Rows.Task(t, now, () => OpenTask(t)));
        var doneToday = Plan.Data.Tasks.Where(t => t.Done && t.DoneAt is { } d && DateOnly.FromDateTime(d) == today).ToList();
        if (doneToday.Count > 0) right.Children.Add(Ui.Muted($"Done today: {doneToday.Count}", 12.5, new Thickness(4, 6, 0, 0)));

        var pinned = Plan.Data.Notes.Where(n => n.Pinned).OrderByDescending(n => n.Updated).ToList();
        if (pinned.Count > 0)
        {
            right.Children.Add(Section("Pinned notes"));
            var wrap = new WrapPanel();
            foreach (var n in pinned) wrap.Children.Add(NoteCard(n, 196, 120));
            right.Children.Add(wrap);
        }

        columns.Children.Add(left);
        Grid.SetColumn(right, 2);
        columns.Children.Add(right);
        return Page(Greeting(now), columns, true, AccentButton("", "Quick add", () => App.Current.OpenQuickAdd()));
    }

    /// <summary>An event that happens most days (daily, or on 3 or more days a week): left out of Coming up, it would fill it.</summary>
    private static bool Routine(CalEvent e) =>
        e.Repeat is { } r && Math.Max(1, r.Interval) == 1 && (r.Every == Frequency.Daily || (r.Every == Frequency.Weekly && r.Days.Count >= 3));

    private static string Greeting(DateTime now) => now.Hour switch
    {
        < 5 => "Good night",
        < 12 => "Good morning",
        < 18 => "Good afternoon",
        _ => "Good evening"
    };

    /// <summary>
    /// The "Add a task" box: Enter adds it to <paramref name="listId"/>. A day or time in the text is used ("call Nick fri 5pm"),
    /// else <paramref name="due"/>.
    /// </summary>
    private Grid AddTaskBox(string hint, DateOnly? due, string listId, bool important = false)
    {
        var box = new TextBox { FontSize = 14, Padding = new Thickness(16, 5, 8, 5) };
        _addTaskBox = box;
        var grid = Ui.HintBox(box, hint, 33);
        var plus = Ui.Glyph("", 13);
        plus.Margin = new Thickness(13, 0, 0, 0);
        plus.IsHitTestVisible = false;
        plus.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(plus);
        grid.Margin = new Thickness(0, 0, 0, 4);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { box.Clear(); e.Handled = true; }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var text = box.Text.Trim();
            if (text.Length == 0) return;
            var p = QuickParse.Parse(text, DateTime.Now);
            var task = new TaskItem
            {
                Title = p.Title.Length > 0 ? p.Title : text,
                ListId = listId,
                Due = p.Date ?? due,
                RemindAt = p.Start,
                Important = important
            };
            Plan.Change(d => d.Tasks.Add(task));
            _refocusAddTask = true;   // the page is drawn again: its new box gets the cursor back
        };
        return grid;
    }

    private void FocusAddTask()
    {
        if (_page is not ("Today" or "Tasks")) Go("Today");
        _addTaskBox?.Focus();
    }
}
