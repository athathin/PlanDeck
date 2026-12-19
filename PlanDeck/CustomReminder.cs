using System.Windows;
using System.Windows.Controls;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// "Custom…" in an event's reminder list: so many minutes, hours, days or weeks before the start, or for an all-day event,
/// so many days before (0 = on the day) at a time.
/// </summary>
internal static class CustomReminder
{
    /// <summary>The reminder picked, in minutes like <see cref="CalEvent.RemindMinutes"/>; null when cancelled.</summary>
    public static int? Ask(Window owner, int? current, bool allDay)
    {
        var w = new Window { SizeToContent = SizeToContent.WidthAndHeight };
        var panel = new StackPanel { Width = 360 };
        panel.Children.Add(Ui.Heading("Custom reminder"));

        var amount = new TextBox { Width = 64 };
        amount.GotKeyboardFocus += (_, _) => amount.SelectAll();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        row.Children.Add(amount);
        ComboBox? unit = null;
        TimeBox? time = null;
        if (allDay)
        {
            var (days, at) = CustomRemind.SplitAllDay(current ?? -540);
            amount.Text = days.ToString();
            Ui.AutomationName(amount, "Days before");
            row.Children.Add(Word("days before, at"));
            time = new TimeBox(at, "Reminder time");
            row.Children.Add(time);
        }
        else
        {
            var (n, u) = CustomRemind.Split(current is > 0 ? current.Value : 15);
            amount.Text = n.ToString();
            Ui.AutomationName(amount, "How long before");
            unit = new ComboBox { Width = 110, Margin = new Thickness(8, 0, 0, 0), ItemsSource = CustomRemind.Units.Select(x => x.Name).ToList(), SelectedIndex = u };
            Ui.AutomationName(unit, "Unit");
            row.Children.Add(unit);
            row.Children.Add(Word("before the start"));
        }
        panel.Children.Add(row);
        if (allDay) panel.Children.Add(Ui.Muted("0 days before is on the day itself.", 12.5, new Thickness(0, 8, 0, 0)));
        var error = Ui.Muted("", 12.5, new Thickness(0, 8, 0, 0));
        error.Foreground = Ui.R("Danger");
        error.Visibility = Visibility.Collapsed;
        panel.Children.Add(error);

        int? picked = null;
        var (buttons, ok, _) = Dialog.Buttons("Set reminder", "Cancel");
        ok.Click += (_, _) =>
        {
            string? problem = null;
            if (!int.TryParse(amount.Text.Trim(), out var n) || n < 0) problem = "Type a whole number, like 3.";
            else
            {
                var minutes = allDay ? (long)n * 1440 : (long)n * CustomRemind.Units[Math.Max(0, unit!.SelectedIndex)].Minutes;
                if (minutes > CustomRemind.MaxMinutes) problem = "A reminder can be up to a year before.";
                else picked = allDay ? CustomRemind.AllDay(n, time!.Time) : (int)minutes;
            }
            if (problem is null)
            {
                w.DialogResult = true;
                return;
            }
            error.Text = problem;
            error.Visibility = Visibility.Visible;
            amount.Focus();
        };
        panel.Children.Add(buttons);
        Dialog.Card(w, owner, "Custom reminder", panel);
        w.Loaded += (_, _) => amount.Focus();
        return w.ShowDialog() == true ? picked : null;
    }

    private static TextBlock Word(string text) =>
        new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
}
