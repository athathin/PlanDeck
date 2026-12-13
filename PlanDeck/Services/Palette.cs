namespace PlanDeck.Services;

/// <summary>The colors events and notes can have: a strong one (dots, chips, the sticky's bar) and a dark tint (note backgrounds).</summary>
internal static class Palette
{
    public static readonly string[] Names = ["Purple", "Blue", "Teal", "Green", "Yellow", "Orange", "Red", "Pink", "Gray"];

    /// <summary>A color of the user's own: "#RRGGBB".</summary>
    public static bool IsCustom(string name) =>
        name.Length == 7 && name[0] == '#' && name.Skip(1).All(Uri.IsHexDigit);

    /// <summary>One of the nine names, or a color of the user's own.</summary>
    public static bool Valid(string name) => Names.Contains(name) || IsCustom(name);

    public static string Strong(string name) => IsCustom(name) ? name.ToUpperInvariant() : name switch
    {
        "Blue" => "#4C8DFF",
        "Teal" => "#2EC4B6",
        "Green" => "#3DD68C",
        "Yellow" => "#F5C542",
        "Orange" => "#F58A42",
        "Red" => "#E5484D",
        "Pink" => "#E86BB8",
        "Gray" => "#9A9DB0",
        _ => "#7C5CFF"
    };

    /// <summary>A background with a hint of the color: dark (readable white text on it), or pale in the light theme.</summary>
    public static string Tint(string name) => DeckUpdates.Theme.IsLight ? Lighten(Strong(name)) : IsCustom(name) ? Darken(name) : name switch
    {
        "Blue" => "#1E2A44",
        "Teal" => "#1B3533",
        "Green" => "#1D3527",
        "Yellow" => "#3A3320",
        "Orange" => "#3D2A1E",
        "Red" => "#3D2023",
        "Pink" => "#3A2033",
        "Gray" => "#2A2C35",
        _ => "#2A2346"
    };

    /// <summary>A custom color's dark tint: a fifth of it over the app's dark background, like the nine's tints.</summary>
    private static string Darken(string hex)
    {
        int C(int at, int bg) => (int)Math.Round(Convert.ToInt32(hex.Substring(at, 2), 16) * 0.22 + bg * 0.78, MidpointRounding.AwayFromZero);   // as the phone rounds
        return $"#{C(1, 0x1A):X2}{C(3, 0x1B):X2}{C(5, 0x24):X2}";
    }

    /// <summary>The light theme's tint: a sixth of the color over white.</summary>
    private static string Lighten(string hex)
    {
        int C(int at) => (int)Math.Round(Convert.ToInt32(hex.Substring(at, 2), 16) * 0.17 + 255 * 0.83);
        return $"#{C(1):X2}{C(3):X2}{C(5):X2}";
    }
}
