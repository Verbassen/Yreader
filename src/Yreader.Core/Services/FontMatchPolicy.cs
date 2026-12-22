namespace Yreader.Core.Services;

public static class FontMatchPolicy
{
    public const double MinimumSize = 6;
    public const double MaximumSize = 96;

    public static bool IsSupportedSize(double size) => double.IsFinite(size) && size is >= MinimumSize and <= MaximumSize;

    public static double EstimateSize(double sourceInkPixels, double referenceInkPixels, double referenceSize, double targetDpiScale)
    {
        if (!double.IsFinite(sourceInkPixels) || !double.IsFinite(referenceInkPixels) || !double.IsFinite(referenceSize)
            || !double.IsFinite(targetDpiScale) || sourceInkPixels <= 0 || referenceInkPixels <= 0 || referenceSize <= 0 || targetDpiScale <= 0)
            throw new ArgumentOutOfRangeException(nameof(sourceInkPixels));
        return Math.Round(sourceInkPixels / referenceInkPixels * referenceSize / targetDpiScale, 2);
    }
}

public sealed record ReadingFontStyle(string Family, string? AssetId, double Size, int Weight = 400);

/// <summary>An asynchronous result is valid only for the book and style the user confirmed.</summary>
public sealed class FontMatchIntent(Guid? bookId, ReadingFontStyle originalStyle, double? originalLineHeight = null,
    bool initiallyBossHidden = false, double? originalCharacterSpacing = null)
{
    public bool IsCancelled { get; private set; }
    public void Cancel() => IsCancelled = true;
    public bool CanApply(Guid? currentBookId, ReadingFontStyle currentStyle, bool bossHidden, double? currentLineHeight = null,
        double? currentCharacterSpacing = null) =>
        !IsCancelled && bossHidden == initiallyBossHidden && bookId == currentBookId && originalStyle == currentStyle
        && (originalLineHeight is null || originalLineHeight == currentLineHeight)
        && (originalCharacterSpacing is null || originalCharacterSpacing == currentCharacterSpacing);
}
