using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace Yreader.App.Fonts;

/// <summary>
/// FlowDocument has no tracking property. Let its formatter lay out a character cell at the
/// desired advance, then paint the original size in that cell. Both views keep real Runs:
/// wrapping, caret positions, selection, bookmarks and search all use the same unmodified text.
/// </summary>
internal sealed class CharacterSpacingLayout
{
    private static readonly ConditionalWeakTable<FrameworkElement, CharacterSpacingLayout> Active = new();
    private readonly ConditionalWeakTable<DrawingVisual, object> _painted = new();
    private readonly FrameworkElement _viewer;
    private readonly Brush _ink;
    private readonly Brush _cellInk;
    private readonly double _scale;

    private CharacterSpacingLayout(FrameworkElement viewer, Brush ink, double size, double spacing)
    {
        _viewer = viewer;
        _ink = ink.CloneCurrentValue();
        _ink.Freeze();
        _cellInk = ink.CloneCurrentValue();
        _cellInk.Freeze();
        _scale = size / (size + spacing);
        _viewer.LayoutUpdated += PaintVisibleLines;
    }

    // Only nonzero tracking needs any work. A separate brush identifies our text, so that
    // control labels, scrollbars, selection backgrounds and untracked headings stay untouched.
    public static Brush Configure(FrameworkElement viewer, Brush ink, double size, double spacing)
    {
        if (Active.TryGetValue(viewer, out var old))
        {
            viewer.LayoutUpdated -= old.PaintVisibleLines;
            Active.Remove(viewer);
        }
        if (spacing == 0 || !double.IsFinite(size + spacing) || size + spacing <= 0) return ink;
        var layout = new CharacterSpacingLayout(viewer, ink, size, spacing);
        Active.Add(viewer, layout);
        return layout._cellInk;
    }

    private void PaintVisibleLines(object? sender, EventArgs args)
    {
        if (_viewer.ActualWidth > 0 && _viewer.ActualHeight > 0) Visit(_viewer);
    }

    private void Visit(DependencyObject node)
    {
        if (node is DrawingVisual visual && !_painted.TryGetValue(visual, out _)
            && visual.Drawing is { } line && HasTrackedText(line))
        {
            // WPF can freeze or share the source drawings. Only replace a private copy
            // of each newly composed text line; retain its original clips and guidelines.
            var copy = line.CloneCurrentValue();
            RestoreInk(line, copy);
            if (copy.CanFreeze) copy.Freeze();
            using (var context = visual.RenderOpen()) context.DrawDrawing(copy);
            _painted.Add(visual, this);
        }
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
            Visit(VisualTreeHelper.GetChild(node, index));
    }

    private bool HasTrackedText(Drawing drawing) => drawing switch
    {
        GlyphRunDrawing text => ReferenceEquals(text.ForegroundBrush, _cellInk),
        DrawingGroup group => group.Children.Any(HasTrackedText),
        _ => false
    };

    private void RestoreInk(Drawing source, Drawing copy)
    {
        if (source is DrawingGroup group && copy is DrawingGroup target)
        {
            for (var i = 0; i < group.Children.Count; ++i)
                RestoreInk(group.Children[i], target.Children[i]);
            return;
        }
        if (source is not GlyphRunDrawing text || copy is not GlyphRunDrawing output
            || !ReferenceEquals(text.ForegroundBrush, _cellInk) || text.GlyphRun is not { } run) return;

        var em = run.FontRenderingEmSize * _scale;
        var offsets = new Point[run.GlyphIndices.Count];
        for (var i = 0; i < offsets.Length; i++)
        {
            var offset = run.GlyphOffsets?[i] ?? default;
            offsets[i] = new(offset.X * _scale + run.AdvanceWidths[i] * (1 - _scale) / 2, offset.Y * _scale);
        }
        // BlockLineHeight already places the baseline at the selected line height.
        output.GlyphRun = new GlyphRun(run.GlyphTypeface, run.BidiLevel, run.IsSideways, em, run.PixelsPerDip,
            run.GlyphIndices, run.BaselineOrigin, run.AdvanceWidths, offsets, run.Characters, run.DeviceFontName,
            run.ClusterMap, run.CaretStops, run.Language);
        output.ForegroundBrush = _ink;
    }
}
