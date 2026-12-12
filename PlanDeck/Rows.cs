using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>The rows the pages and the Today flyout share: an event's time, a task with its tick box.</summary>
internal static class Rows
{
    /// <summary>An event: a color bar, the time (or "All day"), the title, and the place; clicking opens it.</summary>
    public static Button Event(Occurrence o, DateTime now, Action open, bool withDay = false)
    {
        var e = o.Event;
        var row = new DockPanel();
        var bar = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = Ui.Strong(e.Color), Margin = new Thickness(0, 1, 12, 1) };
        row.Children.Add(bar);
        var time = new StackPanel { Width = withDay ? 118 : 96, VerticalAlignment = VerticalAlignment.Center };
        if (withDay) time.Children.Add(new TextBlock { Text = Text.Day(DateOnly.FromDateTime(o.Start), now), FontSize = 12.5, FontWeight = FontWeights.SemiBold });
        time.Children.Add(new TextBlock
        {
            Text = o.AllDay ? "All day" : Text.Time(o.Start),
            FontSize = 13,
            Foreground = withDay ? Ui.R("Muted") : Ui.R("Text")
        });
        if (!o.AllDay && !withDay && o.End > o.Start) time.Children.Add(new TextBlock { Text = Text.Time(o.End), FontSize = 12, Foreground = Ui.R("Muted") });
        row.Children.Add(time);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var past = o.End <= now && !(o.AllDay && o.End > now);
        text.Children.Add(new TextBlock { Text = e.Title, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = past ? Ui.R("Muted") : Ui.R("Text") });
        var details = new List<string>();
        if (e.Location.Length > 0) details.Add(e.Location);
        if (e.Repeat is { Every: not Frequency.None }) details.Add(Repeats.Describe(e.Repeat));
        if (!o.AllDay && o.Start <= now && o.End > now) details.Insert(0, "Now");
        else if (!o.AllDay && o.Start > now && o.Start - now < TimeSpan.FromHours(12)) details.Insert(0, "in " + Text.Until(o.Start - now));
        if (details.Count > 0) text.Children.Add(new TextBlock { Text = string.Join("  ·  ", details), FontSize = 12, Foreground = Ui.R("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(text);
        var b = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 4),
            Background = Ui.R("Panel")
        };
        Ui.AutomationName(b, $"Event: {e.Title}, {(o.AllDay ? "all day" : Text.Time(o.Start))}");
        b.Click += (_, _) => open();
        return b;
    }

    /// <summary>
    /// A task: a round tick box (ticks it off; a repeating one makes the next), the title, a line with its due day, reminder,
    /// repeat and list, and a star for Important. Clicking the row opens it.
    /// </summary>
    public static Button Task(TaskItem t, DateTime now, Action open, bool showList = true)
    {
        var row = new DockPanel();
        var check = new Button
        {
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Content = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1.6),
                BorderBrush = t.Done ? Ui.R("Accent") : Ui.R("Muted"),
                Background = t.Done ? Ui.R("Accent") : Brushes.Transparent,
                Child = t.Done ? Ui.Glyph("", 11, Brushes.White) : null
            },
            ToolTip = t.Done ? "Mark as not done" : "Mark as done"
        };
        if (check.Content is Border { Child: TextBlock tick }) tick.HorizontalAlignment = HorizontalAlignment.Center;
        Ui.AutomationName(check, (t.Done ? "Not done: " : "Done: ") + t.Title);
        check.Click += (_, e) =>
        {
            e.Handled = true;
            Plan.SetDone(t, !t.Done);
        };
        row.Children.Add(check);

        var star = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            Content = Ui.Glyph(t.Important ? "" : "", 14, t.Important ? Ui.Strong("Yellow") : Ui.R("Muted")),
            ToolTip = t.Important ? "Not important" : "Mark as important"
        };
        Ui.AutomationName(star, (t.Important ? "Not important: " : "Important: ") + t.Title);
        star.Click += (_, e) =>
        {
            e.Handled = true;
            Plan.Change(_ => t.Important = !t.Important);
        };
        DockPanel.SetDock(star, Dock.Right);
        row.Children.Add(star);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = t.Title, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
        if (t.Done)
        {
            title.TextDecorations = TextDecorations.Strikethrough;
            title.Foreground = Ui.R("Muted");
        }
        text.Children.Add(title);
        var line = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        void Bit(string glyph, string s, Brush? brush = null)
        {
            if (line.Children.Count > 0) line.Children.Add(new TextBlock { Text = "  ·  ", FontSize = 12, Foreground = Ui.R("Muted") });
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            if (glyph.Length > 0)
            {
                var g = Ui.Glyph(glyph, 11, brush ?? Ui.R("Muted"));
                g.Margin = new Thickness(0, 1, 4, 0);
                p.Children.Add(g);
            }
            p.Children.Add(new TextBlock { Text = s, FontSize = 12, Foreground = brush ?? Ui.R("Muted") });
            line.Children.Add(p);
        }
        var today = DateOnly.FromDateTime(now);
        if (t.Due is { } due && !t.Done)
            Bit("", (due < today ? "Overdue, " + Text.Day(due, now) : Text.Day(due, now)), due < today ? Ui.R("Danger") : due == today ? Ui.R("AccentHover") : null);
        if (t.RemindAt is { } at && t.Due is not null && !t.Done) Bit("", Text.Time(at));
        if (t.Repeat is { Every: not Frequency.None }) Bit("", Repeats.Describe(t.Repeat));
        if (t.Steps.Count > 0) Bit("\uE73A", $"{t.Steps.Count(x => x.Done)} of {t.Steps.Count}");
        if (t.Notes.Trim().Length > 0) Bit("", "Note");
        if (showList && Plan.List(t.ListId) is { } list) Bit("", list.Name);
        if (t.Done && t.DoneAt is { } doneAt) Bit("", "Done " + Text.Day(DateOnly.FromDateTime(doneAt), now).ToLowerInvariant());
        if (line.Children.Count > 0) text.Children.Add(line);
        row.Children.Add(text);

        var b = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 7, 6, 7),
            Margin = new Thickness(0, 0, 0, 4),
            Background = Ui.R("Panel"),
            Cursor = Cursors.Arrow
        };
        Ui.AutomationName(b, "Task: " + t.Title);
        b.Click += (_, _) => open();
        return b;
    }

    /// <summary>A quiet line for an empty list.</summary>
    public static TextBlock Empty(string text) => Ui.Muted(text, 13, new Thickness(4, 4, 0, 8));
}
