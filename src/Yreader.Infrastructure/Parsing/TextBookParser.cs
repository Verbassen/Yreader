using System.Text;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.Infrastructure.Parsing;

public sealed class TextBookParser(Func<string?>? customChapterPattern = null) : IBookParser
{
    private const int SyntheticChapterLength = 220_000;

    static TextBookParser()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public bool CanParse(string path) => string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase);

    public async Task<BookDocument> ParseAsync(string path, string? encodingName = null, CancellationToken cancellationToken = default)
    {
        var encoding = encodingName is null ? await DetectEncodingAsync(path, cancellationToken) : Encoding.GetEncoding(encodingName);
        var detector = new ChapterDetector(customChapterPattern?.Invoke());
        var chapters = new List<BookChapter>();
        var blocks = new List<StyledBlock>();
        var title = Path.GetFileNameWithoutExtension(path);
        var chapterTitle = title;
        long characterCount = 0;
        var chapterOrder = 0;
        var syntheticCount = 1;
        var currentLength = 0;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true, 64 * 1024);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (detector.IsChapterTitle(line))
            {
                if (blocks.Count > 0)
                {
                    AddChapter(chapters, blocks, chapterTitle, chapterOrder++);
                }
                blocks = [];
                chapterTitle = line.Trim();
                currentLength = 0;
                blocks.Add(new StyledBlock(StyledBlockKind.Heading1, [new StyledTextSpan(chapterTitle, Bold: true)]));
                continue;
            }

            if (currentLength >= SyntheticChapterLength && blocks.Count > 0)
            {
                AddChapter(chapters, blocks, chapterTitle, chapterOrder++);
                blocks = [];
                chapterTitle = $"{title} · {++syntheticCount}";
                currentLength = 0;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var normalized = line.TrimEnd();
            blocks.Add(new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan(normalized)]));
            currentLength += normalized.Length + 1;
            characterCount += normalized.Length + 1;
        }

        if (blocks.Count > 0 || chapters.Count == 0)
        {
            AddChapter(chapters, blocks, chapterTitle, chapterOrder);
        }

        return new BookDocument(title, BookFormat.Txt, chapters, characterCount);
    }

    public static async Task<Encoding> DetectEncodingAsync(string path, CancellationToken cancellationToken = default)
    {
        var buffer = new byte[8192];
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, buffer.Length, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var read = await stream.ReadAsync(buffer, cancellationToken);

        if (read >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
        }

        if (read >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE)
        {
            return Encoding.Unicode;
        }

        if (read >= 2 && buffer[0] == 0xFE && buffer[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode;
        }

        try
        {
            _ = new UTF8Encoding(false, true).GetString(buffer, 0, read);
            return new UTF8Encoding(false, true);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding("GB18030", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
    }

    private static void AddChapter(List<BookChapter> chapters, List<StyledBlock> blocks, string title, int order)
    {
        chapters.Add(new BookChapter($"txt-{order}", title, order, blocks.ToArray()));
    }
}
