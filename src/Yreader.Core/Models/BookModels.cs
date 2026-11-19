namespace Yreader.Core.Models;

public enum BookFormat
{
    Txt,
    Epub
}

public enum ReadingStatus
{
    NotStarted,
    Reading,
    Finished
}

public enum StyledBlockKind
{
    Paragraph,
    Heading1,
    Heading2,
    Heading3,
    ListItem,
    Quote,
    Separator
}

public sealed record StyledTextSpan(
    string Text,
    bool Bold = false,
    bool Italic = false,
    bool Underline = false);

public sealed record StyledBlock(
    StyledBlockKind Kind,
    IReadOnlyList<StyledTextSpan> Spans,
    string? Alignment = null,
    double? FirstLineIndent = null)
{
    public string PlainText => string.Concat(Spans.Select(span => span.Text));
}

public sealed record BookChapter(
    string Key,
    string Title,
    int Order,
    IReadOnlyList<StyledBlock> Blocks)
{
    public string PlainText => string.Join(Environment.NewLine, Blocks.Select(block => block.PlainText));
}

public sealed record BookDocument(
    string Title,
    BookFormat Format,
    IReadOnlyList<BookChapter> Chapters,
    long CharacterCount)
{
    public static BookDocument Empty(string title, BookFormat format) =>
        new(title, format, [], 0);
}

public sealed record BookRecord(
    Guid Id,
    string SourcePath,
    string Title,
    BookFormat Format,
    long FileSize,
    DateTimeOffset FileModifiedAt,
    string? Sha256,
    DateTimeOffset ImportedAt,
    DateTimeOffset? LastOpenedAt,
    ReadingStatus Status,
    double Progress,
    bool SourceAvailable,
    string? TextEncoding = null);

public sealed record ReadingLocator(
    Guid BookId,
    string ChapterKey,
    int CharacterOffset,
    double Percentage,
    string ContextBefore,
    string ContextAfter,
    DateTimeOffset UpdatedAt);

public sealed record Bookmark(
    Guid Id,
    Guid BookId,
    string ChapterKey,
    int CharacterOffset,
    double Percentage,
    string ChapterTitle,
    string Excerpt,
    DateTimeOffset CreatedAt);

public sealed record SearchResult(
    Guid BookId,
    string ChapterKey,
    string ChapterTitle,
    int CharacterOffset,
    string Context,
    double Percentage);

public sealed record ImportCandidate(
    string CanonicalPath,
    string Title,
    BookFormat Format,
    long FileSize,
    DateTimeOffset ModifiedAt,
    string Sha256);

public sealed record ImportResult(BookRecord Book, bool AlreadyExisted, BookRecord? PossibleDuplicate);

