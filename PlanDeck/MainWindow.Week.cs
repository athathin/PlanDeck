using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// The Calendar's week: seven days side by side, all-day events on top, the others as blocks on the hours (events at the same
/// time share the width). Double-click an hour to add an event there; the red line is now.
/// </summary>
internal sealed partial class MainWindow
{
    private const double HourHeight = 44;
    private const double Gutter = 54;
    private double _weekScroll = -1;

    private DateOnly WeekStart(DateOnly day)
    {
        var offset = Store.Current.MondayFirst ? Repeats.MondayFirst(day.DayOfWeek) : (int)day.DayOfWeek;
        return day.AddDays(-offset);
    }

    private UIElement Week()
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var first = WeekStart(_selectedDay);
        var last = first.AddDays(6);
        var from = first.ToDateTime(TimeOnly.MinValue);
        var all = Plan.Between(from, from.AddDays(7));

        var outer = new DockPanel();
        var title = first.Month == last.Month ? $"{first.Day} – {last:d MMMM yyyy}" : first.Year == last.Year ? $"{first:d MMM} – {last:d MMM yyyy}" : $"{first:d MMM yyyy} – {last:d MMM yyyy}";
        outer.Children.Add(CalendarHead(title));

        // the days' names and their all-day events
        var top = new Grid { Margin = new Thickness(0, 0, 14, 4) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gutter) });
        for (var i = 0; i < 7; i++) top.ColumnDefinitions.Add(new ColumnDefinition());
        top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var allDayLabel = Ui.Muted("all day", 11, new Thickness(0, 4, 6, 0));
        allDayLabel.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(allDayLabel, 1);
        top.Children.Add(allDayLabel);
        for (var i = 0; i < 7; i++)
        {
            var day = first.AddDays(i);
            var name = new StackPanel { Margin = new Thickness(6, 0, 0, 6) };
            name.Children.Add(new TextBlock { Text = day.ToString("ddd").ToUpperInvariant(), FontSize = 11, Foreground = day == today ? Ui.R("AccentHover") : Ui.R("Muted") });
            name.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(7, 1, 7, 2),
                CornerRadius = new CornerRadius(11),
                Background = day == today ? Ui.R("Accent") : Brushes.Transparent,
                Child = new TextBlock { Text = day.Day.ToString(), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = day == today ? Brushes.White : Ui.R("Text") }
            });
            var dayButton = new Button { Content = name, Background = Brushes.Transparent, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Left };
            Ui.AutomationName(dayButton, "Day " + day.ToString("d MMMM yyyy"));
            dayButton.Click += (_, _) => ShowMonth(new DateOnly(day.Year, day.Month, 1), day);
            dayButton.ToolTip = "Show this day in the month";
            Grid.SetColumn(dayButton, i + 1);
            top.Children.Add(dayButton);

            var start = day.ToDateTime(TimeOnly.MinValue);
            var chips = new StackPanel { Margin = new Thickness(2, 0, 2, 0), MinHeight = 22 };
            foreach (var o in all.Where(o => IsAllDay(o) && o.Start < start.AddDays(1) && o.End > start))
                chips.Children.Add(Chip(o, day));
            Grid.SetColumn(chips, i + 1);
            Grid.SetRow(chips, 1);
            top.Children.Add(chips);
        }
        DockPanel.SetDock(top, Dock.Top);
        outer.Children.Add(top);

        // the hours
        var hours = new Grid();
        hours.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gutter) });
        for (var i = 0; i < 7; i++) hours.ColumnDefinitions.Add(new ColumnDefinition());
        var labels = new Canvas { Height = 24 * HourHeight };
        for (var h = 1; h < 24; h++)
        {
            var label = Ui.Muted(Text.Time(new TimeOnly(h, 0)), 11);
            label.Width = Gutter - 8;
            label.TextAlignment = TextAlignment.Right;
            Canvas.SetTop(label, h * HourHeight - 8);
            labels.Children.Add(label);
        }
        hours.Children.Add(labels);
        for (var i = 0; i < 7; i++)
        {
            var day = first.AddDays(i);
            var column = DayColumn(day, all.Where(o => !IsAllDay(o)).ToList(), now);
            Grid.SetColumn(column, i + 1);
            hours.Children.Add(column);
        }
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Visible, Content = hours };
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(_weekScroll >= 0 ? _weekScroll : 7.5 * HourHeight);
        scroll.ScrollChanged += (_, _) => { if (scroll.IsLoaded) _weekScroll = scroll.VerticalOffset; };
        outer.Children.Add(scroll);
        return outer;
    }

    private static bool IsAllDay(Occurrence o) => o.AllDay || o.End - o.Start >= TimeSpan.FromDays(1);

    /// <summary>One day's hours: lines, the events as blocks (side by side when they overlap), now.</summary>
    private UIElement DayColumn(DateOnly day, List<Occurrence> events, DateTime now)
    {
        var start = day.ToDateTime(TimeOnly.MinValue);
        var end = start.AddDays(1);
        var canvas = new Canvas { Height = 24 * HourHeight, Background = Ui.R("Panel"), ClipToBounds = true, Margin = new Thickness(1, 0, 0, 0) };
        for (var h = 1; h < 24; h++)
        {
            var line = new Border { Height = 1, Background = Ui.R("Line"), Opacity = 0.6 };
            Canvas.SetTop(line, h * HourHeight);
            canvas.Children.Add(line);
        }

        // each event's part on this day, then lanes: an event takes the first lane free at its start
        var parts = events.Where(o => o.Start < end && (o.End > start || o.Start >= start && o.End == o.Start))
            .Select(o => (O: o, S: o.Start < start ? start : o.Start, E: o.End > end ? end : o.End))
            .OrderBy(p => p.S).ThenByDescending(p => p.E - p.S).ToList();
        var placed = new List<(Occurrence O, DateTime S, DateTime E, int Lane, int Lanes)>();
        var cluster = new List<int>();
        var laneEnds = new List<DateTime>();
        DateTime clusterEnd = DateTime.MinValue;
        void Close()
        {
            foreach (var i in cluster) placed[i] = placed[i] with { Lanes = laneEnds.Count };
            cluster.Clear();
            laneEnds.Clear();
        }
        foreach (var p in parts)
        {
            var shownEnd = p.E - p.S < TimeSpan.FromMinutes(25) ? p.S.AddMinutes(25) : p.E;
            if (p.S >= clusterEnd) Close();
            var lane = laneEnds.FindIndex(e => e <= p.S);
            if (lane < 0) { lane = laneEnds.Count; laneEnds.Add(shownEnd); }
            else laneEnds[lane] = shownEnd;
            if (shownEnd > clusterEnd || cluster.Count == 0) clusterEnd = shownEnd > clusterEnd ? shownEnd : clusterEnd;
            placed.Add((p.O, p.S, p.E, lane, 1));
            cluster.Add(placed.Count - 1);
        }
        Close();

        var blocks = new List<(Border Block, int Lane, int Lanes)>();
        foreach (var p in placed)
        {
            var e = p.O.Event;
            var top = (p.S - start).TotalMinutes / 60 * HourHeight;
            var height = Math.Max(20, (p.E - p.S).TotalMinutes / 60 * HourHeight - 2);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = e.Title, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = height > 40 ? TextWrapping.Wrap : TextWrapping.NoWrap });
            if (height > 34) text.Children.Add(new TextBlock { Text = Text.Span(p.O.Start, p.O.End), FontSize = 11, Foreground = Ui.R("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });
            var block = new Border
            {
                Height = height,
                Background = Ui.Tint(e.Color),
                BorderBrush = Ui.Strong(e.Color),
                BorderThickness = new Thickness(3, 0, 0, 0),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 2, 4, 2),
                Child = text,
                Cursor = Cursors.Hand,
                Opacity = p.O.End <= now ? 0.6 : 1,
                ToolTip = $"{e.Title}\n{Text.Span(p.O.Start, p.O.End)}{(e.Location.Length > 0 ? "\n" + e.Location : "")}"
            };
            System.Windows.Automation.AutomationProperties.SetName(block, $"Event: {e.Title}, {Text.Time(p.O.Start)}");
            var o = p.O;
            block.MouseLeftButtonDown += (_, ev) => { ev.Handled = true; OpenEvent(o); };
            Canvas.SetTop(block, top + 1);
            canvas.Children.Add(block);
            blocks.Add((block, p.Lane, p.Lanes));
        }
        // the width is known only after layout
        canvas.SizeChanged += (_, _) =>
        {
            var w = canvas.ActualWidth - 4;
            foreach (var (block, lane, lanes) in blocks)
            {
                block.Width = Math.Max(10, w / lanes - 2);
                Canvas.SetLeft(block, 2 + lane * w / lanes);
            }
        };

        if (day == DateOnly.FromDateTime(now))
        {
            var nowLine = new Border { Height = 2, Background = Ui.R("Danger") };
            nowLine.SetBinding(WidthProperty, new System.Windows.Data.Binding("ActualWidth") { Source = canvas });
            Canvas.SetTop(nowLine, now.TimeOfDay.TotalMinutes / 60 * HourHeight - 1);
            canvas.Children.Add(nowLine);
        }

        canvas.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            var hour = (int)Math.Clamp(e.GetPosition(canvas).Y / HourHeight, 0, 23);
            NewEvent(day, new TimeOnly(hour, 0));
            e.Handled = true;
        };
        Ui.AutomationName(canvas, "Hours of " + day.ToString("d MMMM yyyy"));
        return canvas;
    }
}
