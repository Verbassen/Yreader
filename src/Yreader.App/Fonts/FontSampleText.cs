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

    // Windows OCR separates every Chinese character with an ASCII space in OcrLine.Text.
    public static string NormalizeOcrText(string text)
    {
        if (!text.Contains(' ')) return text;
        var result = new StringBuilder(text.Length);
        var previous = default(Rune);
        var spaces = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == ' ') { spaces++; continue; }
            if (spaces > 0 && !(IsCjk(previous) && IsCjk(rune))
                && !(Rune.IsDigit(previous) && rune.Value is '.' or '．' or '、'))
                result.Append(' ', spaces);
            result.Append(rune);
            previous = rune;
            spaces = 0;
        }
        return result.Append(' ', spaces).ToString();

        static bool IsCjk(Rune r) => FontFallback.IsChinese(r)
            || r.IsBmp && "，。．·！？、：；“”‘’（）《》〈〉【】「」『』…—".Contains((char)r.Value);
    }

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
            // Preview everything between the first and last matched letters, including
            // punctuation. Only letter crops participate in visual font comparison.
            var text = string.Join(' ', line.Select(word => word.Text));
            int offset = 0, start = 0, end = 0;
            foreach (var source in line)
            {
                var search = offset;
                foreach (var word in FilterWord(sample, source))
                {
                    if (current.Count > 0)
                    {
                        var previous = current[^1];
                        if (Math.Abs(word.Bounds.Height - previous.Bounds.Height) > Math.Max(3, previous.Bounds.Height * .23)
                            || IsLatin(previous.Text) != IsLatin(word.Text)
                            || word.Bounds.X - previous.Bounds.X - previous.Bounds.Width > previous.Bounds.Height * 2.2)
                            Flush();
                    }
                    var index = text.IndexOf(word.Text, search, StringComparison.Ordinal);
                    if (current.Count == 0) start = index;
                    search = end = index + word.Text.Length;
                    current.Add(word);
                }
                offset += source.Text.Length + 1;
            }
            Flush();
            void Flush()
            {
                if (current.Count == 0) return;
                var left = current.Min(w => w.Bounds.X); var top = current.Min(w => w.Bounds.Y);
                var right = current.Max(w => w.Bounds.X + w.Bounds.Width); var bottom = current.Max(w => w.Bounds.Y + w.Bounds.Height);
                result.Add(new(NormalizeOcrText(text[start..end]), new(left, top, right - left, bottom - top), current.ToArray()));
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
