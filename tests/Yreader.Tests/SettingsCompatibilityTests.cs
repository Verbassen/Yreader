using Yreader.Core.Models;
using Yreader.Infrastructure.Storage;

namespace Yreader.Tests;

public sealed class SettingsCompatibilityTests
{
    [Theory]
    [InlineData("\"ToggleMinimalMode\"")]
    [InlineData("2")]
    public async Task Retired_hotkey_does_not_reset_other_user_settings(string legacyAction)
    {
        var root = Path.Combine(Path.GetTempPath(), $"yreader-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var paths = new DataPathProvider(root, root);
        var store = new AtomicJsonSettingsStore(paths);
        var json = """
            {"Appearance":{"Theme":"Sepia","FontSize":27},
             "TransparentWindow":{"LastWindowWidth":510,"LastWindowHeight":225},
             "Hotkeys":[{"Action":"Boss","Modifiers":6,"VirtualKey":123},
                        {"Action":"ToggleClickThrough","Modifiers":6,"VirtualKey":122},
                        {"Action":LEGACY,"Modifiers":6,"VirtualKey":121}],
             "MinimalMode":{"WindowWidth":1200}}
            """.Replace("LEGACY", legacyAction);
        try
        {
            await File.WriteAllTextAsync(paths.SettingsPath, json, TestContext.Current.CancellationToken);
            var settings = await store.LoadAsync(TestContext.Current.CancellationToken);
            Assert.Equal("Sepia", settings.Appearance.Theme);
            Assert.Equal(27, settings.Appearance.FontSize);
            Assert.Equal(400, settings.Appearance.FontWeight);
            Assert.True(settings.Appearance.TransparentHeadingSameSizeAsBody); // Old settings receive the new default without a reset.
            Assert.Equal(510, settings.TransparentWindow.LastWindowWidth);
            Assert.Equal(2, settings.Hotkeys.Count);
            Assert.All(settings.Hotkeys, binding => Assert.True(Enum.IsDefined(binding.Action)));
            await store.SaveAsync(settings, TestContext.Current.CancellationToken);
            var saved = await File.ReadAllTextAsync(paths.SettingsPath, TestContext.Current.CancellationToken);
            Assert.DoesNotContain("MinimalMode", saved);
        }
        finally
        {
            // Exactly one explicit test file; no recursive or batch cleanup.
            File.Delete(paths.SettingsPath);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Transparent_heading_preference_roundtrips_without_resetting_other_settings(bool sameSize)
    {
        var root = Path.Combine(Path.GetTempPath(), $"yreader-heading-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var paths = new DataPathProvider(root, root);
        var store = new AtomicJsonSettingsStore(paths);
        var original = new AppSettings();
        original.Appearance.TransparentHeadingSameSizeAsBody = sameSize;
        original.Appearance.FontSize = 27;
        original.Appearance.LineHeight = .8;
        original.Appearance.FontWeight = 700;
        original.Shortcuts.TransparentTextMode = "Alt + Q";
        original.TransparentWindow.LastWindowWidth = 510;
        try
        {
            await store.SaveAsync(original, TestContext.Current.CancellationToken);
            var reloaded = await store.LoadAsync(TestContext.Current.CancellationToken);
            Assert.Equal(sameSize, reloaded.Appearance.TransparentHeadingSameSizeAsBody);
            Assert.Equal(27, reloaded.Appearance.FontSize);
            Assert.Equal(.8, reloaded.Appearance.LineHeight);
            Assert.Equal(700, reloaded.Appearance.FontWeight);
            Assert.Equal("Alt + Q", reloaded.Shortcuts.TransparentTextMode);
            Assert.Equal(510, reloaded.TransparentWindow.LastWindowWidth);
        }
        finally { File.Delete(paths.SettingsPath); }
    }
}
