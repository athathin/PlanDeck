using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// A date picker in the app's look (WPF's own is light and grey): a button with the date that opens a small month, with
/// Today / Tomorrow / Next week (and "No date" when a date is optional).
/// </summary>
internal sealed class DateField : Button
{
    private readonly Popup _popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 4 };
    private readonly bool _optional;
    private readonly string _empty;
    private DateOnly? _date;
    private DateOnly _shown;

    public event Action? Changed;

    public DateField(DateOnly? date, string name, bool optional = false, string empty = "No date")
    {
        SetResourceReference(StyleProperty, typeof(Button));   // the theme's look (styles go by exact type)
        _optional = optional;
        _empty = empty;
        _date = date;
        HorizontalContentAlignment = HorizontalAlignment.Left;
        MinWidth = 150;
        Ui.AutomationName(this, name);
        _popup.PlacementTarget = this;
        Click += (_, _) => Open();
        Show();
    }

    public DateOnly? Date
    {
        get => _date;
        set
        {
            _date = value;
            Show();
        }
    }

    private void Show() => Content = Ui.IconText("", _date is { } d ? d.ToString("ddd d MMM yyyy") : _empty, _date is null ? Ui.R("Muted") : null, 13);

    private void Pick(DateOnly? d)
    {
        _popup.IsOpen = false;
        Date = d;
        Changed?.Invoke();
        Focus();
    }

    private void Open()
    {
        _shown = _date ?? DateOnly.FromDateTime(DateTime.Today);
        _popup.Child = Build();
        _popup.IsOpen = true;
    }

    private UIElement Build()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var panel = new StackPanel { Width = 266 };
        var quick = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        void Quick(string label, DateOnly? d)
        {
            var b = Ui.SmallButton(label, label);
            b.Foreground = Ui.R("Text");
            b.Background = Ui.R("Card");
            b.Margin = new Thickness(0, 0, 6, 6);
            b.Click += (_, _) => Pick(d);
            quick.Children.Add(b);
        }
        Quick("Today", today);
        Quick("Tomorrow", today.AddDays(1));
        Quick("Next week", today.AddDays(7 - Repeats.MondayFirst(today.DayOfWeek)));
        if (_optional) Quick(_empty, null);
        panel.Children.Add(quick);
        var month = new MonthGrid(_shown, _date, d => Pick(d));
        panel.Children.Add(month);
        var card = Ui.CardBorder(panel, new Thickness(12));
        card.Background = Ui.R("Card");
        card.Margin = new Thickness(0, 0, 8, 8);
        card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.5, Color = Colors.Black };
        return card;
    }
}

/// <summary>A small month to pick a day in: ‹ month › and the days (the week starts as Settings say).</summary>
internal sealed class MonthGrid : StackPanel
{
    private readonly Action<DateOnly> _picked;
    private readonly DateOnly? _selected;
    private DateOnly _month;
    private readonly TextBlock _title = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly UniformGrid _days = new() { Columns = 7 };

    public MonthGrid(DateOnly shown, DateOnly? selected, Action<DateOnly> picked)
    {
        _picked = picked;
        _selected = selected;
        _month = new DateOnly(shown.Year, shown.Month, 1);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var prev = Ui.IconButton("", "Previous month", () => Move(-1), 11);
        var next = Ui.IconButton("", "Next month", () => Move(1), 11);
        DockPanel.SetDock(prev, Dock.Left);
        DockPanel.SetDock(next, Dock.Right);
        head.Children.Add(prev);
        head.Children.Add(next);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(_title);
        Children.Add(head);
        Children.Add(_days);
        Fill();
    }

    private void Move(int months)
    {
        _month = _month.AddMonths(months);
        Fill();
    }

    private void Fill()
    {
        _title.Text = _month.ToString("MMMM yyyy");
        _days.Children.Clear();
        var mondayFirst = Store.Current.MondayFirst;
        for (var i = 0; i < 7; i++)
        {
            var dow = (DayOfWeek)((i + (mondayFirst ? 1 : 0)) % 7);
            _days.Children.Add(new TextBlock { Text = dow.ToString()[..2], FontSize = 11, Foreground = Ui.R("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
        }
        var offset = mondayFirst ? Repeats.MondayFirst(_month.DayOfWeek) : (int)_month.DayOfWeek;
        var start = _month.AddDays(-offset);
        var today = DateOnly.FromDateTime(DateTime.Today);
        for (var i = 0; i < 42; i++)
        {
            var d = start.AddDays(i);
            var selected = d == _selected;
            var b = new Button
            {
                Content = d.Day.ToString(),
                Padding = new Thickness(0),
                Height = 32,
                Margin = new Thickness(1),
                FontSize = 12.5,
                Background = selected ? Ui.R("Accent") : d == today ? Ui.R("CardHover") : Brushes.Transparent,
                Foreground = d.Month == _month.Month ? Ui.R("Text") : Ui.R("Muted")
            };
            if (selected) b.Style = Ui.S("AccentButton");   // (a null Style would drop the theme's)
            Ui.AutomationName(b, d.ToString("d MMMM yyyy"));
            b.Click += (_, _) => _picked(d);
            _days.Children.Add(b);
        }
    }
}

/// <summary>A box for a time: "15:30", "3pm", "1530"…; Up/Down move it by 15 minutes. Shows the PC's own format when it's left.</summary>
internal sealed class TimeBox : TextBox
{
    private TimeOnly _time;

    public event Action? Changed;

    public TimeBox(TimeOnly time, string name)
    {
        SetResourceReference(StyleProperty, typeof(TextBox));
        _time = time;
        Width = 92;
        Text = Services.Text.Time(time);
        Ui.AutomationName(this, name);
        LostKeyboardFocus += (_, _) => Commit();
        GotKeyboardFocus += (_, _) => SelectAll();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Up or Key.Down)
            {
                Commit();
                var m = _time.Hour * 60 + _time.Minute;
                m = e.Key == Key.Up ? (m / 15 + 1) * 15 : (m + 14) / 15 * 15 - 15;
                Time = new TimeOnly((m + 1440) % 1440 / 60, (m + 1440) % 1440 % 60);
                Changed?.Invoke();
                SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter) Commit();
        };
    }

    public TimeOnly Time
    {
        get
        {
            Commit(quiet: true);
            return _time;
        }
        set
        {
            _time = value;
            Text = Services.Text.Time(value);
        }
    }

    private void Commit(bool quiet = false)
    {
        if (QuickParse.Time(Text) is { } t)
        {
            var changed = t != _time;
            _time = t;
            if (!quiet) Text = Services.Text.Time(t);
            if (changed && !quiet) Changed?.Invoke();
        }
        else if (!quiet) Text = Services.Text.Time(_time);
    }
}
