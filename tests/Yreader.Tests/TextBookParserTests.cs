using System.Text;
using Yreader.Infrastructure.Parsing;

namespace Yreader.Tests;

public sealed class TextBookParserTests
{
    [Fact]
    public async Task Parses_utf8_text_into_chapters()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = Path.Combine(Path.GetTempPath(), $"yreader-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(path, "第一章 开始\n这是第一段。\n第二章 后续\n这是第二段。", new UTF8Encoding(false), cancellationToken);
            var document = await new TextBookParser().ParseAsync(path, cancellationToken: cancellationToken);

            Assert.Equal(2, document.Chapters.Count);
            Assert.Equal("第一章 开始", document.Chapters[0].Title);
            Assert.Contains("这是第二段", document.Chapters[1].PlainText);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task Falls_back_to_gb18030()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var path = Path.Combine(Path.GetTempPath(), $"yreader-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(path, "第一章\n中文测试", Encoding.GetEncoding("GB18030"), cancellationToken);
            var encoding = await TextBookParser.DetectEncodingAsync(path, cancellationToken);
            Assert.Equal("gb18030", encoding.WebName);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
