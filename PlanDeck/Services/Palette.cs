namespace PlanDeck.Services;

/// <summary>The colors events and notes can have: a strong one (dots, chips, the sticky's bar) and a dark tint (note backgrounds).</summary>
internal static class Palette
{
    public static readonly string[] Names = ["Purple", "Blue", "Teal", "Green", "Yellow", "Orange", "Red", "Pink", "Gray"];

    public static string Strong(string name) => name switch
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

    /// <summary>A dark background with a hint of the color (readable white text on it).</summary>
    public static string Tint(string name) => name switch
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
}
