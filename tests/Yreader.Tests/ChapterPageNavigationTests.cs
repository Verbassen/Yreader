using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.Tests;

public sealed class ChapterPageNavigationTests
{
    private static readonly BookChapter[] Chapters = Enumerable.Range(0, 3)
        .Select(index => new BookChapter($"chapter-{index}", $"第{index + 1}章", index,
            [new(StyledBlockKind.Paragraph, [new($"这是第{index + 1}章的正文末尾。")])])).ToArray();
    private static readonly BookDocument Document = new("测试", BookFormat.Txt, Chapters,
        Chapters.Sum(chapter => chapter.PlainText.Length));

    [Fact]
    public void Turning_back_from_chapter_start_targets_previous_chapter_end()
    {
        var target = ChapterPageNavigation.FindTarget(Document, Chapters[1], forward: false)!.Value;
        Assert.Same(Chapters[0], target.Chapter);
        Assert.Equal(Chapters[0].PlainText.Length, target.CharacterOffset);
    }

    [Fact]
    public void Turning_forward_from_chapter_end_targets_next_chapter_start()
    {
        var target = ChapterPageNavigation.FindTarget(Document, Chapters[1], forward: true)!.Value;
        Assert.Same(Chapters[2], target.Chapter);
        Assert.Equal(0, target.CharacterOffset);
    }

    [Fact]
    public void Book_boundaries_do_not_wrap_or_jump()
    {
        Assert.Null(ChapterPageNavigation.FindTarget(Document, Chapters[0], forward: false));
        Assert.Null(ChapterPageNavigation.FindTarget(Document, Chapters[2], forward: true));
    }

    [Fact]
    public void Alternating_directions_revisits_expected_chapter_edges()
    {
        var previous = ChapterPageNavigation.FindTarget(Document, Chapters[1], forward: false)!.Value;
        var next = ChapterPageNavigation.FindTarget(Document, previous.Chapter, forward: true)!.Value;
        Assert.Same(Chapters[1], next.Chapter);
        Assert.Equal(0, next.CharacterOffset);
    }
}
