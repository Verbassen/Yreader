using Yreader.Core.Models;

namespace Yreader.App.Models;

public sealed record ReaderThemePalette(
    string Background, string Foreground, string SideBackground, string SearchBackground,
    string Surface, string Panel, string Input, string Border,
    string Accent, string AccentHover, string Track, string PrimaryText, string SecondaryText,
    string HoverOverlay, string SelectionOverlay, string NavigationSelection)
{
    private static readonly ReaderThemePalette MistDay = new(
        "#FFFAFAFA", "#FF1F1F1F", "#FFF3F3F3", "#FFFAFAFA",
        "#FFF3F3F3", "#FFE8E8E8", "#FFFEFEFE", "#FFE1E1E1",
        "#FF404040", "#FF5A5A5A", "#FFD7D7D7", "#FF202020", "#FF858585",
        "#0C000000", "#14000000", "#12000000");

    private static readonly ReaderThemePalette SepiaDay = new(
        "#FFF3EDD7", "#FF5C4A36", "#FFE8DFC2", "#FFF5EFD9",
        "#FFF1E9CE", "#FFE7DDBA", "#FFF8F2DE", "#FFD1C49E",
        "#FF79501F", "#FF95652C", "#FFC4AE70", "#FF5C4A36", "#FF88745B",
        "#0D5C4A36", "#185C4A36", "#145C4A36");

    // Opaque base colors sampled from the user's reference PNGs; not estimated alpha overlays.
    private static readonly ReaderThemePalette MistNight = new(
        "#FF444444", "#FFC6C6C6", "#FF515151", "#FF444444",
        "#FF444444", "#FF515151", "#FF5C5C5C", "#FF5C5C5C",
        "#FFC6C6C6", "#FFE0E0E0", "#FF606060", "#FFC6C6C6", "#FF8B8B8B",
        "#FF5C5C5C", "#FF5C5C5C", "#FF606060");

    private static readonly ReaderThemePalette SepiaNight = new(
        "#FF322E26", "#FFF4D69E", "#FF413B31", "#FF322E26",
        "#FF322E26", "#FF413B31", "#FF4E483B", "#FF4E483B",
        "#FFF4D69E", "#FFFFE3AE", "#FF524B3D", "#FFF4D69E", "#FF9A8867",
        "#FF4E483B", "#FF4E483B", "#FF524B3D");

    public static ReaderThemePalette For(ReaderAppearanceSettings appearance) => Get(appearance.Theme, appearance.DarkTheme);

    public static ReaderThemePalette Get(string? theme, bool dark)
    {
        var sepia = string.Equals(theme, "Sepia", StringComparison.OrdinalIgnoreCase);
        return (sepia, dark) switch
        {
            (true, true) => SepiaNight,
            (true, false) => SepiaDay,
            (false, true) => MistNight,
            _ => MistDay
        };
    }
}
