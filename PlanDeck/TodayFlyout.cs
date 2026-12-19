using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// What clicking the tray icon shows: a card over the tray with today's events and the tasks due (tick them off right there),
/// Quick add and Open PlanDeck. Clicking elsewhere hides it.
/// </summary>
internal sealed class TodayFlyout : Window
{
    private const double CardWidth = 380;
    private DateTime _hiddenAt;

    public TodayFlyout()
    {
        Title = "PlanDeck today";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.Height;
        Width = CardWidth + 32;
        FontFamily = new FontFamily("Segoe UI");
        Foreground = Ui.R("Text");
        UseLayoutRounding = true;
        Deactivated += (_, _) => HideNow();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) HideNow(); };
        Plan.Changed += () => { if (IsVisible) Fill(); };
        Ui.OnTheme(this, () => { if (IsVisible) Fill(); });
        SizeChanged += (_, _) => { if (IsVisible) PlaceAtTray(); };
    }

    private void HideNow()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.UtcNow;
        Hide();
    }

    /// <summary>Shows it (or hides it when it's showing; a click on the tray icon first hides it by taking the focus away).</summary>
    public void Toggle()
    {
        if (IsVisible) { HideNow(); return; }
        if ((DateTime.UtcNow - _hiddenAt).TotalMilliseconds < 350) return;
        Fill();
        Show();
        UpdateLayout();
        PlaceAtTray();
        Activate();
    }

    private void PlaceAtTray()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 4;
        Top = area.Bottom - ActualHeight - 4;
    }

    private void Fill()
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var open = Ui.IconButton("", "Open PlanDeck", () => { HideNow(); App.Current.ShowPage("Today"); });
        DockPanel.SetDock(open, Dock.Right);
        head.Children.Add(open);
        var title = new StackPanel();
        title.Children.Add(Ui.Heading(now.ToString("dddd"), 18));
        title.Children.Add(Ui.Muted(now.ToString("d MMMM yyyy"), 12.5));
        head.Children.Add(title);
        panel.Children.Add(head);

        var events = Plan.OnDay(today);
        panel.Children.Add(Small("Today's events"));
        if (events.Count == 0) panel.Children.Add(Rows.Empty("Nothing on the calendar."));
        foreach (var o in events.Take(6))
            panel.Children.Add(Rows.Event(o, now, () => { HideNow(); App.Current.ShowPage("Calendar", today); EventDialog.Edit(App.Current.Window!, o.Event, o.Start, false); }));
        if (events.Count > 6) panel.Children.Add(Ui.Muted($"and {events.Count - 6} more", 12, new Thickness(4, 0, 0, 4)));

        var tasks = Plan.DueBy(today);
        panel.Children.Add(Small(tasks.Any(t => t.Due < today) ? "Tasks due (and overdue)" : "Tasks due"));
        if (tasks.Count == 0) panel.Children.Add(Rows.Empty("No tasks due today."));
        foreach (var t in tasks.Take(7))
            panel.Children.Add(Rows.Task(t, now, () => { HideNow(); App.Current.ShowPage("Tasks", null, t.Id); TaskDialog.Edit(App.Current.Window!, t); }));
        if (tasks.Count > 7) panel.Children.Add(Ui.Muted($"and {tasks.Count - 7} more", 12, new Thickness(4, 0, 0, 4)));

        var next = Plan.Between(today.AddDays(1).ToDateTime(TimeOnly.MinValue), today.AddDays(2).ToDateTime(TimeOnly.MinValue));
        if (next.Count > 0)
            panel.Children.Add(Ui.Muted($"Tomorrow: {string.Join(", ", next.Take(3).Select(o => (o.AllDay ? "" : Text.Time(o.Start) + " ") + o.Event.Title))}{(next.Count > 3 ? "…" : "")}", 12.5, new Thickness(2, 10, 0, 0)));

        var add = new Button { Content = Ui.IconText("", "Quick add", Brushes.White, 13), Style = Ui.S("AccentButton"), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        Ui.AutomationName(add, "Quick add");
        add.Click += (_, _) => { HideNow(); App.Current.OpenQuickAdd(); };
        panel.Children.Add(add);

        var card = Ui.CardBorder(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 120 }, new Thickness(18, 16, 18, 16));
        card.Margin = new Thickness(16);
        card.Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Opacity = 0.5, Color = System.Windows.Media.Colors.Black };
        Content = card;
    }

    private static TextBlock Small(string text) => new() { Text = text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.R("Muted"), Margin = new Thickness(2, 12, 0, 6) };
}
