using System.Text;
using Microsoft.Data.Sqlite;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.Infrastructure.Storage;

public sealed class SqliteTextIndexService(DataPathProvider paths) : ITextIndexService
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = paths.DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared,
        Pooling = true,
        DefaultTimeout = 5
    }.ToString();

    public async Task IndexAsync(Guid bookId, BookDocument document, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM SearchChunks WHERE BookId = $id;";
            delete.Parameters.AddWithValue("$id", bookId.ToString("D"));
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        var total = Math.Max(1, document.Chapters.Count);
        for (var chapterIndex = 0; chapterIndex < document.Chapters.Count; chapterIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chapter = document.Chapters[chapterIndex];
            foreach (var chunk in Chunk(chapter.PlainText, 4000))
            {
                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO SearchChunks(BookId, ChapterKey, ChapterTitle, CharacterOffset, Percentage, Content)
                    VALUES($book, $chapter, $title, $offset, $percentage, $content);
                    """;
                insert.Parameters.AddWithValue("$book", bookId.ToString("D"));
                insert.Parameters.AddWithValue("$chapter", chapter.Key);
                insert.Parameters.AddWithValue("$title", chapter.Title);
                insert.Parameters.AddWithValue("$offset", chunk.Offset);
                var percentage = document.CharacterCount == 0 ? 0 : Math.Clamp((double)(chapterIndex + (double)chunk.Offset / Math.Max(1, chapter.PlainText.Length)) / total, 0, 1);
                insert.Parameters.AddWithValue("$percentage", percentage);
                insert.Parameters.AddWithValue("$content", chunk.Text);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            progress?.Report((chapterIndex + 1d) / total);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(Guid bookId, string query, int limit = 100, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        query = query.Trim();
        var ftsQuery = BuildFtsQuery(query);
        var useSubstringSearch = query.Any(character => character > 127);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = useSubstringSearch
            ? """
                SELECT ChapterKey, ChapterTitle, CharacterOffset, Percentage, Content, NULL
                FROM SearchChunks
                WHERE BookId = $book AND instr(Content, $plain) > 0
                ORDER BY rowid LIMIT $limit;
                """
            : """
                SELECT ChapterKey, ChapterTitle, CharacterOffset, Percentage, Content,
                       snippet(SearchChunks, 5, '【', '】', '…', 24)
                FROM SearchChunks
                WHERE SearchChunks MATCH $query AND BookId = $book
                ORDER BY rank LIMIT $limit;
                """;
        command.Parameters.AddWithValue("$query", ftsQuery);
        command.Parameters.AddWithValue("$plain", query);
        command.Parameters.AddWithValue("$book", bookId.ToString("D"));
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<SearchResult>();
        while (await reader.ReadAsync(cancellationToken))
        {
            // Reader offsets count UTF-16 units. SQLite instr() counts code points instead.
            var content = reader.GetString(4);
            var hit = content.IndexOf(query, useSubstringSearch ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            var context = useSubstringSearch
                ? content[Math.Max(0, hit - 20)..Math.Min(content.Length, hit + query.Length + 20)]
                : reader.GetString(5);
            results.Add(new SearchResult(
                bookId,
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2) + Math.Max(0, hit),
                context,
                reader.GetDouble(3)));
        }

        return results;
    }

    public async Task ClearAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM SearchChunks WHERE BookId = $book;";
        command.Parameters.AddWithValue("$book", bookId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string BuildFtsQuery(string query)
    {
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0)
        {
            return "\"\"";
        }

        var builder = new StringBuilder();
        for (var index = 0; index < terms.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(" AND ");
            }

            builder.Append('"').Append(terms[index].Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }

        return builder.ToString();
    }

    private static IEnumerable<(int Offset, string Text)> Chunk(string text, int length)
    {
        for (var offset = 0; offset < text.Length; offset += length)
        {
            yield return (offset, text.Substring(offset, Math.Min(length, text.Length - offset)));
        }
    }
}
