using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yreader.Core.Services;

namespace Yreader.App.Fonts;

public sealed record FontMatchCandidate(ReaderFont Font, double Size, double Difference, bool ReportedBySource)
{
    public ModelFontPrediction? ModelPrediction { get; init; }
    public string? VisualReview { get; init; }
    public override string ToString() => Font.Name + (ReportedBySource ? " · 源应用报告" : " · 相近候选");
}

/// <summary>Small raster comparisons run on a single bounded STA worker, not the reader's dispatcher.</summary>
public static class FontVisualMatcher
{
    private static readonly BlockingCollection<Action> Work = new(2);
    static FontVisualMatcher()
    {
        var worker = new Thread(() => { foreach (var action in Work.GetConsumingEnumerable()) action(); }) { IsBackground = true, Name = "Yreader font analysis" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public static Task<IReadOnlyList<FontMatchCandidate>> MatchAsync(FontSample sample, FontTextGroup group, IReadOnlyList<ReaderFont> fonts,
        string? reportedFamily, string currentFamily, double dpiScale, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<IReadOnlyList<FontMatchCandidate>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Work.TryAdd(() =>
        {
            try { completion.TrySetResult(Match(sample, group, fonts, reportedFamily, currentFamily, dpiScale, cancellationToken)); }
            catch (OperationCanceledException) { completion.TrySetCanceled(cancellationToken); }
            catch (Exception e) { completion.TrySetException(e); }
        })) completion.SetException(new InvalidOperationException("上一段文字仍在分析，请稍后重试。"));
        return completion.Task;
    }

    private static IReadOnlyList<FontMatchCandidate> Match(FontSample sample, FontTextGroup group, IReadOnlyList<ReaderFont> fonts,
        string? reportedFamily, string currentFamily, double dpi, CancellationToken token)
    {
        var words = group.Words.Where(w => w.Text.EnumerateRunes().Any(System.Text.Rune.IsLetter)).OrderByDescending(w => w.Text.Length)
            .Take(3).Select(w => (w.Text, Ink: ReadInk(sample.Pixels, sample.Width, sample.Height, w.Bounds)))
            .Where(w => w.Ink is not null).Select(w => (w.Text, Ink: w.Ink!)).ToArray();
        if (words.Length == 0) throw new InvalidOperationException("文字边缘不够清晰，请重选清晰正文。");
        var results = new List<FontMatchCandidate>();
        // Cheap width/height checks prune candidates before the more expensive raster comparison.
        var preliminary = new List<(ReaderFont Font, double Size, double Error, Ink Reference)>();
        foreach (var font in fonts.Where(f => f.Available))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var family = ReaderFontCatalog.Current.Resolve(font);
                if (!ReaderFontCatalog.Covers(family, words[0].Text)) continue;
                var reference = Render(words[0].Text, family, 32);
                if (reference is null) continue;
                var size = FontMatchPolicy.EstimateSize(words[0].Ink.Height, reference.Height, 32, dpi);
                var error = Math.Abs(Math.Log((reference.Width / (double)reference.Height) / (words[0].Ink.Width / (double)words[0].Ink.Height)));
                if (ReaderFontCatalog.MatchesName(font.Family, reportedFamily ?? string.Empty)) error -= .5;
                else if (ReaderFontCatalog.MatchesName(font.Family, currentFamily)) error -= .005;
                preliminary.Add((font, size, error, reference));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or NotSupportedException) { }
        }
        foreach (var item in preliminary.OrderBy(p => p.Error).Take(14))
        {
            token.ThrowIfCancellationRequested();
            var family = ReaderFontCatalog.Current.Resolve(item.Font);
            var differences = new List<double>();
            var sizes = new List<double>();
            foreach (var word in words)
            {
                var reference = Render(word.Text, family, 32);
                if (reference is null) continue;
                sizes.Add(FontMatchPolicy.EstimateSize(word.Ink.Height, reference.Height, 32, dpi));
                var ratioError = Math.Abs(Math.Log((reference.Width / (double)reference.Height) / (word.Ink.Width / (double)word.Ink.Height)));
                differences.Add(Difference(word.Ink, reference) + Math.Min(1, ratioError) * .35);
            }
            if (sizes.Count == 0) continue;
            var reported = ReaderFontCatalog.MatchesName(item.Font.Family, reportedFamily ?? string.Empty);
            results.Add(new(item.Font, Math.Round(sizes.Order().ElementAt(sizes.Count / 2) * 2) / 2,
                differences.Average() - (reported ? .16 : 0), reported));
        }
        return results.OrderByDescending(r => r.ReportedBySource).ThenBy(r => r.Difference).Take(3).ToArray();
    }

    public static double EstimateFor(FontSample sample, FontTextGroup group, ReaderFont font, double dpi)
    {
        var family = FontFallback.ForReading(ReaderFontCatalog.Current.Resolve(font));
        var sizes = group.Words.Select(word => (word, ink: ReadInk(sample.Pixels, sample.Width, sample.Height, word.Bounds)))
            .Where(item => item.ink is not null)
            .Select(item => (item.ink, reference: Render(item.word.Text, family, 32)))
            .Where(item => item.reference is not null)
            .Select(item => FontMatchPolicy.EstimateSize(item.ink!.Height, item.reference!.Height, 32, dpi)).Order().ToArray();
        if (sizes.Length == 0) throw new InvalidOperationException("没有找到可测量的文字，请重选正文。");
        return Math.Round(sizes[sizes.Length / 2] * 2) / 2;
    }

    public static Task<FontMatchCandidate> ReviewModelAsync(FontSample sample, FontTextGroup group, FontMatchCandidate candidate, double dpi, CancellationToken token)
    {
        var completion = new TaskCompletionSource<FontMatchCandidate>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Work.TryAdd(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (!candidate.Font.Available) { completion.TrySetResult(candidate with { VisualReview = "无可用字体文件，尚未完成视觉复核" }); return; }
                var family = ReaderFontCatalog.Current.Resolve(candidate.Font);
                if (!ReaderFontCatalog.Covers(family, group.Text))
                { completion.TrySetResult(candidate with { VisualReview = "候选家族不覆盖样本文字，尚未完成视觉复核" }); return; }
                var differences = group.Words.Select(word => (Source: ReadInk(sample.Pixels, sample.Width, sample.Height, word.Bounds), Reference: Render(word.Text, family, 32)))
                    .Where(pair => pair.Source is not null && pair.Reference is not null).Select(pair => Difference(pair.Source!, pair.Reference!)).ToArray();
                token.ThrowIfCancellationRequested();
                completion.TrySetResult(candidate with
                {
                    Size = EstimateFor(sample, group, candidate.Font, dpi), Difference = differences.Length > 0 ? differences.Average() : double.NaN,
                    VisualReview = differences.Length > 0 ? "已比较本机家族常规字形；身份、字重及可变轴尚未确认" : "尚未完成视觉复核"
                });
            }
            catch (OperationCanceledException) { completion.TrySetCanceled(token); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
            { completion.TrySetResult(candidate with { VisualReview = "字体文件无法复核；身份仍未确认" }); }
            catch (Exception e) { completion.TrySetException(e); }
        })) completion.SetResult(candidate with { VisualReview = "比较队列繁忙，尚未完成视觉复核" });
        return completion.Task;
    }

    private static Ink? Render(string text, FontFamily family, double size)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, Brushes.Black, 1);
        var width = Math.Min(2400, Math.Max(1, (int)Math.Ceiling(formatted.WidthIncludingTrailingWhitespace) + 12));
        var height = Math.Max(1, (int)Math.Ceiling(formatted.Height) + 12);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            context.DrawText(formatted, new Point(6, 6));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return ReadInk(pixels, width, height, new(0, 0, width, height));
    }

    private static Ink? ReadInk(byte[] pixels, int imageWidth, int imageHeight, Int32Rect rectangle)
    {
        var x0 = Math.Clamp(rectangle.X, 0, imageWidth - 1);
        var y0 = Math.Clamp(rectangle.Y, 0, imageHeight - 1);
        var width = Math.Min(rectangle.Width, imageWidth - x0);
        var height = Math.Min(rectangle.Height, imageHeight - y0);
        if (width <= 0 || height <= 0) return null;
        var shades = new byte[width * height];
        var histogram = new int[256];
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            var p = ((y0 + y) * imageWidth + x0 + x) * 4;
            var shade = (byte)((pixels[p] * 29 + pixels[p + 1] * 150 + pixels[p + 2] * 77) >> 8);
            shades[y * width + x] = shade;
            histogram[shade]++;
        }
        var background = Array.IndexOf(histogram, histogram.Max());
        var contrast = Math.Max(background - Array.FindIndex(histogram, n => n > 0), Array.FindLastIndex(histogram, n => n > 0) - background);
        if (contrast < 30) return null;
        var threshold = Math.Max(18, contrast * .34);
        var left = width; var right = -1; var top = height; var bottom = -1;
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
            if (Math.Abs(shades[y * width + x] - background) >= threshold)
            { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        if (right < left || bottom < top) return null;
        var croppedWidth = right - left + 1; var croppedHeight = bottom - top + 1;
        var bits = new bool[croppedWidth * croppedHeight];
        for (var y = 0; y < croppedHeight; y++) for (var x = 0; x < croppedWidth; x++)
            bits[y * croppedWidth + x] = Math.Abs(shades[(top + y) * width + left + x] - background) >= threshold;
        return new(croppedWidth, croppedHeight, bits);
    }

    private static double Difference(Ink source, Ink candidate)
    {
        var differences = 0; var union = 0;
        for (var y = 0; y < 40; y++) for (var x = 0; x < 100; x++)
        {
            var a = source.Pixels[Math.Min(source.Height - 1, y * source.Height / 40) * source.Width + Math.Min(source.Width - 1, x * source.Width / 100)];
            var b = candidate.Pixels[Math.Min(candidate.Height - 1, y * candidate.Height / 40) * candidate.Width + Math.Min(candidate.Width - 1, x * candidate.Width / 100)];
            if (a || b) union++;
            if (a != b) differences++;
        }
        return differences / (double)Math.Max(1, union);
    }

    private sealed record Ink(int Width, int Height, bool[] Pixels);
}
