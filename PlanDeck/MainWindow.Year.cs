using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// The Calendar's year: twelve small months. A day with something on it is tinted (stronger the more it has); a click opens
/// that day in the month, a double-click adds an event.
/// </summary>
internal sealed partial class MainWindow
{
    private UIElement Year()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var year = _month.Year;
        var from = new DateTime(year, 1, 1);
        var mondayFirst = Store.Current.MondayFirst;

        // how much each day has: events (all their days) and open tasks due
        var busy = new Dictionary<DateOnly, int>();
        foreach (var o in Plan.Between(from, from.AddYears(1)))
        {
            var d = DateOnly.FromDateTime(o.Start < from ? from : o.Start);
            var last = DateOnly.FromDateTime(o.End > o.Start ? o.End.AddTicks(-1) : o.Start);
            for (; d <= last && d.Year == year; d = d.AddDays(1)) busy[d] = busy.GetValueOrDefault(d) + 1;
        }
        foreach (var t in Plan.Data.Tasks)
            if (!t.Done && t.Due is { } due && due.Year == year) busy[due] = busy.GetValueOrDefault(due) + 1;

        var outer = new DockPanel();
        outer.Children.Add(CalendarHead(year.ToString()));

        var months = new UniformGrid { Columns = 4, Rows = 3 };
        for (var m = 1; m <= 12; m++) months.Children.Add(SmallMonth(new DateOnly(year, m, 1), busy, today, mondayFirst));
        outer.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = months });
        return outer;
    }

    private Border SmallMonth(DateOnly month, Dictionary<DateOnly, int> busy, DateOnly today, bool mondayFirst)
    {
        var panel = new StackPanel();
        var name = new TextBlock { Text = month.ToString("MMMM"), FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 6), Cursor = Cursors.Hand,
                                   Foreground = month.Year == today.Year && month.Month == today.Month ? Ui.R("AccentHover") : Ui.R("Text") };
        name.MouseLeftButtonDown += (_, e) => { ShowMonth(month, month); e.Handled = true; };
        panel.Children.Add(name);

        var grid = new UniformGrid { Columns = 7 };
        for (var i = 0; i < 7; i++)
            grid.Children.Add(new TextBlock { Text = ((DayOfWeek)((i + (mondayFirst ? 1 : 0)) % 7)).ToString()[..2], FontSize = 10.5, Foreground = Ui.R("Muted"), TextAlignment = TextAlignment.Center });
        var offset = mondayFirst ? Repeats.MondayFirst(month.DayOfWeek) : (int)month.DayOfWeek;
        for (var i = 0; i < offset; i++) grid.Children.Add(new Border());
        for (var day = month; day.Month == month.Month; day = day.AddDays(1))
        {
            var count = busy.GetValueOrDefault(day);
            var isToday = day == today;
            var cell = new Border
            {
                Margin = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Height = 22,
                Cursor = Cursors.Hand,
                BorderBrush = isToday ? Brushes.White : null,
                BorderThickness = new Thickness(isToday ? 1.5 : 0),
                Background = isToday ? Ui.R("Accent") : count == 0 ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb((byte)Math.Min(60 + count * 35, 170), 0x7C, 0x5C, 0xFF)),
                Child = new TextBlock { Text = day.Day.ToString(), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                        Foreground = isToday || count > 0 ? Brushes.White : Ui.R("Text"), FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal },
                ToolTip = count == 0 ? null : count == 1 ? "1 thing planned" : $"{count} things planned"
            };
            Ui.AutomationName(cell, "Day " + day.ToString("d MMMM yyyy"));
            var d = day;
            cell.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) NewEvent(d);
                else ShowMonth(new DateOnly(d.Year, d.Month, 1), d);
                e.Handled = true;
            };
            grid.Children.Add(cell);
        }
        panel.Children.Add(grid);
        return new Border { Child = panel, Background = Ui.R("Panel"), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 8, 10, 10), Margin = new Thickness(0, 0, 10, 10) };
    }

    /// <summary>Opens the month view on <paramref name="day"/>.</summary>
    private void ShowMonth(DateOnly month, DateOnly day)
    {
        _month = month;
        _selectedDay = day;
        SetCalendarView("Month");
    }

    private void SetCalendarView(string view)
    {
        _calendarView = view;
        Store.Update(s => s.CalendarView = view);
        Redraw();
    }
}
