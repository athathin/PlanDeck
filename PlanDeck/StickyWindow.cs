using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>The notes on the desktop: opened at start, and kept in step with the data (a deleted or recolored note follows).</summary>
internal static class Stickies
{
    private static readonly Dictionary<string, StickyWindow> Open = [];
    private static bool _watching;

    /// <summary>PlanDeck is exiting: the stickies close but stay on the desktop for the next start.</summary>
    public static bool Exiting { get; set; }

    public static void OpenAll()
    {
        Watch();
        foreach (var n in Plan.Data.Notes.Where(n => n.OnDesktop)) Show(n, focus: false);
    }

    private static void Watch()
    {
        if (_watching) return;
        _watching = true;
        Plan.Changed += Sync;
    }

    /// <summary>A new empty sticky note, a little below and right of the last one.</summary>
    public static void New()
    {
        Watch();
        var area = SystemParameters.WorkArea;
        var last = Open.Values.LastOrDefault();
        var note = new Note
        {
            OnDesktop = true,
            Color = Plan.Data.Notes.OrderByDescending(x => x.Created).FirstOrDefault()?.Color ?? "Yellow",
            X = last is not null ? last.Left + 30 : area.Right - 340,
            Y = last is not null ? last.Top + 30 : area.Top + 40
        };
        Plan.Change(d => d.Notes.Add(note));
        Show(note, focus: true);
    }

    /// <summary>Puts a note on the desktop, or takes it off (the note stays in PlanDeck).</summary>
    public static void Toggle(Note n)
    {
        Watch();
        if (n.OnDesktop)
        {
            Plan.Change(_ => n.OnDesktop = false);
            return;
        }
        Plan.Change(_ => n.OnDesktop = true);
        Show(n, focus: true);
    }

    public static void Show(Note n, bool focus)
    {
        if (!Open.TryGetValue(n.Id, out var w))
        {
            w = new StickyWindow(n);
            Open[n.Id] = w;
            w.Closed += (_, _) => Open.Remove(n.Id);
            w.Show();
        }
        if (focus)
        {
            w.Activate();
            w.FocusText();
        }
    }

    /// <summary>Closes a note's sticky (when the note is deleted).</summary>
    public static void Close(string id)
    {
        if (Open.TryGetValue(id, out var w)) w.CloseQuietly();
    }

    /// <summary>The note's text changed in the window: the sticky shows it too.</summary>
    public static void Refresh(Note n)
    {
        if (Open.TryGetValue(n.Id, out var w)) w.ShowText();
    }

    /// <summary>Saves what's being typed in the stickies (at exit).</summary>
    public static void SaveAll()
    {
        foreach (var w in Open.Values.ToList()) w.SaveNow();
    }

    private static void Sync()
    {
        foreach (var (id, w) in Open.ToList())
        {
            if (Plan.Data.Notes.FirstOrDefault(n => n.Id == id) is not { OnDesktop: true } note) w.CloseQuietly();
            else w.ShowLook();
        }
        foreach (var n in Plan.Data.Notes.Where(n => n.OnDesktop && !Open.ContainsKey(n.Id)).ToList()) Show(n, focus: false);
    }
}

/// <summary>
/// One note on the desktop: a small window in the note's color with a bar on top (new sticky, menu, close) and the text under it.
/// Typing saves; moving and resizing are remembered. Closing takes it off the desktop; the note stays in PlanDeck.
/// </summary>
internal sealed class StickyWindow : Window
{
    private readonly Note _note;
    private readonly TextBox _text = new()
    {
        AcceptsReturn = true,
        AcceptsTab = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontSize = 14.5,
        Padding = new Thickness(12, 8, 12, 8),
        BorderThickness = new Thickness(0)
    };
    private readonly Border _bar = new() { Height = 32 };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _savePlace = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _quiet;
    private bool _closing;
    private bool _showing;

    public StickyWindow(Note note)
    {
        _note = note;
        Title = "Sticky note: " + note.Title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        // no frame at all (WindowStyle None alone leaves a white line on top), resizable from every edge
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });
        ShowInTaskbar = false;
        Topmost = note.OnTop;
        Width = Math.Max(200, note.Width);
        Height = Math.Max(160, note.Height);
        MinWidth = 180;
        MinHeight = 120;
        FontFamily = new FontFamily("Segoe UI");
        Foreground = Ui.R("Text");
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/icon.ico"));
        Place();

        _text.Style = Ui.S("BareInput");
        _text.Padding = new Thickness(6, 4, 6, 4);   // the theme applies Padding twice
        Ui.AutomationName(_text, "Sticky note text");
        Checklist.Attach(_text);
        var dock = new DockPanel();
        var bar = new DockPanel();
        var add = BarButton("", "New sticky note", Stickies.New);
        DockPanel.SetDock(add, Dock.Left);
        bar.Children.Add(add);
        var close = BarButton("", "Close sticky (the note stays in PlanDeck)", () => Stickies.Toggle(_note));
        Ui.AutomationName(close, "Close sticky");
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        var more = BarButton("", "More", () => { });
        more.Click += (_, _) => { var m = Menu(); m.PlacementTarget = more; m.IsOpen = true; };
        DockPanel.SetDock(more, Dock.Right);
        bar.Children.Add(more);
        bar.Children.Add(new Border { Background = Brushes.Transparent });   // the bar's middle drags the window
        _bar.Child = bar;
        _bar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { App.Current.ShowPage("Notes", null, _note.Id); return; }
            try { DragMove(); } catch (InvalidOperationException) { }
        };
        DockPanel.SetDock(_bar, Dock.Top);
        dock.Children.Add(_bar);
        dock.Children.Add(_text);
        Content = dock;
        ShowLook();
        ShowText();
        Ui.OnTheme(this, ShowLook);

        _text.TextChanged += (_, _) =>
        {
            if (_showing) return;
            _save.Stop();
            _save.Start();
        };
        _save.Tick += (_, _) => SaveNow();
        LocationChanged += (_, _) => PlaceChanged();
        SizeChanged += (_, _) => PlaceChanged();
        _savePlace.Tick += (_, _) =>
        {
            _savePlace.Stop();
            Plan.Change(_ =>
            {
                _note.X = Left;
                _note.Y = Top;
                _note.Width = ActualWidth;
                _note.Height = ActualHeight;
            }, quiet: true);
        };
        Deactivated += (_, _) => SaveNow();
        SourceInitialized += (_, _) => Native.RoundSmall(new WindowInteropHelper(this).Handle, 0x00483935);
        Closing += (_, _) =>
        {
            SaveNow();
            _closing = true;
            // Alt+F4 on a sticky takes it off the desktop, like its × button (not when PlanDeck exits: they come back next time)
            if (!_quiet && !Stickies.Exiting && _note.OnDesktop) Plan.Change(_ => _note.OnDesktop = false);
        };
    }

    /// <summary>Its saved place, or the top right when that's off every screen (a monitor was unplugged).</summary>
    private void Place()
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (_note.X is { } x && _note.Y is { } y && screen.IntersectsWith(new Rect(x + 20, y, Math.Max(40, Width - 40), 30)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = x;
            Top = y;
        }
        else
        {
            var area = SystemParameters.WorkArea;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = area.Right - Width - 24;
            Top = area.Top + 24;
        }
    }

    private void PlaceChanged()
    {
        if (!IsLoaded) return;
        _savePlace.Stop();
        _savePlace.Start();
    }

    private Button BarButton(string glyph, string tip, Action click)
    {
        var b = new Button
        {
            Content = Ui.Glyph(glyph, 12, Brushes.White),
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            ToolTip = tip,
            Focusable = false
        };
        Ui.AutomationName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    private ContextMenu Menu()
    {
        var menu = new ContextMenu();
        foreach (var c in Palette.Names)
        {
            var item = Ui.Item(c, () => Plan.Change(_ => _note.Color = c), _note.Color == c);
            if (item.Header is DockPanel h)
            {
                var dot = Ui.Dot(c, 10);
                dot.Margin = new Thickness(0, 0, 10, 0);
                h.Children.Insert(h.Children.Count - 1, dot);
            }
            menu.Items.Add(item);
        }
        menu.Items.Add(Ui.Item("Custom color…", () =>
        {
            SaveNow();
            if (ColorPicker.Pick(this, _note.Color) is { } c) Plan.Change(_ => _note.Color = c);
        }, Palette.IsCustom(_note.Color)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item("Keep on top of other windows", () =>
        {
            Plan.Change(_ => _note.OnTop = !_note.OnTop, quiet: true);
            Topmost = _note.OnTop;
        }, _note.OnTop));
        menu.Items.Add(Ui.Item(_note.Pinned ? "Unpin" : "Pin to the top", () => Plan.Change(_ => _note.Pinned = !_note.Pinned)));
        menu.Items.Add(Ui.Item("Open in PlanDeck", () => App.Current.ShowPage("Notes", null, _note.Id), glyph: ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item("Delete note", () =>
        {
            SaveNow();
            if (_note.Text.Trim().Length > 0 && !Dialog.Confirm(this, "Delete this note?", $"\"{_note.Title}\" will be gone for good.", "Delete")) return;
            CloseQuietly();
            Plan.Change(d => d.Notes.Remove(_note));
            NotePictures.Forget(_note);
        }, glyph: ""));
        return menu;
    }

    /// <summary>The note's color (bar and background).</summary>
    public void ShowLook()
    {
        _bar.Background = Ui.Strong(_note.Color);
        _text.Background = Ui.Tint(_note.Color);
        Background = Ui.Tint(_note.Color);
        Title = "Sticky note: " + _note.Title;
    }

    /// <summary>Shows the note's text (changed in the window), unless it's being typed in here.</summary>
    public void ShowText()
    {
        if (_text.IsKeyboardFocused && _text.Text.Length > 0) return;
        if (_text.Text == _note.Text) return;
        _showing = true;
        _text.Text = _note.Text;
        _showing = false;
    }

    public void SaveNow()
    {
        _save.Stop();
        if (_text.Text != _note.Text) MainWindow.EditNote(_note, _text.Text, this);
        Title = "Sticky note: " + _note.Title;
    }

    public void FocusText()
    {
        _text.Focus();
        _text.CaretIndex = _text.Text.Length;
    }

    /// <summary>Closes without asking or changing the note (it was taken off the desktop or deleted).</summary>
    public void CloseQuietly()
    {
        if (_closing) return;
        _quiet = true;
        SaveNow();
        Close();
    }
}
