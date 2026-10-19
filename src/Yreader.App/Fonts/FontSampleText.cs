using System.Globalization;
using System.Text;
using System.Windows.Media;

namespace Yreader.App.Fonts;

/// <summary>Keep text and pixel crops aligned. Ambiguous mixed OCR boxes are omitted, never relabelled.</summary>
public static class FontSampleText
{
    public static bool IsLetterElement(string value) => value.EnumerateRunes().Any(Rune.IsLetter);
    public static string LettersOnly(string value) => string.Concat(Elements(value).Where(IsLetterElement));
    public static bool IsLatin(string value) => value.EnumerateRunes().Any(r => r.IsAscii && Rune.IsLetter(r));

    public static IReadOnlyList<SampleWord> FilterWord(FontSample sample, SampleWord word)
    {
        var elements = Elements(word.Text);
        if (!elements.Any(IsLetterElement)) return [];
        if (elements.All(IsLetterElement)) return [word];

        // Windows OCR exposes word boxes, not character boxes. Split only at real blank columns,
        // guided by proportional advances. Never assume punctuation occupies a full Chinese cell.
        var bounds = word.Bounds;
        var weights = elements.Select(Advance).ToArray();
        var total = weights.Sum();
        var boundaries = new int[elements.Length + 1];
        boundaries[^1] = bounds.Width;
        var lastBoundary = 0;
        var advance = 0d;
        for (var i = 0; i < elements.Length - 1; i++)
        {
            advance += weights[i];
            if (IsLetterElement(elements[i]) == IsLetterElement(elements[i + 1])) continue;
            var expected = bounds.Width * advance / total;
            var tolerance = Math.Max(2, bounds.Width * Math.Min(weights[i], weights[i + 1]) / total * .48);
            var candidates = Enumerable.Range(Math.Max(lastBoundary + 1, (int)Math.Ceiling(expected - tolerance)),
                Math.Max(0, Math.Min(bounds.Width - 1, (int)Math.Floor(expected + tolerance))
                    - Math.Max(lastBoundary + 1, (int)Math.Ceiling(expected - tolerance)) + 1));
            var split = candidates.Where(x => IsBlankColumn(sample, bounds, x))
                .OrderBy(x => Math.Abs(x - expected)).Cast<int?>().FirstOrDefault();
            if (split is null) return []; // A touching/ambiguous box needs another sample.
            boundaries[i + 1] = split.Value;
            lastBoundary = split.Value;
        }
        var result = new List<SampleWord>();
        for (var i = 0; i < elements.Length;)
        {
            if (!IsLetterElement(elements[i])) { i++; continue; }
            var start = i;
            while (i < elements.Length && IsLetterElement(elements[i])) i++;
            var rect = new Int32Rect(bounds.X + boundaries[start], bounds.Y, boundaries[i] - boundaries[start], bounds.Height);
            if (rect.Width >= 2) result.Add(new(string.Concat(elements.Skip(start).Take(i - start)), rect));
        }
        return result;
    }

    public static IReadOnlyList<FontTextGroup> GroupLines(FontSample sample, IEnumerable<IReadOnlyList<SampleWord>> lines)
    {
        var result = new List<FontTextGroup>();
        foreach (var line in lines)
        {
            var current = new List<SampleWord>();
            foreach (var word in line.SelectMany(word => FilterWord(sample, word)))
            {
                if (current.Count > 0)
                {
                    var previous = current[^1];
                    if (Math.Abs(word.Bounds.Height - previous.Bounds.Height) > Math.Max(3, previous.Bounds.Height * .23)
                        || IsLatin(previous.Text) != IsLatin(word.Text)
                        || word.Bounds.X - previous.Bounds.X - previous.Bounds.Width > previous.Bounds.Height * 2.2)
                        Flush();
                }
                current.Add(word);
            }
            Flush();
            void Flush()
            {
                if (current.Count == 0) return;
                var left = current.Min(w => w.Bounds.X); var top = current.Min(w => w.Bounds.Y);
                var right = current.Max(w => w.Bounds.X + w.Bounds.Width); var bottom = current.Max(w => w.Bounds.Y + w.Bounds.Height);
                var text = new StringBuilder();
                SampleWord? previous = null;
                foreach (var word in current)
                {
                    if (previous is not null && (IsLatin(word.Text) || word.Bounds.X - previous.Bounds.X - previous.Bounds.Width > 3)) text.Append(' ');
                    text.Append(word.Text); previous = word;
                }
                result.Add(new(text.ToString(), new(left, top, right - left, bottom - top), current.ToArray()));
                current.Clear();
            }
        }
        return result;
    }

    private static string[] Elements(string text)
    {
        var result = new List<string>();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext()) result.Add(enumerator.GetTextElement());
        return result.ToArray();
    }

    private static double Advance(string text)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei"), 32, Brushes.Black, 1);
        return Math.Max(1, formatted.WidthIncludingTrailingWhitespace);
    }

    private static bool IsBlankColumn(FontSample sample, Int32Rect bounds, int x)
    {
        // Edge medians estimate a solid background without mistaking a horizontal stroke for noise.
        var shades = new List<int>();
        for (var y = bounds.Y; y < bounds.Y + bounds.Height; y++)
        {
            shades.Add(Shade(bounds.X, y));
            shades.Add(Shade(bounds.X + bounds.Width - 1, y));
        }
        shades.Sort();
        var background = shades[shades.Count / 2];
        for (var y = bounds.Y; y < bounds.Y + bounds.Height; y++)
            if (Math.Abs(Shade(bounds.X + x, y) - background) > 30) return false;
        return true;
        int Shade(int px, int py)
        {
            var offset = (py * sample.Width + px) * 4;
            return (sample.Pixels[offset] * 29 + sample.Pixels[offset + 1] * 150 + sample.Pixels[offset + 2] * 77) >> 8;
        }
    }
}
