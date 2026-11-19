using Yreader.Infrastructure.Parsing;

namespace Yreader.Tests;

public sealed class ChapterDetectorTests
{
    [Theory]
    [InlineData("第一章 初见")]
    [InlineData("第十二回 风起")]
    [InlineData("Chapter 7 A Quiet Office")]
    public void Detects_common_chapter_titles(string value)
    {
        Assert.True(new ChapterDetector().IsChapterTitle(value));
    }

    [Fact]
    public void Supports_custom_pattern()
    {
        var detector = new ChapterDetector("^卷宗-[0-9]+$");
        Assert.True(detector.IsChapterTitle("卷宗-42"));
    }

    [Fact]
    public void Rejects_regular_paragraph()
    {
        Assert.False(new ChapterDetector().IsChapterTitle("今天下午需要完成项目周报和预算核对。"));
    }
}

