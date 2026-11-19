namespace Yreader.App.Fonts;

public sealed record LineSpacingEstimate(double PixelDistance, int IntervalCount, double RelativeDeviation,
    IReadOnlyList<SampleTextLine> Lines, Int32Rect Bounds, string? Reason)
{
    public bool IsReliable => Reason is null && IntervalCount >= 3 && PixelDistance > 0;
    public static LineSpacingEstimate Unavailable(string reason) => new(0, 0, 0, [], Int32Rect.Empty, reason);
}

/// <summary>OCR supplies rows, not typography metrics. Validate their ink and keep only a contiguous body run.</summary>
public static class LineSpacingMatcher
{
    public static LineSpacingEstimate Estimate(FontSample sample, IReadOnlyList<SampleTextLine> lines,
        FontTextGroup selected, CancellationToken token = default)
    {
        const string insufficient = "请框选同一段内至少四行完整正文，避开标题和段落边界。";
        if (lines.Count < 4) return LineSpacingEstimate.Unavailable($"识别到 {lines.Count} 行正文；行距至少需要同段四行完整文字。请扩大选区。");
        var ordered = lines.OrderBy(line => line.Bounds.Y).ThenBy(line => line.Bounds.X).ToArray();
        var anchor = Array.FindIndex(ordered, line => Intersects(line.Bounds, selected.Bounds));
        if (anchor < 0) return LineSpacingEstimate.Unavailable(insufficient);
        var reference = ordered[anchor].Bounds;
        bool Eligible(SampleTextLine line)
        {
            var box = line.Bounds;
            if (box.Width < reference.Height * 3 || box.Height < reference.Height * .75 || box.Height > reference.Height * 1.25
                || box.X < 2 || box.Y < 2 || box.X + box.Width > sample.Width - 2 || box.Y + box.Height > sample.Height - 2)
                return false;
            var overlap = Math.Min(box.X + box.Width, reference.X + reference.Width) - Math.Max(box.X, reference.X);
            // Gather a possible column first; indentation is checked against the body's common margin below.
            if (overlap < Math.Min(box.Width, reference.Width) * .7 || Math.Abs(box.X - reference.X) > reference.Height * 3) return false;
            var words = line.Words.OrderBy(word => word.Bounds.X).ToArray();
            return !words.Zip(words.Skip(1)).Any(pair => pair.Second.Bounds.X - pair.First.Bounds.X - pair.First.Bounds.Width > reference.Height * 3);
        }
        if (!Eligible(ordered[anchor])) return LineSpacingEstimate.Unavailable("所选行可能被裁切、过短或包含多栏，请保留完整文字及少量留白。");
        var start = anchor; var end = anchor;
        while (start > 0 && Eligible(ordered[start - 1])) start--;
        while (end + 1 < ordered.Length && Eligible(ordered[end + 1])) end++;
        if (end - start < 3) return LineSpacingEstimate.Unavailable($"识别到 {lines.Count} 行，但同栏、字高相近的完整行只有 {end - start + 1} 行。请避开裁切、标题和其他栏。");
        var rows = new List<(SampleTextLine Line, double Center)>();
        for (var index = start; index <= end; index++)
        {
            token.ThrowIfCancellationRequested();
            var center = InkCenter(sample, ordered[index].Bounds);
            if (center is null) return LineSpacingEstimate.Unavailable("正文像素不够清晰，请重选对比清楚的同段文字。");
            rows.Add((ordered[index], center.Value));
        }
        var gaps = rows.Zip(rows.Skip(1), (left, right) => right.Center - left.Center).ToArray();
        var median = Median(gaps);
        if (median <= reference.Height * .85) return LineSpacingEstimate.Unavailable("选区存在重叠文字或多栏，请缩小到单栏正文。");
        var localAnchor = anchor - start;
        var first = localAnchor; var last = localAnchor;
        var bodyLeft = Median(rows.Select(row => (double)row.Line.Bounds.X));
        var leftTolerance = Math.Max(3, reference.Height * .35);
        bool Aligned(int index) => Math.Abs(rows[index].Line.Bounds.X - bodyLeft) <= leftTolerance;
        bool Indented(int index) => rows[index].Line.Bounds.X > bodyLeft + leftTolerance
            && rows[index].Line.Bounds.X - bodyLeft <= reference.Height * 3;
        // A fresh indent starts a paragraph even if its vertical gap happens to equal the body line pitch.
        bool Stable(int index) => Math.Abs(gaps[index] - median) <= median * .1 && Aligned(index + 1);
        while (first > 0 && Stable(first - 1)) first--;
        while (last < rows.Count - 1 && Stable(last)) last++;
        if (last - first < 3) return LineSpacingEstimate.Unavailable("行距不一致或包含段落边界，请重选同一段内至少四行正文。");
        if ((!Aligned(first) && !Indented(first)) || Enumerable.Range(first + 1, last - first).Any(index => !Aligned(index)))
            return LineSpacingEstimate.Unavailable("识别到多种行首位置，暂不能确认同一栏的段落，请缩小选区。");
        var chosen = rows.Skip(first).Take(last - first + 1).ToArray();
        var distances = gaps.Skip(first).Take(last - first).ToArray();
        var distance = Median(distances);
        var left = chosen.Min(row => row.Line.Bounds.X);
        var top = chosen.Min(row => row.Line.Bounds.Y);
        var right = chosen.Max(row => row.Line.Bounds.X + row.Line.Bounds.Width);
        var bottom = chosen.Max(row => row.Line.Bounds.Y + row.Line.Bounds.Height);
        return new(distance, distances.Length, distances.Max(gap => Math.Abs(gap - distance)) / distance,
            chosen.Select(row => row.Line).ToArray(), new(left, top, right - left, bottom - top), null);
    }

    private static double? InkCenter(FontSample sample, Int32Rect box)
    {
        // Estimate the local background from the edge of the word band; works for either polarity.
        var edges = new List<int>();
        for (var x = box.X; x < box.X + box.Width; x++)
        {
            edges.Add(Shade(sample, x, box.Y - 1));
            edges.Add(Shade(sample, x, box.Y + box.Height));
        }
        var background = Median(edges.Select(value => (double)value));
        var rows = new int[box.Height];
        for (var y = 0; y < box.Height; y++)
            for (var x = box.X; x < box.X + box.Width; x++)
                if (Math.Abs(Shade(sample, x, box.Y + y) - background) >= 32) rows[y]++;
        var threshold = Math.Max(2, box.Width * .015);
        var top = Array.FindIndex(rows, count => count >= threshold);
        var bottom = Array.FindLastIndex(rows, count => count >= threshold);
        if (top < 0 || bottom - top + 1 < box.Height * .35) return null;
        return box.Y + (top + bottom) / 2d;
    }

    private static int Shade(FontSample sample, int x, int y)
    {
        var offset = (y * sample.Width + x) * 4;
        return (sample.Pixels[offset] * 29 + sample.Pixels[offset + 1] * 150 + sample.Pixels[offset + 2] * 77) >> 8;
    }
    private static bool Intersects(Int32Rect a, Int32Rect b) => a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
    private static double Median(IEnumerable<double> source)
    {
        var values = source.Order().ToArray();
        return values.Length % 2 == 0 ? (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2 : values[values.Length / 2];
    }
}
