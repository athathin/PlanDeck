using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>The Notes page's extras: the notes' own order (drag a card onto another), custom colors and pictures in notes.</summary>
internal sealed partial class MainWindow
{
    private const string NoteDrag = "PlanDeck.Note";
    private bool _cardDragged;

    /// <summary>
    /// The notes as the page shows them: pinned first, then in the order the user dragged them into (new notes, which have no place
    /// yet, come first), or newest first while they never did.
    /// </summary>
    private static List<Note> SortedNotes() =>
        Plan.Data.Notes.OrderByDescending(n => n.Pinned)
            .ThenBy(n => n.Order is null ? 0 : 1)
            .ThenBy(n => n.Order ?? 0)
            .ThenByDescending(n => n.Updated).ToList();

    /// <summary>Dragging a card onto another puts it before that one (and pinned or not like it).</summary>
    private void DragToReorder(Button button, Border card, Note n)
    {
        Point? down = null;
        button.PreviewMouseLeftButtonDown += (_, e) => { down = e.GetPosition(this); _cardDragged = false; };
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            down = null;
            if (_cardDragged) e.Handled = true;   // the drag isn't a click
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - start;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance * 2 && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
            down = null;
            _cardDragged = true;
            SaveNoteNow();
            button.Opacity = 0.5;
            DragDrop.DoDragDrop(button, new DataObject(NoteDrag, n.Id), DragDropEffects.Move);
            button.Opacity = 1;
        };
        button.AllowDrop = true;
        var normal = card.BorderBrush;
        var thick = card.BorderThickness;
        button.DragEnter += (_, e) =>
        {
            if (e.Data.GetData(NoteDrag) is string id && id != n.Id)
            {
                card.BorderBrush = Ui.R("Accent");
                card.BorderThickness = new Thickness(2);
            }
        };
        button.DragLeave += (_, _) => { card.BorderBrush = normal; card.BorderThickness = thick; };
        button.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetData(NoteDrag) is string ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        button.Drop += (_, e) =>
        {
            card.BorderBrush = normal;
            card.BorderThickness = thick;
            if (e.Data.GetData(NoteDrag) is not string id || id == n.Id) return;
            e.Handled = true;
            MoveNote(id, n);
        };
    }

    /// <summary>Puts the note <paramref name="id"/> just before <paramref name="before"/>; every note then has a place of its own.</summary>
    private static void MoveNote(string id, Note before)
    {
        Plan.Change(_ =>
        {
            var order = SortedNotes();
            if (order.FirstOrDefault(x => x.Id == id) is not { } moved) return;
            order.Remove(moved);
            order.Insert(order.IndexOf(before), moved);
            moved.Pinned = before.Pinned;
            for (var i = 0; i < order.Count; i++) order[i].Order = i;
        });
    }

    private void PickColor(Note n)
    {
        SaveNoteNow();
        if (ColorPicker.Pick(this, n.Color) is { } c) Plan.Change(_ => n.Color = c);
    }

    // ---- pictures ----

    /// <summary>Ctrl+V of a picture (a screenshot, a copied image or image files) or dropping image files adds them to the note.</summary>
    private void PicturesIn(TextBox box, Note n)
    {
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && NotePictures.FromClipboard() is { Count: > 0 } added)
            {
                AddPictures(n, added);
                e.Handled = true;
            }
        };
        box.AllowDrop = true;
        box.PreviewDragOver += (_, e) =>
        {
            if (NotePictures.ImageFiles(e.Data).Count > 0)
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        };
        box.PreviewDrop += (_, e) =>
        {
            var files = NotePictures.ImageFiles(e.Data);
            if (files.Count == 0) return;
            e.Handled = true;
            AddPictures(n, files.Select(NotePictures.Copy).OfType<string>().ToList());
        };
    }

    private void AddPictureFromFile(Note n)
    {
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add a picture",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp;*.tif;*.tiff",
            Multiselect = true
        };
        if (pick.ShowDialog(this) != true) return;
        AddPictures(n, pick.FileNames.Select(NotePictures.Copy).OfType<string>().ToList());
    }

    private void AddPictures(Note n, List<string> files)
    {
        if (files.Count == 0) return;
        SaveNoteNow();
        Plan.Change(_ =>
        {
            n.Images.AddRange(files);
            n.Updated = DateTime.Now;
        });
    }

    /// <summary>The note's pictures under its text: a click opens one, right-click copies or removes it.</summary>
    private FrameworkElement Pictures(Note n)
    {
        var wrap = new WrapPanel { Margin = new Thickness(6, 0, 6, 6) };
        foreach (var file in n.Images.ToList())
        {
            var image = NotePictures.Load(file, 240);
            var path = NotePictures.PathOf(file);
            var b = new Button
            {
                Padding = new Thickness(0),
                Margin = new Thickness(2),
                Background = Brushes.Transparent,
                ToolTip = image is null ? "This picture is missing" : "Open the picture",
                Content = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    ClipToBounds = true,
                    Child = image is null
                        ? Ui.Muted("Missing picture", 11.5, new Thickness(8))
                        : new Image { Source = image, MaxHeight = 110, MaxWidth = 160, Stretch = Stretch.Uniform }
                }
            };
            Ui.AutomationName(b, "Picture " + file);
            b.Click += (_, _) =>
            {
                if (File.Exists(path)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            };
            var menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Open", () => { if (File.Exists(path)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }));
            menu.Items.Add(Ui.Item("Copy", () =>
            {
                if (NotePictures.Load(file, 0) is { } full) Clipboard.SetImage(full);
            }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("Remove from the note", () =>
            {
                SaveNoteNow();
                Plan.Change(_ => n.Images.Remove(file));
                NotePictures.Delete(file);
            }));
            b.ContextMenu = menu;
            wrap.Children.Add(b);
        }
        return wrap;
    }
}

/// <summary>Pictures in notes: files in the data folder's "images" folder, named by the note's Images.</summary>
internal static class NotePictures
{
    private static readonly string[] Kinds = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff"];

    public static string Folder
    {
        get
        {
            var dir = Path.Combine(Paths.Data, "images");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string PathOf(string file) => Path.Combine(Folder, Path.GetFileName(file));

    /// <summary>The picture, made <paramref name="width"/> pixels wide for a thumbnail (0 = full size); null when it's gone or broken.</summary>
    public static BitmapImage? Load(string file, int width)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;   // the file isn't kept open
            image.UriSource = new Uri(PathOf(file));
            if (width > 0) image.DecodePixelWidth = width;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    public static void Delete(string file)
    {
        try { File.Delete(PathOf(file)); } catch { }
    }

    /// <summary>Image files being dropped or pasted.</summary>
    public static List<string> ImageFiles(IDataObject data) =>
        data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(f => Kinds.Contains(Path.GetExtension(f).ToLowerInvariant()) && File.Exists(f)).ToList()
            : [];

    /// <summary>Copies a picture file into the folder; its new name, or null when it couldn't be copied.</summary>
    public static string? Copy(string source)
    {
        try
        {
            var name = NewName(Path.GetExtension(source).ToLowerInvariant());
            File.Copy(source, PathOf(name));
            return name;
        }
        catch { return null; }
    }

    /// <summary>The pictures on the clipboard, saved into the folder (none when it holds text or nothing usable).</summary>
    public static List<string>? FromClipboard()
    {
        try
        {
            var data = Clipboard.GetDataObject();
            if (data is null) return null;
            var files = ImageFiles(data);
            if (files.Count > 0) return files.Select(Copy).OfType<string>().ToList();
            BitmapSource? bitmap = null;
            // a PNG keeps the screenshot's real colors; Windows' plain bitmap loses transparency
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream png)
                bitmap = BitmapDecoder.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            else if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } dib)
                bitmap = new FormatConvertedBitmap(dib, PixelFormats.Bgr32, null, 0);
            if (bitmap is null) return null;
            var name = NewName(".png");
            using (var out_ = File.Create(PathOf(name)))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(out_);
            }
            return [name];
        }
        catch { return null; }
    }

    private static string NewName(string ext) => $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}{ext}";
}
