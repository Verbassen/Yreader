using System.Text;
using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.App.Fonts;

/// <summary>Checks only the current chapter, yielding after each small batch. No layout or book traversal.</summary>
public sealed class ChapterFontCoverage : IDisposable
{
    private CancellationTokenSource? _cancellation;
    private BookChapter? _chapter;
    private ReadingFontStyle? _style;
    public FontFallbackReport? LastReport { get; private set; }

    public async Task<bool?> CheckAsync(BookChapter chapter, ReadingFontStyle style)
    {
        if (ReferenceEquals(chapter, _chapter) && style == _style) return null;
        Dispose();
        _chapter = chapter; _style = style;
        _cancellation = new();
        var token = _cancellation.Token;
        try
        {
            return await Task.Run(async () =>
            {
                var family = ReaderFontCatalog.Current.Resolve(style.Family, style.AssetId);
                var batch = new StringBuilder();
                var count = 0;
                var missing = new Dictionary<string, FontFallbackCharacter>();
                var chinese = 0; var chineseFallback = 0;
                foreach (var block in chapter.Blocks)
                    foreach (var span in block.Spans)
                        foreach (var element in TextElements(span.Text))
                        {
                            token.ThrowIfCancellationRequested();
                            batch.Append(element);
                            if (++count < 512) continue;
                            InspectBatch();
                            batch.Clear(); count = 0;
                            await Task.Delay(4, token).ConfigureAwait(false);
                        }
                InspectBatch();
                token.ThrowIfCancellationRequested();
                LastReport = new(missing.Values.ToArray(), chinese, chineseFallback);
                return missing.Count == 0;

                void InspectBatch()
                {
                    if (batch.Length == 0) return;
                    var report = FontFallback.Inspect(family, batch.ToString());
                    foreach (var character in report.Characters) missing[character.Text] = character;
                    chinese += report.ChineseCount; chineseFallback += report.ChineseFallbackCount;
                }
            }, token);
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
    }

    public void Dispose()
    {
        _cancellation?.Cancel(); _cancellation?.Dispose(); _cancellation = null;
        _chapter = null; _style = null;
        LastReport = null;
    }

    private static IEnumerable<string> TextElements(string value)
    {
        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(value);
        while (enumerator.MoveNext()) yield return enumerator.GetTextElement();
    }
}
