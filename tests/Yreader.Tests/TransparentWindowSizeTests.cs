using System.Text.Json;
using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.Tests;

public sealed class TransparentWindowSizeTests
{
    private readonly TransparentWindowSizePolicy _policy = new(640, 400);

    [Fact]
    public void First_Ctrl_B_entry_uses_current_reading_surface_dimensions()
    {
        Assert.Equal((420d, 304d), _policy.GetTransparentSize(new TransparentWindowSettings(), 420, 304));
    }

    [Fact]
    public void First_entry_uses_reading_surface_position_until_pure_mode_has_its_own_position()
    {
        Assert.False(_policy.HasTransparentPosition);
        Assert.Equal((320d, 145d, 420d, 304d), _policy.GetTransparentBounds(new(), 320, 145, 420, 304));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reentry_keeps_pure_origin_instead_of_adding_sidebar_and_toolbar_offsets(bool keepSize)
    {
        var settings = new TransparentWindowSettings { KeepWindowSizeOnExit = keepSize };
        _policy.RememberBounds(settings, 320.5, 145.25, 510, 225);
        for (var cycle = 0; cycle < 12; cycle++)
        {
            var normal = _policy.GetNormalBounds(settings, 320.5, 145.25, 510, 225);
            // Normal reading surface shifts inside the expanded window, possibly also moved by the user.
            var pure = _policy.GetTransparentBounds(settings, normal.Left + 300 + cycle * 17, normal.Top + 84, 420, 304);
            Assert.Equal((320.5, 145.25, 510d, 225d), pure);
        }
    }

    [Theory]
    [InlineData(100, 80, 700, 500)]
    [InlineData(260, 180, 280, 60)]
    [InlineData(-1480.5, -240.25, 350, 120)]
    public void Drag_and_left_top_resize_replace_pure_origin_and_size(double left, double top, double width, double height)
    {
        var settings = new TransparentWindowSettings();
        _policy.RememberBounds(settings, 400, 250, 450, 300);
        _policy.RememberBounds(settings, left, top, width, height);
        Assert.Equal((left, top, width, height), _policy.GetTransparentBounds(settings, 900, 600, 420, 304));
    }

    [Theory]
    [InlineData(double.NaN, 100, 400, 300)]
    [InlineData(100, double.PositiveInfinity, 400, 300)]
    [InlineData(100, 100, 0, 300)]
    public void Invalid_geometry_cannot_replace_last_pure_bounds(double left, double top, double width, double height)
    {
        var settings = new TransparentWindowSettings();
        _policy.RememberBounds(settings, 50, 60, 300, 200);
        _policy.RememberBounds(settings, left, top, width, height);
        Assert.Equal((50d, 60d, 300d, 200d), _policy.GetTransparentBounds(settings, 500, 600, 420, 304));
    }

    [Fact]
    public void Repeated_Ctrl_B_toggles_keep_transparent_dimensions_independent_of_normal_dimensions()
    {
        var settings = new TransparentWindowSettings();
        TransparentWindowSizePolicy.RememberSize(settings, 510, 225);
        for (var cycle = 0; cycle < 3; cycle++)
        {
            Assert.Equal((640d, 400d), _policy.GetNormalSize(settings, 510, 225));
            Assert.Equal((510d, 225d), _policy.GetTransparentSize(settings, 420, 304));
        }
    }

    [Fact]
    public void Keep_size_option_changes_exit_without_overwriting_transparent_size()
    {
        var settings = new TransparentWindowSettings { KeepWindowSizeOnExit = true };
        TransparentWindowSizePolicy.RememberSize(settings, 510, 225);
        Assert.Equal((510d, 225d), _policy.GetNormalSize(settings, 510, 225));
        settings.KeepWindowSizeOnExit = false;
        Assert.Equal((640d, 400d), _policy.GetNormalSize(settings, 510, 225));
        Assert.Equal((510d, 225d), _policy.GetTransparentSize(settings, 420, 304));
    }

    [Theory]
    [InlineData(false, 640, 400)]
    [InlineData(true, 510, 225)]
    public void Exit_keeps_current_window_location_independent_of_size_option(bool keepSize, double width, double height)
    {
        var settings = new TransparentWindowSettings { KeepWindowSizeOnExit = keepSize };
        var bounds = _policy.GetNormalBounds(settings, -1240, 731, 510, 225);
        Assert.Equal((-1240d, 731d, width, height), bounds);
    }

    [Fact]
    public void Latest_manual_resize_is_used_even_for_a_small_reading_strip()
    {
        var settings = new TransparentWindowSettings();
        TransparentWindowSizePolicy.RememberSize(settings, 510, 225);
        TransparentWindowSizePolicy.RememberSize(settings, 280, 60);
        Assert.Equal((280d, 60d), _policy.GetTransparentSize(settings, 420, 304));
    }

    [Fact]
    public void Transparent_size_and_exit_preference_survive_restart()
    {
        var settings = new AppSettings();
        settings.TransparentWindow.KeepWindowSizeOnExit = true;
        TransparentWindowSizePolicy.RememberSize(settings.TransparentWindow, 510, 225);
        var loaded = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        Assert.True(loaded.TransparentWindow.KeepWindowSizeOnExit);
        Assert.Equal((510d, 225d), _policy.GetTransparentSize(loaded.TransparentWindow, 420, 304));
    }

    [Fact]
    public void Retired_minimal_profile_does_not_affect_Ctrl_B_dimensions()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(
            """{"MinimalMode":{"LastWindowWidth":1200,"LastWindowHeight":900},"Shortcuts":{"TransparentTextMode":"Ctrl + B"}}""")!;
        Assert.False(settings.TransparentWindow.KeepWindowSizeOnExit);
        Assert.Equal((640d, 400d), _policy.GetNormalSize(settings.TransparentWindow, 510, 225));
        Assert.Equal((420d, 304d), _policy.GetTransparentSize(settings.TransparentWindow, 420, 304));
        Assert.Equal("Ctrl + B", settings.Shortcuts.TransparentTextMode);
        Assert.Equal(3, settings.Hotkeys.Count);
        Assert.DoesNotContain(settings.Hotkeys, binding => (int)binding.Action == 2);
    }

    [Theory]
    [InlineData(double.NaN, 225)]
    [InlineData(510, double.PositiveInfinity)]
    [InlineData(0, 225)]
    public void Invalid_resize_cannot_replace_valid_dimensions(double width, double height)
    {
        var settings = new TransparentWindowSettings();
        TransparentWindowSizePolicy.RememberSize(settings, 510, 225);
        TransparentWindowSizePolicy.RememberSize(settings, width, height);
        Assert.Equal((510d, 225d), _policy.GetTransparentSize(settings, 420, 304));
    }
}
