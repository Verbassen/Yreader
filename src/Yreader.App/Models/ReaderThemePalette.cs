using Yreader.Core.Models;

namespace Yreader.App.Models;

public sealed record ReaderThemePalette(
    string Background, string Foreground, string SideBackground, string SearchBackground,
    string Surface, string Panel, string Input, string Border,
    string Accent, string AccentHover, string Track, string PrimaryText, string SecondaryText,
    string HoverOverlay, string SelectionOverlay, string NavigationSelection)
{
    private static readonly ReaderThemePalette MistDay = new(
        "#FFFFFFFF", "#FF1B2834", "#FFF2F5F8", "#FFFFFFFF",
        "#FFFFFFFF", "#FFF2F5F8", "#FFFFFFFF", "#FFDCE3E9",
        "#FF305C84", "#FF47749D", "#FFDBE5EF", "#FF1B2834", "#FF5D6D7B",
        "#FFEBF2F7", "#FFE0EBF5", "#FFE0EBF5");

    private static readonly ReaderThemePalette SepiaDay = new(
        "#FFF3EDD7", "#FF5C4A36", "#FFE8DFC2", "#FFF5EFD9",
        "#FFF1E9CE", "#FFE7DDBA", "#FFF8F2DE", "#FFD1C49E",
        "#FF79501F", "#FF95652C", "#FFC4AE70", "#FF5C4A36", "#FF88745B",
        "#0D5C4A36", "#185C4A36", "#145C4A36");

    private static readonly ReaderThemePalette MistNight = new(
        "#FF111624", "#FFD9DFED", "#FF191F32", "#FF1D253B",
        "#FF111624", "#FF191F32", "#FF1D253B", "#FF323B52",
        "#FFB6B9FC", "#FFD1D3FF", "#FF424B66", "#FFD9DFED", "#FFAAB5CD",
        "#FF262F49", "#FF303757", "#FF303757");

    private static readonly ReaderThemePalette SepiaNight = new(
        "#FF322E26", "#FFF4D69E", "#FF413B31", "#FF322E26",
        "#FF322E26", "#FF413B31", "#FF4E483B", "#FF4E483B",
        "#FFF4D69E", "#FFFFE3AE", "#FF524B3D", "#FFF4D69E", "#FF9A8867",
        "#FF4E483B", "#FF4E483B", "#FF524B3D");

    // Interface accents are independent of the user's document ink and paper.
    public string Action => Accent;
    public string ActionText => this == MistNight || this == SepiaNight ? "#141A28" : "#FFFFFF";
    public string Tint => this == MistNight ? "#303757" : this == SepiaNight ? "#554936"
        : this == SepiaDay ? "#E9DCB6" : "#E0EBF5";
    public string Muted => this == MistNight ? "#B1BDD6" : this == SepiaNight ? "#DBC89E"
        : this == SepiaDay ? "#705C41" : SecondaryText;
    public string Warning => this == MistNight || this == SepiaNight ? "#FFBCAD" : "#AC392B";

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
