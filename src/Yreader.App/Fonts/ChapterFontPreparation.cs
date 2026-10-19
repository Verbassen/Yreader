using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.App.Fonts;

/// <summary>Prepares one next chapter's bounded character sample; never creates a visual document.</summary>
public sealed class ChapterFontPreparation : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _cancellation;
    private BookChapter? _target;
    private ReadingFontStyle? _style;
    private PreparedChapterFont? _prepared;

    public void Schedule(BookChapter chapter, ReadingFontStyle style)
    {
        lock (_gate)
        {
            if (ReferenceEquals(chapter, _target) && style == _style) return;
            _cancellation?.Cancel(); _cancellation?.Dispose();
            _cancellation = new();
            _target = chapter; _style = style; _prepared = null;
            var token = _cancellation.Token;
            _ = Task.Run(() =>
            {
                try
                {
                    var characters = new HashSet<System.Text.Rune>();
                    var count = 0;
                    foreach (var block in chapter.Blocks)
                    {
                        foreach (var span in block.Spans)
                        {
                            foreach (var character in span.Text.EnumerateRunes())
                            {
                                token.ThrowIfCancellationRequested();
                                if (!System.Text.Rune.IsWhiteSpace(character)) characters.Add(character);
                                if (++count >= 512) break;
                            }
                            if (count >= 512) break;
                        }
                        if (count >= 512) break;
                    }
                    token.ThrowIfCancellationRequested();
                    var family = ReaderFontCatalog.Current.Resolve(style.Family, style.AssetId);
                    var covered = ReaderFontCatalog.Covers(family, string.Concat(characters));
                    lock (_gate)
                        if (!token.IsCancellationRequested && ReferenceEquals(_target, chapter) && _style == style)
                            _prepared = new(chapter.Key, style, covered, characters.Count);
                }
                catch (OperationCanceledException) { }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { }
            }, token);
        }
    }

    public PreparedChapterFont? Take(BookChapter chapter, ReadingFontStyle style)
    {
        lock (_gate) return ReferenceEquals(_target, chapter) && _prepared?.Style == style ? _prepared : null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cancellation?.Cancel(); _cancellation?.Dispose(); _cancellation = null;
            _target = null; _style = null; _prepared = null;
        }
    }
}

public sealed record PreparedChapterFont(string ChapterKey, ReadingFontStyle Style, bool SampleCovered, int UniqueCharacters);
