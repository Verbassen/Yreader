using System.Text.Json;
using System.Windows.Input;
using Yreader.App.Windows;
using Yreader.Core.Models;

namespace Yreader.Tests;

public sealed class PageShortcutTests
{
    [Fact]
    public void Older_settings_keep_existing_shortcuts_and_gain_all_four_page_keys()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(
            """{"Shortcuts":{"FullScreen":"Ctrl + F"}}""")!;

        Assert.Equal("Ctrl + F", settings.Shortcuts.FullScreen);
        Assert.True(ShortcutText.Matches(Key.Up, ModifierKeys.None, settings.Shortcuts.PreviousPage));
        Assert.True(ShortcutText.Matches(Key.Left, ModifierKeys.None, settings.Shortcuts.PreviousPageAlternate));
        Assert.True(ShortcutText.Matches(Key.Down, ModifierKeys.None, settings.Shortcuts.NextPage));
        Assert.True(ShortcutText.Matches(Key.Right, ModifierKeys.None, settings.Shortcuts.NextPageAlternate));
        Assert.False(ShortcutText.Matches(Key.Down, ModifierKeys.Control, settings.Shortcuts.NextPage));
    }

    [Fact]
    public void Custom_page_bindings_survive_settings_round_trip_and_replace_default_keys()
    {
        var settings = new AppSettings();
        settings.Shortcuts.PreviousPage = "K";
        settings.Shortcuts.PreviousPageAlternate = "PageUp";
        settings.Shortcuts.NextPage = "Space";
        settings.Shortcuts.NextPageAlternate = "Ctrl + O";
        var loaded = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;

        Assert.True(ShortcutText.Matches(Key.K, ModifierKeys.None, loaded.Shortcuts.PreviousPage));
        Assert.True(ShortcutText.Matches(Key.PageUp, ModifierKeys.None, loaded.Shortcuts.PreviousPageAlternate));
        Assert.True(ShortcutText.Matches(Key.Space, ModifierKeys.None, loaded.Shortcuts.NextPage));
        Assert.True(ShortcutText.Matches(Key.O, ModifierKeys.Control, loaded.Shortcuts.NextPageAlternate));
        Assert.False(ShortcutText.Matches(Key.Right, ModifierKeys.None, loaded.Shortcuts.NextPageAlternate));
        Assert.False(ShortcutText.Matches(Key.O, ModifierKeys.None, loaded.Shortcuts.NextPageAlternate));
    }

    [Theory]
    [InlineData("Up")]
    [InlineData("Left")]
    [InlineData("Down")]
    [InlineData("Right")]
    [InlineData("Space")]
    [InlineData("J")]
    public void Page_bindings_accept_single_keys_without_relaxing_other_shortcuts(string key)
    {
        Assert.True(ShortcutText.TryNormalize(key, false, out _, out _, allowUnmodifiedKey: true));
        Assert.False(ShortcutText.TryNormalize(key, false, out _, out _));
    }

    [Fact]
    public void Page_bindings_use_same_conflict_signature_as_other_keyboard_shortcuts()
    {
        Assert.True(ShortcutText.TryNormalize("Ctrl + O", false, out var page, out _, allowUnmodifiedKey: true));
        Assert.True(ShortcutText.TryNormalize("Control + O", false, out var other, out _));
        Assert.Equal(other, page);
        Assert.False(ShortcutText.TryNormalize("Ctrl + Wheel", false, out _, out _, allowUnmodifiedKey: true));
    }
}
