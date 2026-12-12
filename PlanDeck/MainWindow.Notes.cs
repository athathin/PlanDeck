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
        var cards = new WrapPanel();
        void Fill()
        {
            cards.Children.Clear();
            _cardTexts.Clear();
            var words = _noteQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var notes = Plan.Data.Notes.Where(n => words.All(w => n.Text.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(n => n.Pinned).ThenByDescending(n => n.Updated).ToList();
            if (notes.Count == 0)
                cards.Children.Add(Rows.Empty(words.Length > 0 ? "No notes match." : "No notes yet. New note makes one; Put on desktop makes it a sticky."));
            foreach (var n in notes) cards.Children.Add(NoteCard(n, 204, 160));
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
        left.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cards });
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
        DockPanel.SetDock(marks, Dock.Right);
        foot.Children.Add(marks);
        foot.Children.Add(new TextBlock { Text = Text.Day(DateOnly.FromDateTime(n.Updated), DateTime.Now) + (Checklist.Count(n.Text) is { } done ? "  ·  " + done : ""), FontSize = 11.5, Foreground = Ui.R("Muted") });
        DockPanel.SetDock(foot, Dock.Bottom);
        body.Children.Add(foot);
        var title = new TextBlock { Text = n.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(title, Dock.Top);
        body.Children.Add(title);
        var preview = new TextBlock { Text = Preview(n), FontSize = 12.5, Foreground = Ui.R("Muted"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 4, 0, 0) };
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

    private static string Preview(Note n)
    {
        var rest = n.Text.Split('\n', 2) is { Length: 2 } parts ? parts[1].Trim() : "";
        return rest.Length > 400 ? rest[..400] : rest;
    }

    private ContextMenu NoteMenu(Note n)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item(n.Pinned ? "Unpin" : "Pin to Today", () => Plan.Change(_ => n.Pinned = !n.Pinned), glyph: ""));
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
        right.Children.Add(Ui.IconButton(n.Pinned ? "" : "", n.Pinned ? "Unpin" : "Pin to Today", () => Plan.Change(_ => n.Pinned = !n.Pinned)));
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
        tools.Children.Add(colors);
        DockPanel.SetDock(tools, Dock.Top);
        panel.Children.Add(tools);

        var info = Ui.Muted($"Changed {Text.Day(DateOnly.FromDateTime(n.Updated), DateTime.Now).ToLowerInvariant()} {Text.Time(n.Updated)}  ·  made {n.Created:d MMM yyyy}", 11.5, new Thickness(4, 8, 0, 0));
        DockPanel.SetDock(info, Dock.Bottom);
        panel.Children.Add(info);

        var box = new TextBox
        {
            Text = n.Text,
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontSize = 14.5,
            Padding = new Thickness(8, 6, 8, 6),
            Background = Ui.Tint(n.Color),
            VerticalContentAlignment = VerticalAlignment.Top
        };
        Ui.AutomationName(box, "Note text");
        Checklist.Attach(box);
        _noteEditor = box;
        box.TextChanged += (_, _) =>
        {
            var text = box.Text;
            _pendingNoteSave = () => EditNote(n, text, this);
            _noteSave.Stop();
            _noteSave.Start();
            if (_cardTexts.TryGetValue(n.Id, out var card))
            {
                card.Title.Text = text.Split('\n', 2)[0].Trim() is { Length: > 0 } t ? t : "Empty note";
                card.Body.Text = Preview(new Note { Text = text });
            }
        };
        if (_noteSave.Tag is null)
        {
            _noteSave.Tag = true;
            _noteSave.Tick += (_, _) => SaveNoteNow();
        }
        panel.Children.Add(box);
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
        if (_page == "Notes" && _openNote == n.Id && _noteEditor is { IsKeyboardFocusWithin: false } box && box.Text != n.Text)
        {
            box.Text = n.Text;   // its own save finds nothing changed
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
        Dispatcher.BeginInvoke(() => _noteEditor?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void DeleteNote(Note n)
    {
        SaveNoteNow();
        if (n.Text.Trim().Length > 0 && !Dialog.Confirm(this, "Delete this note?", $"\"{n.Title}\" will be gone for good.", "Delete")) return;
        Stickies.Close(n.Id);
        Plan.Change(d => d.Notes.Remove(n));
        if (_openNote == n.Id) _openNote = null;
    }
}
