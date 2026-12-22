namespace Yreader.App.Fonts;

/// <summary>Horizontal advance of adjacent Chinese glyphs in source pixels, including tracking.</summary>
public static class CharacterSpacingMatcher
{
    public static double? MeasurePitch(FontSample sample, FontTextGroup? group)
    {
        if (group is null) return null;
        var centers = new List<double>();
        var previous = Int32Rect.Empty;
        var runs = new List<(double Pitch, int Intervals)>();
        foreach (var word in group.Words)
        {
            if (FindCenters(sample, word) is not { } found)
            {
                FinishRun();
                continue;
            }

            var box = word.Bounds;
            if (centers.Count > 0 && (Math.Abs(box.Y - previous.Y) > previous.Height * .35
                || Math.Abs(box.Height - previous.Height) > previous.Height * .3)) FinishRun();
            foreach (var center in found)
            {
                if (centers.Count > 0)
                {
                    var gap = center - centers[^1];
                    if (gap < box.Height * .65 || gap > box.Height * 1.65) FinishRun();
                }
                centers.Add(center);
            }
            previous = box;
        }
        FinishRun();
        if (runs.Count == 0 || runs.Max(run => run.Pitch) > runs.Min(run => run.Pitch) * 1.1) return null;
        return runs.Sum(run => run.Pitch * run.Intervals) / runs.Sum(run => run.Intervals);

        void FinishRun()
        {
            // Average across at least three consecutive intervals. Uneven ink widths make
            // an individual gap noisy, but large jumps usually span punctuation or columns.
            if (centers.Count >= 4)
            {
                var mean = (centers[^1] - centers[0]) / (centers.Count - 1);
                if (centers.Zip(centers.Skip(1)).All(pair => Math.Abs(pair.Second - pair.First - mean) <= Math.Max(2, mean * .18)))
                    runs.Add((mean, centers.Count - 1));
            }
            centers.Clear();
        }
    }

    // OCR can put an arbitrary number of characters in a single box. Require a real
    // ink break near each expected cell edge, then measure the visible glyph centers.
    private static double[]? FindCenters(FontSample sample, SampleWord word)
    {
        if (word.Text.Length == 0 || !word.Text.EnumerateRunes().All(FontFallback.IsChinese)) return null;
        var ink = InkColumns(sample, word.Bounds);
        if (ink is null) return null;
        var left = Array.IndexOf(ink, true);
        var end = Array.LastIndexOf(ink, true) + 1;
        if (left < 0) return null;
        var count = word.Text.EnumerateRunes().Count();
        var width = (end - left) / (double)count;
        if (width < 2) return null;
        var result = new double[count];
        var start = left;
        for (var i = 0; i < count; i++)
        {
            var split = end;
            if (i + 1 < count)
            {
                var expected = (int)Math.Round(left + width * (i + 1));
                for (var d = 0; d <= width * .28; d++)
                {
                    if (!ink[expected - d]) { split = expected - d; break; }
                    if (!ink[expected + d]) { split = expected + d; break; }
                }
                if (split == end) return null;
            }
            var first = Array.IndexOf(ink, true, start, split - start);
            if (first < 0) return null;
            var last = Array.LastIndexOf(ink, true, split - 1, split - start);
            result[i] = word.Bounds.X + (first + last) / 2d;
            start = split;
        }
        return result;
    }

    private static bool[]? InkColumns(FontSample sample, Int32Rect box)
    {
        if (box.X < 0 || box.Y < 0 || box.Width < 2 || box.Height < 4
            || box.Width > sample.Width - box.X || box.Height > sample.Height - box.Y) return null;
        int Shade(int x, int y)
        {
            var i = (y * sample.Width + x + box.X) * 4;
            return (sample.Pixels[i] * 29 + sample.Pixels[i + 1] * 150 + sample.Pixels[i + 2] * 77) >> 8;
        }
        var edges = new int[box.Width * 2];
        for (var x = 0; x < box.Width; x++)
        {
            edges[x] = Shade(x, Math.Max(0, box.Y - 1));
            edges[x + box.Width] = Shade(x, Math.Min(sample.Height - 1, box.Y + box.Height));
        }
        Array.Sort(edges);
        var background = edges[box.Width];
        var ink = new bool[box.Width];
        for (var x = 0; x < box.Width; x++)
            for (var y = box.Y; y < box.Y + box.Height; y++)
                if (Math.Abs(Shade(x, y) - background) >= 32) { ink[x] = true; break; }
        return ink;
    }
}
