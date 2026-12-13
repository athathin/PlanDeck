using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// The Notes page: the notes as colored cards (pinned first, then the latest), a search box, and the open note's editor on the
/// right. A note can be put on the desktop as a sticky; both show the same note and follow each other.
/// </summary>
internal sealed partial class MainWindow
{
    private string? _openNote;
    private string _noteQuery = "";
    private TextBox? _noteSearch;
    private TextBox? _noteEditor;
    private TextBox? _noteTitle;
    /// <summary>The cards' preview texts by note, so typing in the editor updates its card without drawing the page again.</summary>
    private readonly Dictionary<string, (TextBlock Title, TextBlock Body)> _cardTexts = [];
    private readonly System.Windows.Threading.DispatcherTimer _noteSave = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private Action? _pendingNoteSave;

    private UIElement NotesPage()
    {
        _cardTexts.Clear();
        var outer = new Grid();
        outer.ColumnDefinitions.Add(new ColumnDefinition());
        var open = _openNote is null ? null : Plan.Data.Notes.FirstOrDefault(n => n.Id == _openNote);
        if (open is null) _openNote = null;
        if (open is not null) outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(370) });

        var left = new DockPanel();
        var search = new TextBox { FontSize = 13.5, Padding = new Thickness(15, 3, 4, 3), Text = _noteQuery };
        _noteSearch = search;
        var searchBox = Ui.HintBox(search, "Search notes", 31);
        var icon = Ui.Glyph("", 13);
        icon.Margin = new Thickness(11, 0, 0, 0);
        icon.IsHitTestVisible = false;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        searchBox.Children.Add(icon);
        searchBox.Width = 300;
        searchBox.HorizontalAlignment = HorizontalAlignment.Left;
        searchBox.Margin = new Thickness(0, 0, 0, 14);
        var cards = new StackPanel { Background = Brushes.Transparent };
        void Fill()
        {
            cards.Children.Clear();
            _cardTexts.Clear();
            var words = _noteQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var notes = SortedNotes().Where(n => words.All(w => n.Text.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            if (notes.Count == 0)
            {
                cards.Children.Add(Rows.Empty(words.Length > 0 ? "No notes match." : "No notes yet. New note makes one; Put on desktop makes it a sticky."));
                return;
            }
            var pinned = notes.Where(n => n.Pinned).ToList();
            foreach (var (label, group) in new[] { ("PINNED", pinned), ("NOTES", notes.Where(n => !n.Pinned).ToList()) })
            {
                if (group.Count == 0) continue;
                if (pinned.Count > 0) cards.Children.Add(Ui.Muted(label, 11.5, new Thickness(2, cards.Children.Count == 0 ? 0 : 6, 0, 8)));
                var wrap = new WrapPanel { Background = Brushes.Transparent };
                foreach (var n in group) wrap.Children.Add(NoteCard(n, 204, 160));
                cards.Children.Add(wrap);
            }
        }
        search.TextChanged += (_, _) =>
        {
            _noteQuery = search.Text;
            Fill();
        };
        search.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { search.Clear(); e.Handled = true; } };
        Fill();
        DockPanel.SetDock(searchBox, Dock.Top);
        left.Children.Add(searchBox);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cards, Background = Brushes.Transparent };
        // a click on the empty space around the cards closes the open note (and the cards take their places again)
        scroll.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (_openNote is null || e.OriginalSource is not DependencyObject hit) return;
            for (var d = hit; d is not null; d = VisualTreeHelper.GetParent(d))
                if (d is Button or System.Windows.Controls.Primitives.ScrollBar) return;
            SaveNoteNow();
            _openNote = null;
            Redraw();
        };
        left.Children.Add(scroll);
        outer.Children.Add(left);

        if (open is not null)
        {
            var editor = NoteEditor(open);
            Grid.SetColumn(editor, 1);
            outer.Children.Add(editor);
        }
        var sticky = PlainButton("", "New sticky", () => Stickies.New());
        sticky.ToolTip = "A new note on the desktop";
        return Page("Notes", outer, false, sticky, AccentButton("", "New note", NewNote));
    }

    /// <summary>A note's card: its color, title, the start of its text, and when it changed. Clicking opens it on the Notes page.</summary>
    private Button NoteCard(Note n, double width, double height)
    {
        var body = new DockPanel();
        var foot = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var marks = new StackPanel { Orientation = Orientation.Horizontal };
        if (n.OnDesktop) marks.Children.Add(Mark("", "On the desktop"));
        if (n.Pinned) marks.Children.Add(Mark("", "Pinned"));
        if (n.Images.Count > 0) marks.Children.Add(Mark("\uE8B9", n.Images.Count == 1 ? "1 picture" : $"{n.Images.Count} pictures"));
        DockPanel.SetDock(marks, Dock.Right);
        foot.Children.Add(marks);
        foot.Children.Add(new TextBlock { Text = Text.Day(DateOnly.FromDateTime(n.Updated), DateTime.Now) + (Checklist.Count(n.Text) is { } done ? "  ·  " + done : ""), FontSize = 11.5, Foreground = Ui.R("Muted") });
        DockPanel.SetDock(foot, Dock.Bottom);
        body.Children.Add(foot);
        var title = new TextBlock { Text = n.Title, FontFamily = Checklist.Font, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(title, Dock.Top);
        body.Children.Add(title);
        var preview = new TextBlock { Text = Preview(n), FontFamily = Checklist.Font, FontSize = 12.5, Foreground = Ui.R("Muted"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 4, 0, 0) };
        body.Children.Add(preview);
        _cardTexts[n.Id] = (title, preview);

        var open = n.Id == _openNote && _page == "Notes";
        var card = new Border
        {
            Width = width,
            Height = height,
            Padding = new Thickness(14, 12, 14, 10),
            CornerRadius = new CornerRadius(10),
            Background = Ui.Tint(n.Color),
            BorderBrush = open ? Ui.Strong(n.Color) : Ui.R("Line"),
            BorderThickness = new Thickness(open ? 2 : 1)
        };
        // the color shows as a line along the top
        card.Child = new DockPanel { Children = { Top(new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = Ui.Strong(n.Color), Margin = new Thickness(0, -4, 0, 8) }), body } };
        // a button around the card: clickable, reachable with Tab and Enter, and named for screen readers
        var button = new Button { Content = card, Padding = new Thickness(0), Margin = new Thickness(0, 0, 12, 12), Background = Brushes.Transparent };
        Ui.AutomationName(button, "Note: " + n.Title);
        card.MouseEnter += (_, _) => { if (!open) card.BorderBrush = Ui.R("Muted"); };
        card.MouseLeave += (_, _) => { if (!open) card.BorderBrush = Ui.R("Line"); };
        button.Click += (_, _) =>
        {
            SaveNoteNow();
            _openNote = n.Id;
            Go("Notes");
            Dispatcher.BeginInvoke(() => _noteEditor?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
        };
        button.ContextMenu = NoteMenu(n);
        DragToReorder(button, card, n);
        return button;

        static UIElement Top(Border b)
        {
            DockPanel.SetDock(b, Dock.Top);
            return b;
        }
        TextBlock Mark(string glyph, string tip)
        {
            var m = Ui.Glyph(glyph, 11.5);
            m.Margin = new Thickness(6, 0, 0, 0);
            m.ToolTip = tip;
            return m;
        }
    }

    /// <summary>The note's first line (its title, shown above the line in the editor) and the rest.</summary>
    private static (string Title, string Body) SplitNote(string text)
    {
        var parts = text.Split('\n', 2);
        return (parts[0].TrimEnd('\r'), parts.Length > 1 ? parts[1] : "");
    }

    private static string Preview(Note n)
    {
        var rest = n.Text.Split('\n', 2) is { Length: 2 } parts ? parts[1].Trim() : "";
        return rest.Length > 400 ? rest[..400] : rest;
    }

    private ContextMenu NoteMenu(Note n)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item(n.Pinned ? "Unpin" : "Pin to the top", () => Plan.Change(_ => n.Pinned = !n.Pinned), glyph: ""));
        menu.Items.Add(Ui.Item(n.OnDesktop ? "Take off the desktop" : "Put on the desktop", () => Stickies.Toggle(n), glyph: ""));
        var colors = new MenuItem { Header = "Color" };
        foreach (var c in Palette.Names)
        {
            var item = Ui.Item(c, () => Plan.Change(_ => n.Color = c), n.Color == c);
            if (item.Header is DockPanel h)
            {
                var dot = Ui.Dot(c, 10);
                dot.Margin = new Thickness(0, 0, 10, 0);
                h.Children.Insert(h.Children.Count - 1, dot);
            }
            colors.Items.Add(item);
        }
        colors.Items.Add(new Separator());
        colors.Items.Add(Ui.Item("Custom color…", () => PickColor(n), Palette.IsCustom(n.Color)));
        menu.Items.Add(colors);
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item("Delete", () => DeleteNote(n), glyph: ""));
        return menu;
    }

    /// <summary>The open note on the right: color, pin, desktop and delete above a big text box (first line = title).</summary>
    private UIElement NoteEditor(Note n)
    {
        var panel = new DockPanel { Margin = new Thickness(18, 0, 0, 0) };
        var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Ui.IconButton(n.Pinned ? "" : "", n.Pinned ? "Unpin" : "Pin to the top (pinned notes also show on Today)", () => { SaveNoteNow(); Plan.Change(_ => n.Pinned = !n.Pinned); }));
        right.Children.Add(Ui.IconButton("\uE8B9", "Add a picture (or paste one with Ctrl+V)", () => AddPictureFromFile(n)));
        right.Children.Add(Ui.IconButton("\uE73A", "Checklist (Ctrl+L): click a box to tick it", () =>
        {
            if (_noteEditor is not { } editor) return;
            editor.Focus();
            Checklist.MakeItems(editor);
        }));
        right.Children.Add(Ui.IconButton("", n.OnDesktop ? "Take off the desktop" : "Put on the desktop", () => Stickies.Toggle(n)));
        right.Children.Add(Ui.IconButton("", "Delete note", () => DeleteNote(n)));
        right.Children.Add(Ui.IconButton("", "Close note", () => { SaveNoteNow(); _openNote = null; Redraw(); }));
        DockPanel.SetDock(right, Dock.Right);
        tools.Children.Add(right);
        var colors = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in Palette.Names)
        {
            var dot = new Button
            {
                Width = 22,
                Height = 22,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 4, 0),
                Background = Brushes.Transparent,
                ToolTip = c,
                Content = new Border
                {
                    Width = 16,
                    Height = 16,
                    CornerRadius = new CornerRadius(8),
                    Background = Ui.Strong(c),
                    BorderBrush = Brushes.White,
                    BorderThickness = new Thickness(n.Color == c ? 2 : 0)
                }
            };
            Ui.AutomationName(dot, "Color " + c);
            dot.Click += (_, _) => { SaveNoteNow(); Plan.Change(_ => n.Color = c); };
            colors.Children.Add(dot);
        }
        var custom = new Button
        {
            Width = 22, Height = 22, Padding = new Thickness(0), Background = Brushes.Transparent, ToolTip = "Custom color…",
            Content = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
                Background = Palette.IsCustom(n.Color) ? Ui.Strong(n.Color)
                    : new LinearGradientBrush(Color.FromRgb(0xE5, 0x48, 0x4D), Color.FromRgb(0x4C, 0x8D, 0xFF), 45),
                BorderBrush = Brushes.White, BorderThickness = new Thickness(Palette.IsCustom(n.Color) ? 2 : 0)
            }
        };
        Ui.AutomationName(custom, "Custom color");
        custom.Click += (_, _) => PickColor(n);
        colors.Children.Add(custom);
        colors.HorizontalAlignment = HorizontalAlignment.Left;
        colors.Margin = new Thickness(0, 0, 0, 8);
        tools.Children.Add(new TextBlock { Text = "Note", FontSize = 13, Foreground = Ui.R("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) });
        DockPanel.SetDock(tools, Dock.Top);
        panel.Children.Add(tools);
        DockPanel.SetDock(colors, Dock.Top);
        panel.Children.Add(colors);

        var info = Ui.Muted($"Changed {Text.Day(DateOnly.FromDateTime(n.Updated), DateTime.Now).ToLowerInvariant()} {Text.Time(n.Updated)}  ·  made {n.Created:d MMM yyyy}", 11.5, new Thickness(4, 8, 0, 0));
        DockPanel.SetDock(info, Dock.Bottom);
        panel.Children.Add(info);

        // the title on its own line, a divider, then the rest (saved as one text: first line = title)
        var (firstLine, rest) = SplitNote(n.Text);
        var title = new TextBox
        {
            Text = firstLine,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Style = Ui.S("BareInput"),
            Padding = new Thickness(6, 5, 6, 3),   // the bare style applies Padding twice
            Background = Brushes.Transparent
        };
        Ui.AutomationName(title, "Note title");
        title.FontFamily = Checklist.Font;   // after the style, which sets its own
        var box = new TextBox
        {
            Text = rest,
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontSize = 14.5,
            Style = Ui.S("BareInput"),
            Padding = new Thickness(6, 3, 6, 3),
            Background = Brushes.Transparent,
            VerticalContentAlignment = VerticalAlignment.Top
        };
        Ui.AutomationName(box, "Note text");
        Checklist.Attach(box);
        _noteEditor = box;
        _noteTitle = title;
        var newline = n.Text.Contains("\r\n") || !n.Text.Contains('\n') ? "\r\n" : "\n";   // as the note had it
        string Joined() => box.Text.Length > 0 ? title.Text + newline + box.Text : title.Text;
        void Typed()
        {
            var text = Joined();
            _pendingNoteSave = () => EditNote(n, text, this);
            _noteSave.Stop();
            _noteSave.Start();
            if (_cardTexts.TryGetValue(n.Id, out var card))
            {
                var typed = new Note { Text = text };
                card.Title.Text = typed.Title;
                card.Body.Text = Preview(typed);
            }
        }
        title.TextChanged += (_, _) => Typed();
        box.TextChanged += (_, _) => Typed();
        // Enter or Down in the title goes on to the text; Up on the text's first line or Backspace at its start goes back
        title.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Down && Keyboard.Modifiers == ModifierKeys.None)
            {
                box.Focus();
                box.CaretIndex = 0;
                e.Handled = true;
            }
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None || box.SelectionLength > 0) return;
            if ((e.Key == Key.Back && box.CaretIndex == 0) || (e.Key == Key.Up && box.GetLineIndexFromCharacterIndex(box.CaretIndex) <= 0))
            {
                title.Focus();
                title.CaretIndex = title.Text.Length;
                e.Handled = true;
            }
        };
        foreach (var t in new[] { title, box }) PicturesIn(t, n);
        if (_noteSave.Tag is null)
        {
            _noteSave.Tag = true;
            _noteSave.Tick += (_, _) => SaveNoteNow();
        }

        var pictures = Pictures(n);
        DockPanel.SetDock(pictures, Dock.Bottom);
        var sheet = new DockPanel();
        DockPanel.SetDock(title, Dock.Top);
        sheet.Children.Add(title);
        var line = new Border { Height = 1, Background = Ui.Strong(n.Color), Opacity = 0.55, Margin = new Thickness(10, 0, 10, 4) };
        DockPanel.SetDock(line, Dock.Top);
        sheet.Children.Add(line);
        sheet.Children.Add(pictures);
        sheet.Children.Add(box);
        var page = new Border { Background = Ui.Tint(n.Color), CornerRadius = new CornerRadius(8), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(1), Child = sheet };
        page.IsKeyboardFocusWithinChanged += (_, _) => page.BorderBrush = page.IsKeyboardFocusWithin ? Ui.Strong(n.Color) : Ui.R("Line");
        // a click anywhere on the sheet below the text puts the caret at the end
        page.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == page || e.OriginalSource == sheet) { box.Focus(); box.CaretIndex = box.Text.Length; } };
        panel.Children.Add(page);
        return panel;
    }

    /// <summary>Saves what's been typed in the editor now (before the page is drawn again or the note changes).</summary>
    private void SaveNoteNow()
    {
        _noteSave.Stop();
        var save = _pendingNoteSave;
        _pendingNoteSave = null;
        save?.Invoke();
    }

    /// <summary>
    /// A note's text changed (in the editor or a sticky): saved without drawing the pages again, and the other one showing it follows.
    /// </summary>
    public static void EditNote(Note n, string text, object source)
    {
        if (n.Text == text) return;
        Plan.Change(_ =>
        {
            n.Text = text;
            n.Updated = DateTime.Now;
        }, quiet: true);
        if (source is not StickyWindow) Stickies.Refresh(n);
        if (source is not MainWindow) App.Current.Window?.NoteChangedElsewhere(n);
    }

    /// <summary>A sticky changed a note: its card follows, and the editor too when it shows that note and isn't being typed in.</summary>
    public void NoteChangedElsewhere(Note n)
    {
        if (_cardTexts.TryGetValue(n.Id, out var card))
        {
            card.Title.Text = n.Title;
            card.Body.Text = Preview(n);
        }
        if (_page == "Notes" && _openNote == n.Id && _noteEditor is { IsKeyboardFocusWithin: false } box && _noteTitle is { IsKeyboardFocusWithin: false } title)
        {
            // its own save finds nothing changed
            var (firstLine, rest) = SplitNote(n.Text);
            if (title.Text != firstLine) title.Text = firstLine;
            if (box.Text != rest) box.Text = rest;
        }
    }

    private void NewNote()
    {
        SaveNoteNow();
        var note = new Note { Color = Plan.Data.Notes.OrderByDescending(x => x.Created).FirstOrDefault()?.Color ?? "Yellow" };
        Plan.Change(d => d.Notes.Add(note));
        _openNote = note.Id;
        _noteQuery = "";
        Go("Notes");
        Dispatcher.BeginInvoke(() => _noteTitle?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void DeleteNote(Note n)
    {
        SaveNoteNow();
        if (n.Text.Trim().Length > 0 && !Dialog.Confirm(this, "Delete this note?", $"\"{n.Title}\" will be gone for good.", "Delete")) return;
        Stickies.Close(n.Id);
        Plan.Change(d => d.Notes.Remove(n));
        if (_openNote == n.Id) _openNote = null;
        NotePictures.Forget(n);
    }
}
