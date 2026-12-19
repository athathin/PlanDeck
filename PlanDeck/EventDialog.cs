using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// Makes or changes an event: title, all day, start and end, repeat, reminder, color, place and notes. For one time of a repeating
/// event, Save asks whether the change is for that time only or the whole series; Delete asks the same.
/// </summary>
internal sealed class EventDialog : Window
{
    /// <summary>The reminder choices for timed events (minutes before; null = none).</summary>
    public static readonly int?[] RemindChoices = [null, 0, 5, 10, 15, 30, 60, 120, 1440];
    /// <summary>For all-day events: negative = minutes after midnight on the day, positive = before it.</summary>
    private static readonly int?[] AllDayRemindChoices = [null, -540, -480, 900, 2340];

    private readonly CalEvent _event;
    private readonly DateTime? _occurrence;
    private readonly bool _isNew;

    private readonly TextBox _title = new() { FontSize = 16, Padding = new Thickness(6, 5, 6, 5) };
    private readonly CheckBox _allDay;
    private readonly DateField _startDate, _endDate;
    private readonly TimeBox _startTime, _endTime;
    private readonly ComboBox _repeat = new() { Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DateField _until;
    private readonly ComboBox _remind = new() { Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _location = new();
    private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel _colors = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _untilRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
    private string _color;
    private List<(string Label, Repeat? Rule)> _repeatChoices = [];
    private int?[] _remindChoices = RemindChoices;
    private int _remindIndex = -1;   // the last real choice, to go back to when Custom… is cancelled
    private bool _filling;
    private bool _saved;
    /// <summary>How many of the repeat choices are the usual ones (after them: an imported rule of its own).</summary>
    private int _standardCount;

    /// <summary>Opens the editor; true when something was saved or deleted.</summary>
    public static bool Edit(Window owner, CalEvent e, DateTime? occurrence, bool isNew)
    {
        if (Holidays.IsHoliday(e))
        {
            Dialog.Tell(owner, e.Title, $"A public holiday ({Holidays.Countries.FirstOrDefault(c => c.Code == Holidays.Country).Name}). Settings › Calendar picks the country, or none.");
            return false;
        }
        var d = new EventDialog(owner, e, occurrence, isNew);
        d.ShowDialog();
        return d._saved;
    }

    private EventDialog(Window owner, CalEvent e, DateTime? occurrence, bool isNew)
    {
        _event = e;
        _occurrence = occurrence;
        _isNew = isNew;
        _color = e.Color;
        SizeToContent = SizeToContent.WidthAndHeight;

        var start = occurrence ?? e.Start;
        var end = start + e.Length;
        var allDayEnd = e.AllDay ? end.AddDays(-1) : end;   // all-day events show their last day, not the day after
        _title.Text = e.Title;
        Ui.AutomationName(_title, "Event title");
        _allDay = Ui.Switch("All day", e.AllDay, _ => AllDayChanged());
        _startDate = new DateField(DateOnly.FromDateTime(start), "Start date");
        _startTime = new TimeBox(TimeOnly.FromDateTime(start), "Start time");
        _endDate = new DateField(DateOnly.FromDateTime(allDayEnd < start ? start : allDayEnd), "End date");
        _endTime = new TimeBox(TimeOnly.FromDateTime(end), "End time");
        _until = new DateField(e.Repeat?.Until, "Repeat until", optional: true, empty: "Forever");
        _location.Text = e.Location;
        _notes.Text = e.Notes;
        Ui.AutomationName(_location, "Place");
        Ui.AutomationName(_notes, "Event notes");
        Ui.AutomationName(_repeat, "Repeat");
        Ui.AutomationName(_remind, "Reminder");
        _remind.SelectionChanged += (_, _) =>
        {
            if (_filling) return;
            if (_remind.SelectedIndex != _remindChoices.Length)
            {
                _remindIndex = _remind.SelectedIndex;
                return;
            }
            // "Custom…": asked once the list has closed
            Dispatcher.BeginInvoke(() =>
            {
                var was = _remindIndex >= 0 && _remindIndex < _remindChoices.Length ? _remindChoices[_remindIndex] : null;
                if (CustomReminder.Ask(this, was, _allDay.IsChecked == true) is { } picked) FillRemind(picked);
                else FillRemind(was);
            });
        };

        // moving the start keeps the length: the end moves with it
        var lastStart = StartValue();
        void StartMoved()
        {
            var now = StartValue();
            var shift = now - lastStart;
            lastStart = now;
            if (_allDay.IsChecked == true) _endDate.Date = _endDate.Date?.AddDays((int)shift.TotalDays);
            else
            {
                var newEnd = EndValue() + shift;
                _endDate.Date = DateOnly.FromDateTime(newEnd);
                _endTime.Time = TimeOnly.FromDateTime(newEnd);
            }
            // the same kind of repeat, for the new day ("every week on Friday" when the start moves to a Friday)
            var index = _repeat.SelectedIndex;
            if (index < _standardCount)
            {
                FillRepeat(null);
                _repeat.SelectedIndex = index == 8 && _standardCount < 9 ? 6 : Math.Min(index, _standardCount - 1);
            }
            else FillRepeat(CurrentRule());
        }
        _startDate.Changed += StartMoved;
        _startTime.Changed += StartMoved;

        var panel = new StackPanel { Width = 470 };
        panel.Children.Add(Ui.Heading(isNew ? "New event" : "Event"));
        panel.Children.Add(Spaced(_title, 12));
        panel.Children.Add(Spaced(_allDay, 12));
        var when = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        when.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        when.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        when.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        when.RowDefinitions.Add(new RowDefinition());
        when.RowDefinitions.Add(new RowDefinition());
        Place(when, Label("Starts"), 0, 0);
        Place(when, _startDate, 0, 1);
        Place(when, _startTime, 0, 2);
        Place(when, Label("Ends"), 1, 0);
        Place(when, _endDate, 1, 1);
        Place(when, _endTime, 1, 2);
        _startDate.Margin = _endDate.Margin = new Thickness(0, 0, 8, 6);
        _startTime.Margin = _endTime.Margin = new Thickness(0, 0, 0, 6);
        panel.Children.Add(when);

        panel.Children.Add(Label("Repeat", 12));
        panel.Children.Add(_repeat);
        _untilRow.Children.Add(new TextBlock { Text = "Until", Width = 60, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.R("Muted") });
        _untilRow.Children.Add(_until);
        panel.Children.Add(_untilRow);
        _repeat.SelectionChanged += (_, _) => _untilRow.Visibility = _repeat.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        FillRepeat(e.Repeat);

        panel.Children.Add(Label("Reminder", 12));
        panel.Children.Add(_remind);
        FillRemind(e.RemindMinutes);

        panel.Children.Add(Label("Color", 12));
        panel.Children.Add(_colors);
        FillColors();
        Ui.OnTheme(this, FillColors);

        panel.Children.Add(Label("Place", 12));
        panel.Children.Add(_location);
        panel.Children.Add(Label("Notes", 12));
        panel.Children.Add(_notes);

        var (row, ok, _) = Dialog.Buttons(isNew ? "Add" : "Save", "Cancel");
        ok.Click += (_, _) => Save();
        if (!isNew)
        {
            var delete = new Button { Content = "Delete", Style = Ui.S("DangerButton"), MinWidth = 84 };
            delete.Click += (_, _) => Delete();
            var bottom = new DockPanel { Margin = row.Margin };
            row.Margin = new Thickness(0);
            DockPanel.SetDock(delete, Dock.Left);
            bottom.Children.Add(delete);
            bottom.Children.Add(row);
            panel.Children.Add(bottom);
        }
        else panel.Children.Add(row);

        AllDayChanged();
        Dialog.Card(this, owner, isNew ? "New event" : "Event", new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 80 });
        Loaded += (_, _) =>
        {
            _title.Focus();
            _title.SelectAll();
        };
        _title.KeyDown += (_, ev) => { if (ev.Key == Key.Enter) Save(); };
    }

    private static UIElement Spaced(FrameworkElement e, double top)
    {
        e.Margin = new Thickness(0, top, 0, 0);
        return e;
    }

    private static TextBlock Label(string text, double top = 0) =>
        new() { Text = text, Foreground = Ui.R("Muted"), FontSize = 12.5, Margin = new Thickness(0, top, 12, 5), VerticalAlignment = VerticalAlignment.Center, Width = top == 0 ? 52 : double.NaN, HorizontalAlignment = HorizontalAlignment.Left };

    private static void Place(Grid g, UIElement e, int row, int column)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, column);
        g.Children.Add(e);
    }

    private void AllDayChanged()
    {
        var allDay = _allDay.IsChecked == true;
        _startTime.Visibility = _endTime.Visibility = allDay ? Visibility.Collapsed : Visibility.Visible;
        var current = _remindIndex >= 0 && _remindIndex < _remindChoices.Length ? _remindChoices[_remindIndex] : _event.RemindMinutes;
        // switching kinds: keep a reminder, the nearest of the other kind's
        if (current is not null && (allDay ? !AllDayRemindChoices.Contains(current) : !RemindChoices.Contains(current)))
            current = allDay ? -540 : Store.Current.DefaultRemind;
        FillRemind(current);
    }

    private void FillRemind(int? minutes)
    {
        var allDay = _allDay.IsChecked == true;
        var choices = (allDay ? AllDayRemindChoices : RemindChoices).ToList();
        if (!choices.Contains(minutes)) choices.Add(minutes);   // a custom or imported reminder of its own
        _remindChoices = [.. choices];
        _filling = true;
        _remind.ItemsSource = _remindChoices.Select(m => Text.Remind(m, allDay)).Append("Custom…").ToList();
        _remind.SelectedIndex = _remindIndex = Array.IndexOf(_remindChoices, minutes);
        _filling = false;
    }

    private void FillColors()
    {
        _colors.Children.Clear();
        foreach (var c in Palette.Names)
        {
            var b = new Button
            {
                Width = 26,
                Height = 26,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 4, 0),
                Background = Brushes.Transparent,
                ToolTip = c,
                Content = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Ui.Strong(c), BorderBrush = Ui.R("Text"), BorderThickness = new Thickness(_color == c ? 2 : 0) }
            };
            Ui.AutomationName(b, "Color " + c);
            b.Click += (_, _) => { _color = c; FillColors(); };
            _colors.Children.Add(b);
        }
    }

    private DateTime StartValue() => _startDate.Date!.Value.ToDateTime(_allDay.IsChecked == true ? TimeOnly.MinValue : _startTime.Time);

    private DateTime EndValue() => _allDay.IsChecked == true
        ? _endDate.Date!.Value.ToDateTime(TimeOnly.MinValue).AddDays(1)
        : _endDate.Date!.Value.ToDateTime(_endTime.Time);

    private Repeat? CurrentRule() =>
        _repeat.SelectedIndex >= 0 && _repeat.SelectedIndex < _repeatChoices.Count ? _repeatChoices[_repeat.SelectedIndex].Rule : null;

    /// <summary>The repeat choices for the start day ("Weekly on Thursday", "Monthly on the 2nd Thursday", …), the current one picked.</summary>
    private void FillRepeat(Repeat? current)
    {
        var start = StartValue();
        var nth = (start.Day - 1) / 7 + 1;
        var last = start.AddDays(7).Month != start.Month;
        var ord = nth switch { 1 => "1st", 2 => "2nd", 3 => "3rd", _ => nth + "th" };
        _repeatChoices =
        [
            ("Doesn't repeat", null),
            ("Every day", new Repeat { Every = Frequency.Daily }),
            ($"Every week on {start:dddd}", new Repeat { Every = Frequency.Weekly, Days = [start.DayOfWeek] }),
            ("Every weekday (Monday to Friday)", new Repeat { Every = Frequency.Weekly, Days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday] }),
            ($"Every 2 weeks on {start:dddd}", new Repeat { Every = Frequency.Weekly, Interval = 2, Days = [start.DayOfWeek] }),
            ($"Every month on the {start.Day}{Suffix(start.Day)}", new Repeat { Every = Frequency.Monthly }),
            ($"Every month on the {ord} {start:dddd}", new Repeat { Every = Frequency.Monthly, WeekOfMonth = nth, Days = [start.DayOfWeek] }),
        ];
        _repeatChoices.Add(($"Every year on {start:d MMMM}", new Repeat { Every = Frequency.Yearly }));
        if (last) _repeatChoices.Add(($"Every month on the last {start:dddd}", new Repeat { Every = Frequency.Monthly, WeekOfMonth = -1, Days = [start.DayOfWeek] }));
        _standardCount = _repeatChoices.Count;

        var index = 0;
        if (current is { Every: not Frequency.None })
        {
            index = _repeatChoices.FindIndex(c => c.Rule is { } r && Same(r, current, start));
            if (index < 0)
            {
                // a rule of its own (imported): kept as it is
                var own = current.Clone();
                own.Until = null;
                own.Count = current.Count;
                _repeatChoices.Add((Repeats.Describe(own), own));
                index = _repeatChoices.Count - 1;
            }
        }
        _repeat.ItemsSource = _repeatChoices.Select(c => c.Label).ToList();
        _repeat.SelectedIndex = index;
        _untilRow.Visibility = index > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Suffix(int day) => day is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };

    private static bool Same(Repeat a, Repeat b, DateTime start)
    {
        if (a.Every != b.Every || Math.Max(1, a.Interval) != Math.Max(1, b.Interval) || a.WeekOfMonth != b.WeekOfMonth || b.Count is not null) return false;
        var da = a.Days.Count > 0 ? a.Days.Order().ToList() : a.Every == Frequency.Weekly ? [start.DayOfWeek] : [];
        var db = b.Days.Count > 0 ? b.Days.Order().ToList() : b.Every == Frequency.Weekly ? [start.DayOfWeek] : [];
        return da.SequenceEqual(db);
    }

    private void Save()
    {
        var title = _title.Text.Trim();
        if (title.Length == 0) title = "(No title)";
        var start = StartValue();
        var end = EndValue();
        if (end < start) end = _allDay.IsChecked == true ? start.AddDays(1) : start.AddHours(1);
        Repeat? rule = null;
        if (CurrentRule() is { } r)
        {
            rule = r.Clone();
            rule.Until = _until.Date;
            if (rule.Until is not null) rule.Count = null;
        }
        var remind = _remindIndex >= 0 && _remindIndex < _remindChoices.Length ? _remindChoices[_remindIndex] : null;
        var e = _event;

        void Fill(CalEvent x, DateTime s, DateTime en, Repeat? rep)
        {
            x.Title = title;
            x.Start = s;
            x.End = en;
            x.AllDay = _allDay.IsChecked == true;
            x.Repeat = rep;
            x.RemindMinutes = remind;
            x.Color = _color;
            x.Location = _location.Text.Trim();
            x.Notes = _notes.Text.Trim();
        }

        if (_isNew)
        {
            Fill(e, start, end, rule);
            Plan.Change(d => d.Events.Add(e));
        }
        else if (e.Repeat is { Every: not Frequency.None } && _occurrence is { } occ)
        {
            var choice = Dialog.Choose(this, "Change a repeating event", "Change only this time, or every time it happens?", "Only this time", "Every time");
            if (choice < 0) return;
            if (choice == 0)
            {
                var single = new CalEvent();
                Fill(single, start, end, null);
                Plan.Change(d =>
                {
                    e.Skip.Add(occ);
                    d.Events.Add(single);
                });
            }
            else
            {
                // the series moves by as much as this time was moved
                var shift = start - occ;
                Plan.Change(_ =>
                {
                    var newStart = e.Start + shift;
                    Fill(e, newStart, newStart + (end - start), rule);
                    if (shift != TimeSpan.Zero) e.Skip = e.Skip.Select(s => s + shift).ToList();
                });
            }
        }
        else Plan.Change(_ => Fill(e, start, end, rule));
        _saved = true;
        DialogResult = true;
    }

    private void Delete()
    {
        var repeating = _event.Repeat is { Every: not Frequency.None } && _occurrence is not null;
        if (repeating)
        {
            var choice = Dialog.Choose(this, "Delete a repeating event", $"\"{_event.Title}\" happens more than once.", "Delete only this time", "Delete every time");
            if (choice < 0) return;
            Plan.DeleteEvent(_event, _occurrence, all: choice == 1);
        }
        else
        {
            if (!Dialog.Confirm(this, "Delete this event?", $"\"{_event.Title}\" will be gone for good.", "Delete")) return;
            Plan.DeleteEvent(_event, null, all: true);
        }
        _saved = true;
        DialogResult = true;
    }
}
