using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlanDeck.Services;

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

    /// <summary>A note is gone (from the app, a sticky or the phone): its pictures go with it.</summary>
    public static void Forget(Note n)
    {
        foreach (var file in n.Images) Delete(file);
    }

    /// <summary>Opens the picture in the PC's own picture viewer.</summary>
    public static void Open(string file)
    {
        var path = PathOf(file);
        if (File.Exists(path)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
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
