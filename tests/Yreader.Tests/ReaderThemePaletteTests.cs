using Yreader.App.Models;
using Yreader.Core.Models;

namespace Yreader.Tests;

public sealed class ReaderThemePaletteTests
{
    [Theory]
    [InlineData("Mist", false, "#FFFFFFFF", "#FF1B2834", "#FFF2F5F8")]
    [InlineData("Sepia", false, "#FFF3EDD7", "#FF5C4A36", "#FFE8DFC2")]
    [InlineData("Mist", true, "#FF111624", "#FFD9DFED", "#FF191F32")]
    [InlineData("Sepia", true, "#FF322E26", "#FFF4D69E", "#FF413B31")]
    public void Theme_and_day_night_mode_select_independent_palettes(string theme, bool dark,
        string background, string foreground, string sidebar)
    {
        var settings = new ReaderAppearanceSettings { Theme = theme, DarkTheme = dark };
        var palette = ReaderThemePalette.For(settings);
        Assert.Equal(background, palette.Background);
        Assert.Equal(foreground, palette.Foreground);
        Assert.Equal(sidebar, palette.SideBackground);
        Assert.Equal(theme, settings.Theme);
        Assert.Equal(dark, settings.DarkTheme);
    }

    [Theory]
    [InlineData("Sepia", "#FF4E483B", "#FF524B3D", "#FF9A8867")]
    [InlineData("Mist", "#FF303757", "#FF303757", "#FFAAB5CD")]
    public void Night_selection_navigation_and_secondary_text_match_reference_pixels(string theme,
        string selection, string navigation, string secondary)
    {
        var palette = ReaderThemePalette.Get(theme, true);
        Assert.Equal(selection, palette.SelectionOverlay);
        Assert.Equal(navigation, palette.NavigationSelection);
        Assert.Equal(secondary, palette.SecondaryText);
    }
}
