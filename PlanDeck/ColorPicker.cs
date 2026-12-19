using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>"Custom color…" for a note: a grid of colors to click, or a #RRGGBB of the user's own, with a preview of the note.</summary>
internal sealed class ColorPicker : Window
{
    private string? _picked;

    private ColorPicker(Window owner, string current)
    {
        var start = Palette.IsCustom(current) ? current : Palette.Strong(current);
        var panel = new StackPanel { Width = 372 };
        panel.Children.Add(new TextBlock { Text = "Custom color", FontSize = 18, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(Ui.Muted("Pick one, or type a color code like #4C8DFF. The note's background is a dark shade of it.", 12.5, new Thickness(0, 4, 0, 12)));

        var preview = new Border { Height = 46, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(0, 3, 0, 0) };
        var previewText = new TextBlock { Text = "How the note looks", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        preview.Child = previewText;
        var hex = new TextBox { Text = start, Width = 110, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
        Ui.AutomationName(hex, "Color code");
        void Show(string c)
        {
            preview.Background = Ui.Tint(c);
            preview.BorderBrush = Ui.Strong(c);
            _picked = c;
        }

        var grid = new UniformGrid { Columns = 12 };
        foreach (var light in new[] { 0.72, 0.6, 0.45 })
            for (var h = 0; h < 12; h++)
                grid.Children.Add(Swatch(FromHsl(h * 30, light > 0.7 ? 0.75 : 0.7, light)));
        foreach (var gray in new[] { 0xF2, 0xC8, 0x9A, 0x74, 0x55, 0x40 })
            grid.Children.Add(Swatch($"#{gray:X2}{gray:X2}{gray + 8:X2}"));
        panel.Children.Add(grid);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        row.Children.Add(new TextBlock { Text = "Color code", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        row.Children.Add(hex);
        panel.Children.Add(row);
        panel.Children.Add(preview);
        hex.TextChanged += (_, _) =>
        {
            var t = hex.Text.Trim();
            if (!t.StartsWith('#')) t = "#" + t;
            if (Palette.IsCustom(t)) Show(t.ToUpperInvariant());
        };
        Show(start.ToUpperInvariant());
        Ui.OnTheme(this, () => { if (_picked is not null) Show(_picked); });

        var (buttons, ok, _) = Dialog.Buttons("Use this color", "Cancel");
        ok.Click += (_, _) => DialogResult = true;
        panel.Children.Add(buttons);
        Dialog.Card(this, owner, "Custom color", panel);
        SizeToContent = SizeToContent.WidthAndHeight;

        Button Swatch(string c)
        {
            var b = new Button
            {
                Width = 26, Height = 26, Margin = new Thickness(2), Padding = new Thickness(0), Background = Brushes.Transparent, ToolTip = c,
                Content = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Ui.Strong(c) }
            };
            Ui.AutomationName(b, "Color " + c);
            b.Click += (_, _) => hex.Text = c;
            return b;
        }
    }

    /// <summary>The color picked ("#RRGGBB"), or null when cancelled.</summary>
    public static string? Pick(Window owner, string current)
    {
        var w = new ColorPicker(owner, current);
        return w.ShowDialog() == true ? w._picked : null;
    }

    private static string FromHsl(double h, double s, double l)
    {
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = l - c / 2;
        var (r, g, b) = (h / 60) switch
        {
            < 1 => (c, x, 0d), < 2 => (x, c, 0d), < 3 => (0d, c, x), < 4 => (0d, x, c), < 5 => (x, 0d, c), _ => (c, 0d, x)
        };
        int B(double v) => (int)Math.Round((v + m) * 255);
        return $"#{B(r):X2}{B(g):X2}{B(b):X2}";
    }
}
