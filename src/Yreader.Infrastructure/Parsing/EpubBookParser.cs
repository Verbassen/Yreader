using VersOne.Epub;
using VersOne.Epub.Options;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.Infrastructure.Parsing;

public sealed class EpubBookParser : IBookParser
{
    public bool CanParse(string path) => string.Equals(Path.GetExtension(path), ".epub", StringComparison.OrdinalIgnoreCase);

    public async Task<BookDocument> ParseAsync(string path, string? encodingName = null, CancellationToken cancellationToken = default)
    {
        var book = await EpubReader.ReadBookAsync(path, EpubReaderOptionsPreset.RELAXED);
        if (book is null)
        {
            throw new InvalidDataException("无法从 EPUB 中读取有效内容。");
        }

        var chapters = new List<BookChapter>();
        long characterCount = 0;
        var order = 0;
        foreach (var content in book.ReadingOrder)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var blocks = EpubMarkupParser.Parse(content.Content);
            var title = FindNavigationTitle(book.Navigation ?? [], content.FilePath) ?? $"章节 {order + 1}";
            var key = string.IsNullOrWhiteSpace(content.FilePath) ? $"epub-{order}" : content.FilePath;
            var chapter = new BookChapter(key, title, order++, blocks);
            chapters.Add(chapter);
            characterCount += chapter.PlainText.Length;
        }

        return new BookDocument(
            string.IsNullOrWhiteSpace(book.Title) ? Path.GetFileNameWithoutExtension(path) : book.Title,
            BookFormat.Epub,
            chapters,
            characterCount);
    }

    private static string? FindNavigationTitle(IEnumerable<EpubNavigationItem> items, string filePath)
    {
        foreach (var item in items)
        {
            if (string.Equals(item.Link?.ContentFilePath, filePath, StringComparison.OrdinalIgnoreCase))
            {
                return item.Title;
            }

            var nested = FindNavigationTitle(item.NestedItems ?? [], filePath);
            if (!string.IsNullOrWhiteSpace(nested))
            {
                return nested;
            }
        }

        return null;
    }
}
