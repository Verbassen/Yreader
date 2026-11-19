using Microsoft.Data.Sqlite;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.Infrastructure.Storage;

public sealed class SqliteReadingRepository(DataPathProvider paths) : IReadingRepository
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = paths.DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared,
        ForeignKeys = true,
        Pooling = true,
        DefaultTimeout = 5
    }.ToString();

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(paths.RootPath);
        await using var connection = await OpenAsync(cancellationToken);
        await ExecuteAsync(connection, "PRAGMA journal_mode=WAL;", cancellationToken);
        await ExecuteAsync(connection, "PRAGMA synchronous=NORMAL;", cancellationToken);
        await ExecuteAsync(connection, "PRAGMA busy_timeout=5000;", cancellationToken);

        const string schema = """
            CREATE TABLE IF NOT EXISTS SchemaMigrations (
                Version INTEGER NOT NULL PRIMARY KEY,
                AppliedAt INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Books (
                Id TEXT NOT NULL PRIMARY KEY,
                SourcePath TEXT NOT NULL COLLATE NOCASE UNIQUE,
                Title TEXT NOT NULL,
                Format INTEGER NOT NULL,
                FileSize INTEGER NOT NULL,
                FileModifiedAt INTEGER NOT NULL,
                Sha256 TEXT NULL,
                ImportedAt INTEGER NOT NULL,
                LastOpenedAt INTEGER NULL,
                Status INTEGER NOT NULL DEFAULT 0,
                Progress REAL NOT NULL DEFAULT 0,
                SourceAvailable INTEGER NOT NULL DEFAULT 1,
                TextEncoding TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_Books_LastOpenedAt ON Books(LastOpenedAt DESC);
            CREATE INDEX IF NOT EXISTS IX_Books_Sha256 ON Books(Sha256);

            CREATE TABLE IF NOT EXISTS ReadingStates (
                BookId TEXT NOT NULL PRIMARY KEY REFERENCES Books(Id) ON DELETE CASCADE,
                ChapterKey TEXT NOT NULL,
                CharacterOffset INTEGER NOT NULL,
                Percentage REAL NOT NULL,
                ContextBefore TEXT NOT NULL,
                ContextAfter TEXT NOT NULL,
                UpdatedAt INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Bookmarks (
                Id TEXT NOT NULL PRIMARY KEY,
                BookId TEXT NOT NULL REFERENCES Books(Id) ON DELETE CASCADE,
                ChapterKey TEXT NOT NULL,
                CharacterOffset INTEGER NOT NULL,
                Percentage REAL NOT NULL,
                ChapterTitle TEXT NOT NULL,
                Excerpt TEXT NOT NULL,
                CreatedAt INTEGER NOT NULL,
                UNIQUE(BookId, ChapterKey, CharacterOffset)
            );

            CREATE TABLE IF NOT EXISTS SearchHistory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                BookId TEXT NOT NULL REFERENCES Books(Id) ON DELETE CASCADE,
                Query TEXT NOT NULL,
                SearchedAt INTEGER NOT NULL
            );

            CREATE VIRTUAL TABLE IF NOT EXISTS SearchChunks USING fts5(
                BookId UNINDEXED,
                ChapterKey UNINDEXED,
                ChapterTitle UNINDEXED,
                CharacterOffset UNINDEXED,
                Percentage UNINDEXED,
                Content,
                tokenize='unicode61'
            );

            INSERT OR IGNORE INTO SchemaMigrations(Version, AppliedAt) VALUES(1, unixepoch('now') * 1000);
            """;
        await ExecuteAsync(connection, schema, cancellationToken);
    }

    public async Task<IReadOnlyList<BookRecord>> GetBooksAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, SourcePath, Title, Format, FileSize, FileModifiedAt, Sha256, ImportedAt,
                   LastOpenedAt, Status, Progress, SourceAvailable, TextEncoding
            FROM Books
            ORDER BY CASE WHEN LastOpenedAt IS NULL THEN 1 ELSE 0 END, LastOpenedAt DESC, ImportedAt DESC;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var books = new List<BookRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            books.Add(ReadBook(reader));
        }

        return books;
    }

    public async Task<BookRecord?> GetBookByPathAsync(string canonicalPath, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, SourcePath, Title, Format, FileSize, FileModifiedAt, Sha256, ImportedAt,
                   LastOpenedAt, Status, Progress, SourceAvailable, TextEncoding
            FROM Books WHERE SourcePath = $path COLLATE NOCASE LIMIT 1;
            """;
        command.Parameters.AddWithValue("$path", canonicalPath);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadBook(reader) : null;
    }

    public async Task<BookRecord?> FindByHashAsync(string sha256, string exceptPath, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, SourcePath, Title, Format, FileSize, FileModifiedAt, Sha256, ImportedAt,
                   LastOpenedAt, Status, Progress, SourceAvailable, TextEncoding
            FROM Books WHERE Sha256 = $hash AND SourcePath <> $path COLLATE NOCASE LIMIT 1;
            """;
        command.Parameters.AddWithValue("$hash", sha256);
        command.Parameters.AddWithValue("$path", exceptPath);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadBook(reader) : null;
    }

    public async Task<BookRecord> UpsertBookAsync(ImportCandidate candidate, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Books(Id, SourcePath, Title, Format, FileSize, FileModifiedAt, Sha256, ImportedAt, Status, Progress, SourceAvailable)
            VALUES($id, $path, $title, $format, $size, $modified, $hash, $imported, 0, 0, 1)
            ON CONFLICT(SourcePath) DO UPDATE SET
                Title = excluded.Title,
                Format = excluded.Format,
                FileSize = excluded.FileSize,
                FileModifiedAt = excluded.FileModifiedAt,
                Sha256 = excluded.Sha256,
                SourceAvailable = 1;
            """;
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$path", candidate.CanonicalPath);
        command.Parameters.AddWithValue("$title", candidate.Title);
        command.Parameters.AddWithValue("$format", (int)candidate.Format);
        command.Parameters.AddWithValue("$size", candidate.FileSize);
        command.Parameters.AddWithValue("$modified", candidate.ModifiedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$hash", candidate.Sha256);
        command.Parameters.AddWithValue("$imported", now.ToUnixTimeMilliseconds());
        await command.ExecuteNonQueryAsync(cancellationToken);
        return await GetBookByPathAsync(candidate.CanonicalPath, cancellationToken)
            ?? throw new InvalidOperationException("书籍写入后无法读取。");
    }

    public Task UpdateBookAvailabilityAsync(Guid bookId, bool available, CancellationToken cancellationToken = default) =>
        ExecuteBookUpdateAsync("UPDATE Books SET SourceAvailable = $value WHERE Id = $id;", bookId, "$value", available ? 1 : 0, cancellationToken);

    public Task UpdateBookTitleAsync(Guid bookId, string title, CancellationToken cancellationToken = default) =>
        ExecuteBookUpdateAsync("UPDATE Books SET Title = $value WHERE Id = $id;", bookId, "$value", title, cancellationToken);

    public async Task UpdateBookOpenedAsync(Guid bookId, double progress, ReadingStatus status, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Books SET LastOpenedAt = $opened, Progress = $progress, Status = $status WHERE Id = $id;";
        command.Parameters.AddWithValue("$opened", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$progress", Math.Clamp(progress, 0, 1));
        command.Parameters.AddWithValue("$status", (int)status);
        command.Parameters.AddWithValue("$id", bookId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RelinkBookAsync(Guid bookId, ImportCandidate candidate, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Books SET SourcePath = $path, Title = $title, Format = $format, FileSize = $size,
                FileModifiedAt = $modified, Sha256 = $hash, SourceAvailable = 1 WHERE Id = $id;
            """;
        command.Parameters.AddWithValue("$path", candidate.CanonicalPath);
        command.Parameters.AddWithValue("$title", candidate.Title);
        command.Parameters.AddWithValue("$format", (int)candidate.Format);
        command.Parameters.AddWithValue("$size", candidate.FileSize);
        command.Parameters.AddWithValue("$modified", candidate.ModifiedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$hash", candidate.Sha256);
        command.Parameters.AddWithValue("$id", bookId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RemoveBookAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteByBookAsync(connection, transaction, "DELETE FROM SearchChunks WHERE BookId = $id;", bookId, cancellationToken);
        await ExecuteByBookAsync(connection, transaction, "DELETE FROM Books WHERE Id = $id;", bookId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ClearHistoryAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteByBookAsync(connection, transaction, "DELETE FROM ReadingStates WHERE BookId = $id;", bookId, cancellationToken);
        await ExecuteByBookAsync(connection, transaction, "DELETE FROM SearchHistory WHERE BookId = $id;", bookId, cancellationToken);
        await ExecuteByBookAsync(connection, transaction, "UPDATE Books SET LastOpenedAt = NULL, Status = 0, Progress = 0 WHERE Id = $id;", bookId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<ReadingLocator?> GetReadingLocatorAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ChapterKey, CharacterOffset, Percentage, ContextBefore, ContextAfter, UpdatedAt FROM ReadingStates WHERE BookId = $id;";
        command.Parameters.AddWithValue("$id", bookId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new ReadingLocator(
            bookId,
            reader.GetString(0),
            reader.GetInt32(1),
            reader.GetDouble(2),
            reader.GetString(3),
            reader.GetString(4),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)));
    }

    public async Task SaveReadingLocatorAsync(ReadingLocator locator, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ReadingStates(BookId, ChapterKey, CharacterOffset, Percentage, ContextBefore, ContextAfter, UpdatedAt)
            VALUES($book, $chapter, $offset, $percentage, $before, $after, $updated)
            ON CONFLICT(BookId) DO UPDATE SET
                ChapterKey = excluded.ChapterKey,
                CharacterOffset = excluded.CharacterOffset,
                Percentage = excluded.Percentage,
                ContextBefore = excluded.ContextBefore,
                ContextAfter = excluded.ContextAfter,
                UpdatedAt = excluded.UpdatedAt;
            """;
        command.Parameters.AddWithValue("$book", locator.BookId.ToString("D"));
        command.Parameters.AddWithValue("$chapter", locator.ChapterKey);
        command.Parameters.AddWithValue("$offset", locator.CharacterOffset);
        command.Parameters.AddWithValue("$percentage", locator.Percentage);
        command.Parameters.AddWithValue("$before", locator.ContextBefore);
        command.Parameters.AddWithValue("$after", locator.ContextAfter);
        command.Parameters.AddWithValue("$updated", locator.UpdatedAt.ToUnixTimeMilliseconds());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Bookmark>> GetBookmarksAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ChapterKey, CharacterOffset, Percentage, ChapterTitle, Excerpt, CreatedAt
            FROM Bookmarks WHERE BookId = $id ORDER BY Percentage, CreatedAt;
            """;
        command.Parameters.AddWithValue("$id", bookId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var bookmarks = new List<Bookmark>();
        while (await reader.ReadAsync(cancellationToken))
        {
            bookmarks.Add(new Bookmark(
                Guid.Parse(reader.GetString(0)), bookId, reader.GetString(1), reader.GetInt32(2), reader.GetDouble(3),
                reader.GetString(4), reader.GetString(5), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6))));
        }

        return bookmarks;
    }

    public async Task<bool> AddBookmarkAsync(Bookmark bookmark, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO Bookmarks(Id, BookId, ChapterKey, CharacterOffset, Percentage, ChapterTitle, Excerpt, CreatedAt)
            VALUES($id, $book, $chapter, $offset, $percentage, $title, $excerpt, $created);
            """;
        command.Parameters.AddWithValue("$id", bookmark.Id.ToString("D"));
        command.Parameters.AddWithValue("$book", bookmark.BookId.ToString("D"));
        command.Parameters.AddWithValue("$chapter", bookmark.ChapterKey);
        command.Parameters.AddWithValue("$offset", bookmark.CharacterOffset);
        command.Parameters.AddWithValue("$percentage", bookmark.Percentage);
        command.Parameters.AddWithValue("$title", bookmark.ChapterTitle);
        command.Parameters.AddWithValue("$excerpt", bookmark.Excerpt);
        command.Parameters.AddWithValue("$created", bookmark.CreatedAt.ToUnixTimeMilliseconds());
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public Task RemoveBookmarkAsync(Guid bookmarkId, CancellationToken cancellationToken = default) =>
        ExecuteDeleteBookmarkAsync(bookmarkId, cancellationToken);

    private async Task ExecuteDeleteBookmarkAsync(Guid bookmarkId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Bookmarks WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", bookmarkId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task ExecuteBookUpdateAsync(string sql, Guid bookId, string valueName, object value, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", bookId.ToString("D"));
        command.Parameters.AddWithValue(valueName, value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteByBookAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, Guid bookId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", bookId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static BookRecord ReadBook(SqliteDataReader reader)
    {
        return new BookRecord(
            Guid.Parse(reader.GetString(0)),
            reader.GetString(1),
            reader.GetString(2),
            (BookFormat)reader.GetInt32(3),
            reader.GetInt64(4),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7)),
            reader.IsDBNull(8) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(8)),
            (ReadingStatus)reader.GetInt32(9),
            reader.GetDouble(10),
            reader.GetInt32(11) != 0,
            reader.IsDBNull(12) ? null : reader.GetString(12));
    }
}
