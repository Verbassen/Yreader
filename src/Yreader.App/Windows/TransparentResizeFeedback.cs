using System.Windows;
using System.Windows.Media;
using System.Windows.Input;

namespace Yreader.App.Windows;

/// <summary>Pure geometry for transient feedback; no window, focus, timer or mouse capture.</summary>
public static class TransparentResizeFeedback
{
    public const double Proximity = 28;

    // Ctrl alone is a held reveal modifier, not a shortcut: never consume the key.
    // Hide when extra modifiers are down, so Ctrl+Shift/Alt/Win gestures cannot reveal it accidentally.
    public static bool ShouldReveal(bool eligibleBoundary, ModifierKeys modifiers) =>
        eligibleBoundary && modifiers == ModifierKeys.Control;

    public static bool IsNearBoundary(double x, double y, double width, double height) =>
        double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(width) && double.IsFinite(height)
        && width > 0 && height > 0 && x >= 0 && y >= 0 && x < width && y < height
        && (x < Proximity || y < Proximity || width - x <= Proximity || height - y <= Proximity);

    public static Geometry CreateCornerGeometry(double width, double height)
    {
        var geometry = new StreamGeometry();
        if (double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0)
        {
            // Limit each arm to one third of very small windows to avoid overlapping grips.
            var armX = Math.Min(16, width / 3);
            var armY = Math.Min(16, height / 3);
            using var context = geometry.Open();
            AddCorner(context, new(0, armY), new(0, 0), new(armX, 0));
            AddCorner(context, new(width - armX, 0), new(width, 0), new(width, armY));
            AddCorner(context, new(0, height - armY), new(0, height), new(armX, height));
            AddCorner(context, new(width - armX, height), new(width, height), new(width, height - armY));
        }
        geometry.Freeze();
        return geometry;
    }

    private static void AddCorner(StreamGeometryContext context, Point start, Point corner, Point end)
    {
        context.BeginFigure(start, isFilled: false, isClosed: false);
        context.LineTo(corner, isStroked: true, isSmoothJoin: false);
        context.LineTo(end, isStroked: true, isSmoothJoin: false);
    }
}
