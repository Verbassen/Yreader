using Yreader.Infrastructure.Storage;

namespace Yreader.Tests;

public sealed class ShelfSettingsTests
{
    [Fact]
    public async Task Legacy_libraries_stay_text_only_and_cover_choices_survive_restart_independently_of_chapter_art()
    {
        var token = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"yreader-shelf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var paths = new DataPathProvider(root, root);
        var store = new AtomicJsonSettingsStore(paths);
        try
        {
            await File.WriteAllTextAsync(paths.SettingsPath, """{"Appearance":{"FontSize":25,"DarkTheme":true}}""", token);
            var legacy = await store.LoadAsync(token);
            Assert.False(legacy.ShowBookCovers);
            Assert.True(legacy.LibraryGridView);
            Assert.True(legacy.Appearance.ShowChapterArt);
            Assert.Equal(0, legacy.Appearance.CharacterSpacing);

            legacy.Appearance.CharacterSpacing = -.65;
            legacy.ShowBookCovers = true;
            legacy.LibraryGridView = false;
            legacy.Appearance.ShowChapterArt = false;
            await store.SaveAsync(legacy, token);
            var illustratedList = await store.LoadAsync(token);
            Assert.True(illustratedList.ShowBookCovers);
            Assert.False(illustratedList.LibraryGridView);
            Assert.False(illustratedList.Appearance.ShowChapterArt);

            illustratedList.ShowBookCovers = false;
            await store.SaveAsync(illustratedList, token);
            var hidden = await store.LoadAsync(token);
            Assert.False(hidden.ShowBookCovers);
            Assert.False(hidden.LibraryGridView);
            Assert.False(hidden.Appearance.ShowChapterArt);
            Assert.True(hidden.Appearance.DarkTheme);
            Assert.Equal(25, hidden.Appearance.FontSize);
            Assert.Equal(-.65, hidden.Appearance.CharacterSpacing);
        }
        finally
        {
            File.Delete(paths.SettingsPath);
        }
    }
}
