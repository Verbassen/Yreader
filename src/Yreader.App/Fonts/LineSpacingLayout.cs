using System.Globalization;
using System.Windows.Documents;
using System.Windows.Media;
using Yreader.Core.Services;

namespace Yreader.App.Fonts;

public sealed record LineSpacingLayoutResult(bool IsMatch, double ActualPixels, string? Reason)
{
    public double? FirstInkCenter { get; init; }
}

/// <summary>Verify the reader's fixed body line height, including real fallback fonts.</summary>
public static class LineSpacingLayout
{
    public static FlowDocument CreateDocument(FontFamily family, double size, double multiplier, IReadOnlyList<string> lines, int weight = 400, double characterSpacing = 0)
    {
        var paragraph = new Paragraph { Margin = new(0), TextIndent = 0, FontSize = size + characterSpacing, TextAlignment = TextAlignment.Left };
        for (var index = 0; index < lines.Count; index++)
        {
            if (index > 0) paragraph.Inlines.Add(new LineBreak());
            paragraph.Inlines.Add(new Run(lines[index]));
        }
        var document = new FlowDocument(paragraph) { FontFamily = FontFallback.ForReading(family), FontSize = size,
            Foreground = Brushes.Black, Background = Brushes.Transparent, LineHeight = size * multiplier,
            FontWeight = FontWeight.FromOpenTypeWeight(weight),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight, PagePadding = new(0), ColumnGap = 0 };
        // Keep OCR line breaks intact even when the comparison card is narrower than the source.
        document.PageWidth = NaturalWidth(document.FontFamily, size + characterSpacing, lines, weight);
        document.ColumnWidth = document.PageWidth;
        return document;
    }

    public static LineSpacingLayoutResult Evaluate(FontFamily family, double size, double multiplier, double dpi, IReadOnlyList<string> lines, int weight = 400, double characterSpacing = 0)
    {
        if (!FontMatchPolicy.IsSupportedSize(size) || !LineSpacingPolicy.IsSupported(multiplier) || !double.IsFinite(dpi) || dpi <= 0 || lines.Count < 4)
            return new(false, 0, "行距或字号超出支持范围，行高倍数需在 0.5–3 之间。");
        if (!CharacterSpacingPolicy.IsSupported(characterSpacing)) return new(false, 0, "字距需在 −2 至 12 之间。");
        var document = CreateDocument(family, size, multiplier, lines.Take(6).ToArray(), weight, characterSpacing);
        var width = document.PageWidth;
        var viewer = new FlowDocumentScrollViewer { Document = document, IsToolBarVisible = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        try
        {
            viewer.Measure(new Size(width, size * multiplier * 12 + 100));
            viewer.Arrange(new Rect(0, 0, width, size * multiplier * 12 + 100));
            viewer.UpdateLayout();
            var paragraph = (Paragraph)document.Blocks.FirstBlock;
            var origins = paragraph.Inlines.OfType<Run>().Select(run => run.ContentStart.GetCharacterRect(LogicalDirection.Forward).Y).ToArray();
            var gaps = origins.Zip(origins.Skip(1), (left, right) => (right - left) * dpi).ToArray();
            var desired = size * multiplier * dpi;
            var measured = gaps.Order().ElementAt(gaps.Length / 2);
            var isMatch = gaps.All(gap => double.IsFinite(gap) && Math.Abs(gap - desired) <= Math.Max(1, desired * .05));
            return new(isMatch, measured, isMatch ? null : "当前预览的实际行距与设置有偏差，请检查字体和字号。")
            {
                FirstInkCenter = FindFirstInkCenter(viewer, viewer)
            };
        }
        finally { viewer.Document = null; }
    }

    // A glyph's ink is not always centered in the line box, particularly with a fallback face.
    private static double? FindFirstInkCenter(Visual root, Visual node)
    {
        static bool HasText(Drawing drawing) =>
            drawing is GlyphRunDrawing || drawing is DrawingGroup group && group.Children.Any(HasText);
        if (node is DrawingVisual line && line.Drawing is { } drawing && HasText(drawing))
        {
            var bounds = line.TransformToAncestor(root).TransformBounds(VisualTreeHelper.GetContentBounds(line));
            if (!bounds.IsEmpty) return bounds.Y + bounds.Height / 2;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (VisualTreeHelper.GetChild(node, i) is Visual child && FindFirstInkCenter(root, child) is { } center)
                return center;
        return null;
    }

    private static double NaturalWidth(FontFamily family, double size, IReadOnlyList<string> lines, int weight) => Math.Max(1,
        lines.Max(text => new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal), size, Brushes.Black, 1).WidthIncludingTrailingWhitespace) + size * 4);
}
