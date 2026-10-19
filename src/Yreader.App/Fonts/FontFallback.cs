using System.Globalization;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace Yreader.App.Fonts;

public sealed record FontFallbackCharacter(string Text, string Font, bool Unresolved)
{
    public string Detail => $"{Text} ({string.Join(" ", Text.EnumerateRunes().Select(r => $"U+{r.Value:X4}"))}) → {(Unresolved ? "仍无可用字形" : Font)}";
}

public sealed record FontFallbackReport(IReadOnlyList<FontFallbackCharacter> Characters, int ChineseCount, int ChineseFallbackCount)
{
    public bool MostlyChinese => ChineseCount >= 4 && ChineseFallbackCount > ChineseCount / 2d;
    public bool HasUnresolved => Characters.Any(c => c.Unresolved);
    public string Details => string.Join(Environment.NewLine, Characters.Take(64).Select(c => c.Detail))
        + (Characters.Count > 64 ? $"\n另有 {Characters.Count - 64} 种字符使用备用字体。" : string.Empty);
    public string Summary => HasUnresolved ? "仍有文字无法显示，请选择其他字体或仅应用字号。"
        : MostlyChinese ? "中文将使用备用字体：" + string.Join("、", Characters.Select(c => c.Font).Distinct()) + "。可改用中文字体或仅应用字号。"
        : Characters.Count > 0 ? $"{Characters.Count} 种文字或符号使用备用字体补齐，可展开查看具体缺字。" : string.Empty;
}

/// <summary>Use the same ordered fallback family in preview and reader; inspect actual shaped glyph runs.</summary>
public static class FontFallback
{
    private static readonly Dictionary<string, FontFallbackReport> Reports = new();
    private static readonly object ReportGate = new();

    public static FontFamily ForReading(FontFamily primary) => primary.BaseUri is { } uri
        ? new FontFamily(uri, primary.Source + ", Microsoft YaHei, Segoe UI Symbol, Segoe UI Emoji, Global User Interface")
        : new FontFamily(primary.Source + ", Microsoft YaHei, Segoe UI Symbol, Segoe UI Emoji, Global User Interface");

    public static GlyphTypeface? Validate(FontFamily primary)
    {
        if (new Typeface(primary, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var glyph)) return glyph;
        // Named Windows composite fonts contain valid maps rather than a single physical file.
        if (primary.FamilyMaps.Count > 0) return null;
        throw new InvalidOperationException("字体文件无法加载，原样式保持不变。请重新下载或选择其他字体。");
    }

    public static FontFallbackReport Inspect(FontFamily primary, string text)
    {
        var glyph = Validate(primary);
        text = text.Length > 16384 ? text[..16384] : text;
        var key = primary.BaseUri + "|" + primary.Source + "|" + text;
        lock (ReportGate) if (Reports.TryGetValue(key, out var cached)) return cached;
        var report = InspectCore(primary, glyph, text);
        lock (ReportGate)
        {
            if (Reports.Count >= 48) Reports.Clear();
            Reports[key] = report;
        }
        return report;
    }

    private static FontFallbackReport InspectCore(FontFamily primary, GlyphTypeface? glyph, string text)
    {
        if (string.IsNullOrEmpty(text)) return new([], 0, 0);
        var fallbacks = new Dictionary<int, (string Name, bool Missing)>();
        var source = new SampleSource(text.Replace('\r', ' ').Replace('\n', ' '), ForReading(primary));
        using var formatter = TextFormatter.Create();
        var paragraph = new SampleParagraph(source.Properties);
        for (var offset = 0; offset < text.Length;)
        {
            using var line = formatter.FormatLine(source, offset, 100000, paragraph, null);
            if (line.Length <= 0) break;
            foreach (var indexed in line.GetIndexedGlyphRuns())
            {
                var run = indexed.GlyphRun;
                var usesFallback = glyph is not null && run.GlyphTypeface.FontUri != glyph.FontUri;
                if (!usesFallback && !run.GlyphIndices.Contains((ushort)0)) continue;
                var familyName = run.GlyphTypeface.FamilyNames.OrderByDescending(p => p.Key.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                    .Select(p => p.Value).FirstOrDefault() ?? "系统备用字体";
                for (var i = 0; i < indexed.TextSourceLength && indexed.TextSourceCharacterIndex + i < text.Length; i++)
                {
                    var glyphIndex = run.ClusterMap is { Count: > 0 } && i < run.ClusterMap.Count ? run.ClusterMap[i] : Math.Min(i, run.GlyphIndices.Count - 1);
                    var missing = glyphIndex >= 0 && glyphIndex < run.GlyphIndices.Count && run.GlyphIndices[glyphIndex] == 0;
                    if (usesFallback || missing) fallbacks[indexed.TextSourceCharacterIndex + i] = (familyName, missing);
                }
            }
            offset += line.Length;
        }
        var characters = new Dictionary<string, FontFallbackCharacter>();
        var chinese = 0; var missingChinese = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            if (!element.EnumerateRunes().Any(IsVisible)) continue;
            var isChinese = element.EnumerateRunes().Any(IsChinese);
            if (isChinese) chinese++;
            var entries = Enumerable.Range(enumerator.ElementIndex, element.Length).Where(fallbacks.ContainsKey).Select(i => fallbacks[i]).ToArray();
            if (entries.Length == 0) continue;
            if (isChinese) missingChinese++;
            var unresolved = entries.Any(e => e.Missing);
            characters[element] = new(element, string.Join("、", entries.Select(e => e.Name).Distinct()), unresolved);
        }
        return new(characters.Values.ToArray(), chinese, missingChinese);
    }

    public static bool IsChinese(Rune rune) => rune.Value is >= 0x3400 and <= 0x9fff or >= 0x20000 and <= 0x323af or >= 0xf900 and <= 0xfaff;
    private static bool IsVisible(Rune rune) => !Rune.IsWhiteSpace(rune) && !Rune.IsControl(rune)
        && Rune.GetUnicodeCategory(rune) is not UnicodeCategory.Format and not UnicodeCategory.NonSpacingMark and not UnicodeCategory.EnclosingMark;

    private sealed class SampleSource(string text, FontFamily family) : TextSource
    {
        public SampleRun Properties { get; } = new(family);
        public override TextRun GetTextRun(int index) => index >= text.Length ? new TextEndOfParagraph(1) : new TextCharacters(text, index, text.Length - index, Properties);
        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit) =>
            new(limit, new(CultureInfo.CurrentCulture, new CharacterBufferRange(text, 0, Math.Min(limit, text.Length))));
        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) => index;
    }

    private sealed class SampleRun(FontFamily family) : TextRunProperties
    {
        public override Typeface Typeface => new(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public override double FontRenderingEmSize => 18;
        public override double FontHintingEmSize => 18;
        public override TextDecorationCollection TextDecorations => null!;
        public override Brush ForegroundBrush => Brushes.Black;
        public override Brush BackgroundBrush => null!;
        public override CultureInfo CultureInfo => CultureInfo.GetCultureInfo("zh-CN");
        public override TextEffectCollection TextEffects => null!;
    }

    private sealed class SampleParagraph(TextRunProperties properties) : TextParagraphProperties
    {
        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;
        public override TextAlignment TextAlignment => TextAlignment.Left;
        public override double LineHeight => 0;
        public override bool FirstLineInParagraph => true;
        public override TextRunProperties DefaultTextRunProperties => properties;
        public override TextWrapping TextWrapping => TextWrapping.Wrap;
        public override TextMarkerProperties TextMarkerProperties => null!;
        public override double Indent => 0;
    }
}
