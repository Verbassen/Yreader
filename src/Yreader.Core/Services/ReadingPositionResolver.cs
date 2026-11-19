using Yreader.Core.Models;

namespace Yreader.Core.Services;

public static class ReadingPositionResolver
{
    public static ReadingLocator Resolve(BookDocument document, ReadingLocator saved)
    {
        if (document.Chapters.Count == 0)
        {
            return saved with { ChapterKey = string.Empty, CharacterOffset = 0, Percentage = 0 };
        }

        var exact = document.Chapters.FirstOrDefault(chapter => chapter.Key == saved.ChapterKey);
        if (exact is not null && saved.CharacterOffset <= exact.PlainText.Length)
        {
            return saved;
        }

        var anchor = string.Concat(saved.ContextBefore, saved.ContextAfter).Trim();
        if (!string.IsNullOrWhiteSpace(anchor))
        {
            foreach (var chapter in document.Chapters)
            {
                var index = chapter.PlainText.IndexOf(anchor, StringComparison.Ordinal);
                if (index >= 0)
                {
                    return Create(document, chapter.Key, index + saved.ContextBefore.Length);
                }
            }
        }

        var target = Math.Clamp(saved.Percentage, 0, 1) * Math.Max(1, document.CharacterCount);
        long consumed = 0;
        foreach (var chapter in document.Chapters)
        {
            var length = chapter.PlainText.Length;
            if (consumed + length >= target)
            {
                return Create(document, chapter.Key, (int)Math.Clamp(target - consumed, 0, length));
            }

            consumed += length;
        }

        var last = document.Chapters[^1];
        return Create(document, last.Key, last.PlainText.Length);
    }

    public static ReadingLocator Create(BookDocument document, Guid bookId, string chapterKey, int characterOffset) =>
        Create(document, chapterKey, characterOffset) with { BookId = bookId };

    private static ReadingLocator Create(BookDocument document, string chapterKey, int characterOffset)
    {
        var chapter = document.Chapters.FirstOrDefault(item => item.Key == chapterKey) ?? document.Chapters[0];
        var safeOffset = Math.Clamp(characterOffset, 0, chapter.PlainText.Length);
        var beforeStart = Math.Max(0, safeOffset - 24);
        var afterLength = Math.Min(24, chapter.PlainText.Length - safeOffset);
        var before = chapter.PlainText.Substring(beforeStart, safeOffset - beforeStart);
        var after = chapter.PlainText.Substring(safeOffset, afterLength);

        long consumed = 0;
        foreach (var item in document.Chapters)
        {
            if (item.Key == chapter.Key)
            {
                break;
            }

            consumed += item.PlainText.Length;
        }

        var percentage = document.CharacterCount == 0
            ? 0
            : Math.Clamp((double)(consumed + safeOffset) / document.CharacterCount, 0, 1);

        return new ReadingLocator(
            Guid.Empty,
            chapter.Key,
            safeOffset,
            percentage,
            before,
            after,
            DateTimeOffset.UtcNow);
    }
}
