using Microsoft.Data.Sqlite;
using Yreader.Core.Models;
using Yreader.Infrastructure.Storage;

namespace Yreader.Tests;

public sealed class SqliteRepositoryTests
{
    [Fact]
    public async Task Book_title_can_be_renamed_without_touching_source_file()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"yreader-rename-{Guid.NewGuid():N}");
        var paths = new DataPathProvider(root, root);
        paths.EnsureWritable();
        var repository = new SqliteReadingRepository(paths);
        await repository.InitializeAsync(cancellationToken);
        var sourcePath = Path.Combine(root, "sample.txt");
        await File.WriteAllTextAsync(sourcePath, "测试内容", cancellationToken);
        var info = new FileInfo(sourcePath);
        var book = await repository.UpsertBookAsync(new ImportCandidate(sourcePath, "原书名", BookFormat.Txt, info.Length,
            info.LastWriteTimeUtc, "RENAME"), cancellationToken);

        await repository.UpdateBookTitleAsync(book.Id, "新书名", cancellationToken);

        var stored = await repository.GetBookByPathAsync(sourcePath, cancellationToken);
        Assert.NotNull(stored);
        Assert.Equal("新书名", stored.Title);
        Assert.True(File.Exists(sourcePath));

        SqliteConnection.ClearAllPools();
        DeleteKnownFiles(paths.DatabasePath);
        File.Delete(sourcePath);
    }

    [Fact]
    public async Task Clear_history_preserves_bookmarks_and_search_index()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"yreader-test-{Guid.NewGuid():N}");
        var paths = new DataPathProvider(root, root);
        paths.EnsureWritable();
        var repository = new SqliteReadingRepository(paths);
        await repository.InitializeAsync(cancellationToken);
        var sourcePath = Path.Combine(root, "sample.txt");
        await File.WriteAllTextAsync(sourcePath, "测试内容", cancellationToken);
        var info = new FileInfo(sourcePath);
        var book = await repository.UpsertBookAsync(new ImportCandidate(sourcePath, "测试", BookFormat.Txt, info.Length,
            info.LastWriteTimeUtc, "ABC"), cancellationToken);
        var locator = new ReadingLocator(book.Id, "chapter", 2, 0.5, "测", "试", DateTimeOffset.UtcNow);
        await repository.SaveReadingLocatorAsync(locator, cancellationToken);
        await repository.UpdateBookOpenedAsync(book.Id, 0.5, ReadingStatus.Reading, cancellationToken);
        var bookmark = new Bookmark(Guid.NewGuid(), book.Id, "chapter", 2, 0.5, "章节", "测试", DateTimeOffset.UtcNow);
        Assert.True(await repository.AddBookmarkAsync(bookmark, cancellationToken));

        await repository.ClearHistoryAsync(book.Id, cancellationToken);

        Assert.Null(await repository.GetReadingLocatorAsync(book.Id, cancellationToken));
        Assert.Single(await repository.GetBookmarksAsync(book.Id, cancellationToken));
        var stored = await repository.GetBookByPathAsync(sourcePath, cancellationToken);
        Assert.NotNull(stored);
        Assert.Equal(ReadingStatus.NotStarted, stored.Status);
        Assert.Null(stored.LastOpenedAt);

        SqliteConnection.ClearAllPools();
        DeleteKnownFiles(paths.DatabasePath);
        File.Delete(sourcePath);
    }

    [Fact]
    public async Task Text_index_returns_context()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"yreader-index-{Guid.NewGuid():N}");
        var paths = new DataPathProvider(root, root);
        paths.EnsureWritable();
        var repository = new SqliteReadingRepository(paths);
        await repository.InitializeAsync(cancellationToken);
        var index = new SqliteTextIndexService(paths);
        var bookId = Guid.NewGuid();
        var document = new BookDocument("测试", BookFormat.Txt,
        [
            new BookChapter("one", "第一章", 0,
            [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan("项目预算需要在周五之前完成复核。")])])
        ], 18);

        await index.IndexAsync(bookId, document, cancellationToken: cancellationToken);
        var results = await index.SearchAsync(bookId, "预算", cancellationToken: cancellationToken);

        Assert.Single(results);
        Assert.Contains("预算", results[0].Context);
        Assert.Equal(2, results[0].CharacterOffset);
        var prefix = new string('甲', 4100) + "🌙";
        var chapter = new BookChapter("second", "第二章", 0,
            [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan(prefix + "去车站。")])]);
        await index.IndexAsync(bookId, new BookDocument("测试", BookFormat.Txt, [chapter], chapter.PlainText.Length),
            cancellationToken: cancellationToken);
        var hit = Assert.Single(await index.SearchAsync(bookId, " 去 ", cancellationToken: cancellationToken));
        Assert.Equal(prefix.Length, hit.CharacterOffset);
        Assert.EndsWith("去车站。", hit.Context);
        SqliteConnection.ClearAllPools();
        DeleteKnownFiles(paths.DatabasePath);
    }

    private static void DeleteKnownFiles(string databasePath)
    {
        foreach (var path in new[] { databasePath, $"{databasePath}-wal", $"{databasePath}-shm" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
