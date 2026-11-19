using Yreader.Core.Models;

namespace Yreader.Core.Services;

public static class ChapterPageNavigation
{
    public static (BookChapter Chapter, int CharacterOffset)? FindTarget(
        BookDocument document, BookChapter current, bool forward)
    {
        for (var index = 0; index < document.Chapters.Count; index++)
        {
            if (document.Chapters[index].Key != current.Key) continue;
            var targetIndex = index + (forward ? 1 : -1);
            if (targetIndex < 0 || targetIndex >= document.Chapters.Count) return null;
            var chapter = document.Chapters[targetIndex];
            return (chapter, forward ? 0 : chapter.PlainText.Length);
        }
        return null;
    }
}
