using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>Changes a task: title, list, due day, a reminder time on that day, repeat, important, notes; or deletes it.</summary>
internal sealed class TaskDialog : Window
{
    private readonly TaskItem _task;
    private readonly TextBox _title = new() { FontSize = 16, Padding = new Thickness(6, 5, 6, 5) };
    private readonly ComboBox _list = new() { Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DateField _due;
    private readonly CheckBox _remindOn;
    private readonly TimeBox _remindAt;
    private readonly ComboBox _repeat = new() { Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _important;
    private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, MaxHeight = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel _whenParts = new();
    private readonly StackPanel _steps = new();
    private readonly List<Step> _stepList;
    private List<Repeat?> _rules = [];

    public static void Edit(Window owner, TaskItem task) => new TaskDialog(owner, task).ShowDialog();

    private TaskDialog(Window owner, TaskItem t)
    {
        _task = t;
        _stepList = t.Steps.Select(s => new Step { Id = s.Id, Title = s.Title, Done = s.Done }).ToList();
        SizeToContent = SizeToContent.WidthAndHeight;
        _title.Text = t.Title;
        Ui.AutomationName(_title, "Task title");
        Ui.AutomationName(_list, "List");
        Ui.AutomationName(_repeat, "Repeat");
        Ui.AutomationName(_notes, "Task notes");
        var lists = Plan.Data.Lists;
        _list.ItemsSource = lists.Select(l => l.Name).ToList();
        _list.SelectedIndex = Math.Max(0, lists.FindIndex(l => l.Id == t.ListId));
        _due = new DateField(t.Due, "Due date", optional: true);
        _remindOn = Ui.Switch("Remind me at", t.RemindAt is not null, _ => ShowParts());
        _remindAt = new TimeBox(t.RemindAt ?? new TimeOnly(9, 0), "Reminder time") { Margin = new Thickness(12, 0, 0, 0) };
        _important = Ui.Switch("Important", t.Important, _ => { });
        _notes.Text = t.Notes;
        _due.Changed += () => { FillRepeat(CurrentRule()); ShowParts(); };

        var panel = new StackPanel { Width = 440 };
        panel.Children.Add(Ui.Heading("Task"));
        _title.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(_title);
        panel.Children.Add(Label("Steps"));
        panel.Children.Add(_steps);
        var addStep = new TextBox { FontSize = 13.5, Padding = new Thickness(6, 4, 6, 4) };
        var addBox = Ui.HintBox(addStep, "+  Add a step (Enter)");
        Ui.AutomationName(addStep, "Add a step");
        addStep.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || addStep.Text.Trim().Length == 0) return;
            _stepList.Add(new Step { Title = addStep.Text.Trim() });
            addStep.Clear();
            ShowSteps();
            e.Handled = true;
        };
        panel.Children.Add(addBox);
        ShowSteps();
        panel.Children.Add(Label("List"));
        panel.Children.Add(_list);
        panel.Children.Add(Label("Due"));
        panel.Children.Add(_due);
        _due.HorizontalAlignment = HorizontalAlignment.Left;
        var remindRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        remindRow.Children.Add(_remindOn);
        remindRow.Children.Add(_remindAt);
        _whenParts.Children.Add(remindRow);
        _whenParts.Children.Add(Label("Repeat"));
        _whenParts.Children.Add(_repeat);
        panel.Children.Add(_whenParts);
        _important.Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(_important);
        panel.Children.Add(Label("Notes"));
        panel.Children.Add(_notes);
        FillRepeat(t.Repeat);
        ShowParts();

        var (row, ok, _) = Dialog.Buttons("Save", "Cancel");
        ok.Click += (_, _) => Save();
        var delete = new Button { Content = "Delete", Style = Ui.S("DangerButton"), MinWidth = 84 };
        delete.Click += (_, _) =>
        {
            if (!Dialog.Confirm(this, "Delete this task?", $"\"{t.Title}\" will be gone for good.", "Delete")) return;
            Plan.Change(d => d.Tasks.Remove(t));
            DialogResult = true;
        };
        var bottom = new DockPanel { Margin = row.Margin };
        row.Margin = new Thickness(0);
        DockPanel.SetDock(delete, Dock.Left);
        bottom.Children.Add(delete);
        bottom.Children.Add(row);
        panel.Children.Add(bottom);

        Dialog.Card(this, owner, "Task", panel);
        Loaded += (_, _) => _title.Focus();
        _title.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
    }

    /// <summary>The steps: a tick box, the text (changed in place) and a remove button each.</summary>
    private void ShowSteps()
    {
        _steps.Children.Clear();
        foreach (var step in _stepList)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var check = new Button { Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0), Background = System.Windows.Media.Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            void Look()
            {
                check.Content = new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5),
                    BorderBrush = step.Done ? Ui.R("Accent") : Ui.R("Muted"),
                    Background = step.Done ? Ui.R("Accent") : System.Windows.Media.Brushes.Transparent,
                    Child = step.Done ? new TextBlock { Text = "\uE73E", FontFamily = Ui.Icons, FontSize = 10, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null
                };
                Ui.AutomationName(check, (step.Done ? "Step not done: " : "Step done: ") + step.Title);
            }
            Look();
            check.Click += (_, _) => { step.Done = !step.Done; Look(); };
            row.Children.Add(check);
            var remove = Ui.IconButton("\uE711", "Remove step", () => { _stepList.Remove(step); ShowSteps(); }, 10);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var text = new TextBox { Text = step.Title, FontSize = 13.5, Padding = new Thickness(4, 2, 4, 2) };
            Ui.AutomationName(text, "Step");
            text.TextChanged += (_, _) => step.Title = text.Text;
            row.Children.Add(text);
            _steps.Children.Add(row);
        }
    }

    private static TextBlock Label(string text) =>
        new() { Text = text, Foreground = Ui.R("Muted"), FontSize = 12.5, Margin = new Thickness(0, 12, 0, 5) };

    /// <summary>A reminder and a repeat need a due day: they show only with one.</summary>
    private void ShowParts()
    {
        _whenParts.Visibility = _due.Date is null ? Visibility.Collapsed : Visibility.Visible;
        _remindAt.IsEnabled = _remindOn.IsChecked == true;
    }

    private Repeat? CurrentRule() => _repeat.SelectedIndex >= 0 && _repeat.SelectedIndex < _rules.Count ? _rules[_repeat.SelectedIndex] : null;

    private void FillRepeat(Repeat? current)
    {
        var due = _due.Date ?? DateOnly.FromDateTime(DateTime.Today);
        var choices = new List<(string, Repeat?)>
        {
            ("Doesn't repeat", null),
            ("Every day", new Repeat { Every = Frequency.Daily }),
            ("Every weekday (Monday to Friday)", new Repeat { Every = Frequency.Weekly, Days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday] }),
            ($"Every week on {due:dddd}", new Repeat { Every = Frequency.Weekly }),
            ($"Every month on the {due.Day}", new Repeat { Every = Frequency.Monthly }),
            ($"Every year on {due:d MMMM}", new Repeat { Every = Frequency.Yearly })
        };
        var index = 0;
        if (current is { Every: not Frequency.None })
        {
            index = choices.FindIndex(c => c.Item2 is { } r && r.Every == current.Every && Math.Max(1, r.Interval) == Math.Max(1, current.Interval)
                && (r.Every != Frequency.Weekly || r.Days.Count == current.Days.Count || (r.Days.Count == 0 && current.Days.Count == 1)));
            if (index < 0)
            {
                choices.Add((Repeats.Describe(current), current.Clone()));
                index = choices.Count - 1;
            }
        }
        _rules = choices.Select(c => c.Item2).ToList();
        _repeat.ItemsSource = choices.Select(c => c.Item1).ToList();
        _repeat.SelectedIndex = index;
    }

    private void Save()
    {
        var t = _task;
        var title = _title.Text.Trim();
        if (title.Length == 0) return;
        var lists = Plan.Data.Lists;
        Plan.Change(_ =>
        {
            t.Title = title;
            t.ListId = lists[Math.Max(0, _list.SelectedIndex)].Id;
            t.Due = _due.Date;
            t.RemindAt = _due.Date is not null && _remindOn.IsChecked == true ? _remindAt.Time : null;
            t.Repeat = _due.Date is not null ? CurrentRule()?.Clone() : null;
            t.Important = _important.IsChecked == true;
            t.Notes = _notes.Text.Trim();
            t.Steps = _stepList.Where(s => s.Title.Trim().Length > 0).Select(s => new Step { Id = s.Id, Title = s.Title.Trim(), Done = s.Done }).ToList();
        });
        DialogResult = true;
    }
}
