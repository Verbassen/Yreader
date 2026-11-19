using Drawing = System.Drawing;

namespace Yreader.App.Fonts;

/// <summary>The desktop input boundary, injectable for off-screen capture/selection regression checks.</summary>
public sealed record FontMatchInput(
    Func<Drawing.Rectangle, Drawing.Point, CancellationToken, Task<FontSample>> Capture,
    Func<FontSample, double, Int32Rect?> SelectRegion,
    Func<Drawing.Point, CancellationToken, Task<NativeFontHint?>> ReadFont);
