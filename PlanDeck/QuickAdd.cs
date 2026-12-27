using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using PlanDeck.Services;
using Forms = System.Windows.Forms;

namespace PlanDeck;

/// <summary>
/// Quick add: a small box over any app (the hotkey or the tray). One line for a task, a note or an event; the day and time are
/// read from the words ("dentist tomorrow 3pm"), and the line under the box says what will be saved. Tab switches the kind,
/// Enter saves, Esc or clicking elsewhere closes.
/// </summary>
internal sealed class QuickAdd : Window
{
    private static readonly string[] Kinds = ["Task", "Note", "Event"];
    private const double CardWidth = 620;

    private readonly TextBox _input = new() { FontSize = 17, AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _placeholder = new() { FontSize = 17, Foreground = Ui.R("Muted"), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
    private readonly StackPanel _kinds = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _preview = new() { FontSize = 12.5, Foreground = Ui.R("Muted"), TextWrapping = TextWrapping.Wrap };
    private string _kind = "Task";

    public QuickAdd()
    {
        Title = "PlanDeck quick add";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.Height;
        Width = CardWidth + 40;
        Foreground = Ui.R("Text");
        FontFamily = new FontFamily("Segoe UI");
        UseLayoutRounding = true;

        _input.Style = Ui.S("BareInput");
        Ui.AutomationName(_input, "Quick add text");
        var inputGrid = new Grid();
        inputGrid.Children.Add(_input);
        inputGrid.Children.Add(_placeholder);
        var top = new DockPanel();
        var icon = Ui.Glyph("", 16, Ui.R("AccentHover"));
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        top.Children.Add(icon);
        top.Children.Add(inputGrid);

        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(_kinds, Dock.Left);
        bottom.Children.Add(_kinds);
        var keys = Ui.Muted("Tab: kind  ·  Enter: save  ·  Esc: close", 11.5);
        keys.VerticalAlignment = VerticalAlignment.Center;
        keys.HorizontalAlignment = HorizontalAlignment.Right;
        bottom.Children.Add(keys);

        var panel = new StackPanel();
        panel.Children.Add(top);
        _preview.Margin = new Thickness(28, 8, 0, 0);
        panel.Children.Add(_preview);
        panel.Children.Add(bottom);
        var card = Ui.CardBorder(panel, new Thickness(20, 16, 20, 14));
        card.CornerRadius = new CornerRadius(14);
        card.Margin = new Thickness(20);
        card.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.55, Color = System.Windows.Media.Colors.Black };
        Content = card;

        _input.TextChanged += (_, _) => Update();
        _input.PreviewKeyDown += Key;
        Deactivated += (_, _) => Hide();
        SetKind(Store.Current.QuickKind);
    }

    /// <summary>The hotkey: shows the box, or hides it when it's in front.</summary>
    public void Toggle()
    {
        if (IsVisible && IsActive) Hide();
        else Open();
    }

    /// <summary>Shows the box (on the screen the mouse is on), on a kind when given.</summary>
    public void Open(string? kind = null)
    {
        if (kind is not null) SetKind(kind);
        Opacity = 0;   // placed once shown (the screen's scale is known then), seen only after
        Show();
        Place();
        Opacity = 1;
        Activate();
        _input.Focus();
        _input.SelectAll();
    }

    private void Place()
    {
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        var toWpf = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var topLeft = toWpf.Transform(new Point(screen.Left, screen.Top));
        var size = toWpf.Transform(new Point(screen.Width, screen.Height));
        Left = topLeft.X + (size.X - Width) / 2;
        Top = topLeft.Y + size.Y * 0.2;
    }

    private void SetKind(string kind)
    {
        _kind = Kinds.Contains(kind) ? kind : "Task";
        _kinds.Children.Clear();
        foreach (var k in Kinds)
        {
            var on = k == _kind;
            var glyph = k switch { "Note" => "", "Event" => "", _ => "" };
            var b = new Button
            {
                Content = Ui.IconText(glyph, k, on ? Brushes.White : Ui.R("Muted"), 12.5),
                Padding = new Thickness(10, 5, 12, 5),
                Margin = new Thickness(0, 0, 6, 0),
                Background = on ? Ui.R("Accent") : Ui.R("Card"),
                Focusable = false
            };
            if (on) b.Style = Ui.S("AccentButton");
            Ui.AutomationName(b, k + (on ? " (chosen)" : ""));
            b.Click += (_, _) => { SetKind(k); _input.Focus(); };
            _kinds.Children.Add(b);
        }
        _placeholder.Text = _kind switch
        {
            "Note" => "Write a note…",
            "Event" => "An event, like \"dinner with Maria fri 8pm\"",
            _ => "A task, like \"pay rent friday\" or \"call Nick tomorrow 5pm\""
        };
        _input.AcceptsReturn = false;
        Update();
    }

    /// <summary>The line under the box: what Enter will save.</summary>
    private void Update()
    {
        _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var text = _input.Text.Trim();
        var now = DateTime.Now;
        if (_kind == "Note")
        {
            _preview.Text = "A note" + (text.Length > 0 ? $": \"{text.Split('\n')[0]}\"" : "") + "  ·  Shift+Enter for a new line, Ctrl+Enter puts it on the desktop";
            return;
        }
        var p = QuickParse.Parse(text, now);
        var title = p.Title.Length > 0 ? p.Title : "…";
        if (_kind == "Task")
        {
            var parts = new List<string> { $"Task \"{title}\"" };
            parts.Add(p.Date is { } d ? "due " + Text.Day(d, now).ToLowerInvariant() : "no due date");
            if (p.Start is { } t && p.Date is not null) parts.Add("reminder at " + Text.Time(t));
            parts.Add("in " + TargetList().Name);
            _preview.Text = string.Join("  ·  ", parts);
        }
        else
        {
            var (start, end, allDay) = EventTimes(p, now);
            var day = Text.Day(DateOnly.FromDateTime(start), now);
            _preview.Text = $"Event \"{title}\"  ·  {day}, {(allDay ? "all day" : Text.Span(start, end))}" +
                (Store.Current.DefaultRemind is { } m && !allDay ? "  ·  " + Text.Remind(m, false).ToLowerInvariant() : "");
        }
    }

    /// <summary>An event's times from the words: a day without a time is all day; a time without an end lasts an hour.</summary>
    private static (DateTime Start, DateTime End, bool AllDay) EventTimes(Parsed p, DateTime now)
    {
        var day = p.Date ?? DateOnly.FromDateTime(now);
        if (p.Start is not { } s) return (day.ToDateTime(TimeOnly.MinValue), day.AddDays(1).ToDateTime(TimeOnly.MinValue), true);
        var start = day.ToDateTime(s);
        var end = p.End is { } e ? day.ToDateTime(e) : start.AddHours(1);
        if (end <= start) end = end.AddDays(1);
        return (start, end, false);
    }

    /// <summary>The list tasks go to: the one last open on the Tasks page, else the first.</summary>
    private static TaskList TargetList() => Plan.List(Store.Current.TaskList) ?? Plan.Data.Lists[0];

    private void Key(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        switch (e.Key)
        {
            case System.Windows.Input.Key.Escape:
                Hide();
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Tab:
                var i = Array.IndexOf(Kinds, _kind);
                SetKind(Kinds[(i + ((mods & ModifierKeys.Shift) != 0 ? 2 : 1)) % 3]);
                Store.Update(s => s.QuickKind = _kind);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Enter when (mods & ModifierKeys.Shift) != 0 && _kind == "Note":
                var at = _input.CaretIndex;
                _input.Text = _input.Text.Insert(at, "\n");
                _input.CaretIndex = at + 1;
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Enter:
                e.Handled = true;
                Save(desktop: (mods & ModifierKeys.Control) != 0);
                break;
        }
    }

    private void Save(bool desktop)
    {
        if (!Save(_kind, _input.Text, desktop)) return;
        _input.Clear();
        Hide();
    }

    /// <summary>Saves the words as a "Note", an "Event" or else a task; false when there are none.</summary>
    public static bool Save(string kind, string words, bool desktop)
    {
        var text = words.Trim();
        if (text.Length == 0) return false;
        var now = DateTime.Now;
        switch (kind.ToLowerInvariant())
        {
            case "note":
                var note = new Note { Text = text, Color = Plan.Data.Notes.OrderByDescending(x => x.Created).FirstOrDefault()?.Color ?? "Yellow" };
                Plan.Change(d => d.Notes.Add(note));
                if (desktop) Stickies.Toggle(note);
                break;
            case "event":
            {
                var p = QuickParse.Parse(text, now);
                var (start, end, allDay) = EventTimes(p, now);
                var e = new CalEvent
                {
                    Title = p.Title.Length > 0 ? p.Title : text,
                    Start = start,
                    End = end,
                    AllDay = allDay,
                    RemindMinutes = allDay ? null : Store.Current.DefaultRemind
                };
                Plan.Change(d => d.Events.Add(e));
                break;
            }
            default:
            {
                var p = QuickParse.Parse(text, now);
                var t = new TaskItem { Title = p.Title.Length > 0 ? p.Title : text, ListId = TargetList().Id, Due = p.Date, RemindAt = p.Date is not null ? p.Start : null };
                Plan.Change(d => d.Tasks.Add(t));
                break;
            }
        }
        return true;
    }
}
