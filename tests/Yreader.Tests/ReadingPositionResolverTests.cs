using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.Tests;

public sealed class ReadingPositionResolverTests
{
    [Fact]
    public void Resolve_keeps_valid_exact_locator()
    {
        var document = CreateDocument("第一章内容", "第二章内容");
        var saved = new ReadingLocator(Guid.NewGuid(), "chapter-1", 3, 0.2, "第一", "章内容", DateTimeOffset.UtcNow);

        var resolved = ReadingPositionResolver.Resolve(document, saved);

        Assert.Equal(saved, resolved);
    }

    [Fact]
    public void Resolve_falls_back_to_context_when_chapter_key_changes()
    {
        var document = new BookDocument("测试", BookFormat.Txt,
        [
            new BookChapter("new-key", "新章节", 0,
            [
                new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan("开头目标上下文结尾")])
            ])
        ], 8);
        var saved = new ReadingLocator(Guid.NewGuid(), "old-key", 4, 0.9, "目标", "上下文", DateTimeOffset.UtcNow);

        var resolved = ReadingPositionResolver.Resolve(document, saved);

        Assert.Equal("new-key", resolved.ChapterKey);
        Assert.Equal(4, resolved.CharacterOffset);
    }

    [Fact]
    public void Resolve_uses_percentage_when_context_is_missing()
    {
        var document = CreateDocument("12345", "67890");
        var saved = new ReadingLocator(Guid.NewGuid(), "missing", 0, 0.8, string.Empty, string.Empty, DateTimeOffset.UtcNow);

        var resolved = ReadingPositionResolver.Resolve(document, saved);

        Assert.Equal("chapter-2", resolved.ChapterKey);
        Assert.InRange(resolved.CharacterOffset, 2, 4);
    }

    private static BookDocument CreateDocument(string first, string second) => new("测试", BookFormat.Txt,
    [
        new BookChapter("chapter-1", "第一章", 0, [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan(first)])]),
        new BookChapter("chapter-2", "第二章", 1, [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan(second)])])
    ], first.Length + second.Length);
}

