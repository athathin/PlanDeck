using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// A reminder: a card in the bottom right corner, over other windows but without taking the keyboard, with Snooze, Done (tasks)
/// or Open (events), and Dismiss. Several stack upwards. It stays until answered.
/// </summary>
internal sealed class ReminderWindow : Window
{
    private static readonly List<ReminderWindow> Showing = [];
    private const double CardWidth = 360;

    private readonly Reminder _reminder;

    public static void Show(Reminder r)
    {
        if (Showing.Any(w => w._reminder.Key == r.Key)) return;
        var w = new ReminderWindow(r);
        Showing.Add(w);
        w.Show();
        Arrange();
        if (Store.Current.ReminderSound) Sound();
    }

    private static void Sound()
    {
        try
        {
            var wav = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Windows Notify Calendar.wav");
            if (File.Exists(wav)) new System.Media.SoundPlayer(wav).Play();
            else System.Media.SystemSounds.Asterisk.Play();
        }
        catch (Exception e) { Log.Write(e, "Reminder sound"); }
    }

    /// <summary>Stacks the cards from the bottom right corner upwards.</summary>
    private static void Arrange()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom;
        foreach (var w in Showing)
        {
            w.UpdateLayout();
            w.Left = area.Right - w.ActualWidth;
            w.Top = bottom - w.ActualHeight;
            bottom = w.Top + 16;   // the cards' shadow margins overlap
        }
    }

    private ReminderWindow(Reminder r)
    {
        _reminder = r;
        Title = "PlanDeck reminder: " + r.Title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI");
        Foreground = Ui.R("Text");
        UseLayoutRounding = true;

        var panel = new StackPanel { Width = CardWidth };
        var head = new DockPanel();
        var close = Ui.IconButton("", "Dismiss", () => Done(), 11);
        close.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var color = r.Event?.Color ?? "Purple";
        var icon = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(9),
            Background = Ui.Tint(color),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = Ui.Glyph(r.Task is not null ? "" : "", 16, Ui.Strong(color))
        };
        ((TextBlock)icon.Child).HorizontalAlignment = HorizontalAlignment.Center;
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = r.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(Ui.Muted(r.Detail, 12.5, new Thickness(0, 3, 0, 0)));
        head.Children.Add(text);
        panel.Children.Add(head);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var snooze = new Button { Content = Ui.IconText("", "Snooze", null, 12.5), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 6, 12, 6) };
        Ui.AutomationName(snooze, "Snooze");
        var menu = new ContextMenu();
        foreach (var (label, minutes) in new[] { ("5 minutes", 5), ("10 minutes", 10), ("30 minutes", 30), ("1 hour", 60), ("3 hours", 180), ("Tomorrow", 24 * 60) })
            menu.Items.Add(Ui.Item("Snooze " + label, () => { if (r.Key != "test") Reminders.Snooze(r, minutes); Done(); }));
        snooze.Click += (_, _) => { menu.PlacementTarget = snooze; menu.IsOpen = true; };
        // the morning summary has nothing to snooze
        if (!r.Key.StartsWith("summary|", StringComparison.Ordinal)) buttons.Children.Add(snooze);
        if (r.Task is { } task)
        {
            var done = new Button { Content = Ui.IconText("", "Done", Brushes.White, 12.5), Style = Ui.S("AccentButton"), Padding = new Thickness(14, 6, 14, 6) };
            Ui.AutomationName(done, "Mark done");
            done.Click += (_, _) => { Plan.SetDone(task, true); Done(); };
            buttons.Children.Add(done);
        }
        else
        {
            var open = new Button { Content = "Open", Style = Ui.S("AccentButton"), Padding = new Thickness(16, 6, 16, 6) };
            Ui.AutomationName(open, "Open");
            open.Click += (_, _) =>
            {
                Done();
                if (r.Event is not null) App.Current.ShowPage("Calendar", DateOnly.FromDateTime(r.At));
                else if (r.Key.StartsWith("summary|", StringComparison.Ordinal)) App.Current.ShowPage("Today");
            };
            buttons.Children.Add(open);
        }
        panel.Children.Add(buttons);

        var card = Ui.CardBorder(panel, new Thickness(16, 14, 12, 14));
        card.BorderBrush = Ui.Strong(color);
        Ui.OnTheme(this, () =>
        {
            icon.Background = Ui.Tint(color);
            ((TextBlock)icon.Child).Foreground = Ui.Strong(color);
            card.BorderBrush = Ui.Strong(color);
        });
        card.Margin = new Thickness(16);
        card.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.55, Color = System.Windows.Media.Colors.Black };
        Content = card;
    }

    private void Done()
    {
        Showing.Remove(this);
        Close();
        Arrange();
    }
}
