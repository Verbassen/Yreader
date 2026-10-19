using Yreader.Core.Models;

namespace Yreader.Core.Services;

// Ctrl+B dimensions survive launches. Its position belongs to this window session,
// independently of normal-mode content offsets, movement and resizing.
public sealed class TransparentWindowSizePolicy(double startupWidth, double startupHeight)
{
    private (double Left, double Top)? _transparentPosition;
    public bool HasTransparentPosition => _transparentPosition.HasValue;

    public (double Left, double Top, double Width, double Height) GetTransparentBounds(
        TransparentWindowSettings settings, double initialLeft, double initialTop, double initialWidth, double initialHeight)
    {
        var size = GetTransparentSize(settings, initialWidth, initialHeight);
        var position = _transparentPosition ?? (initialLeft, initialTop);
        return (position.Item1, position.Item2, size.Width, size.Height);
    }

    public void RememberBounds(TransparentWindowSettings settings, double left, double top, double width, double height)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top) || !IsValidSize(width, height)) return;
        _transparentPosition = (left, top);
        RememberSize(settings, width, height);
    }

    public (double Width, double Height) GetTransparentSize(
        TransparentWindowSettings settings, double initialWidth, double initialHeight)
    {
        if (settings.LastWindowWidth is { } width && settings.LastWindowHeight is { } height
            && IsValidSize(width, height))
        {
            return (width, height);
        }
        return IsValidSize(initialWidth, initialHeight)
            ? (initialWidth, initialHeight)
            : (startupWidth, startupHeight);
    }

    public (double Width, double Height) GetNormalSize(TransparentWindowSettings settings, double width, double height) =>
        settings.KeepWindowSizeOnExit && IsValidSize(width, height)
            ? (width, height)
            : (startupWidth, startupHeight);

    public (double Left, double Top, double Width, double Height) GetNormalBounds(
        TransparentWindowSettings settings, double currentLeft, double currentTop, double currentWidth, double currentHeight)
    {
        var size = GetNormalSize(settings, currentWidth, currentHeight);
        // Restoring dimensions must not restore an old location or center the window.
        return (currentLeft, currentTop, size.Width, size.Height);
    }

    public static void RememberSize(TransparentWindowSettings settings, double width, double height)
    {
        if (!IsValidSize(width, height)) return;
        settings.LastWindowWidth = width;
        settings.LastWindowHeight = height;
    }

    private static bool IsValidSize(double width, double height) =>
        double.IsFinite(width) && double.IsFinite(height) && width >= 1 && height >= 1;
}
