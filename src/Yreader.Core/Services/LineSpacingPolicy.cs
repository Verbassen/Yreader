namespace Yreader.Core.Services;

public static class LineSpacingPolicy
{
    public const double MinimumMultiplier = 0.5;
    public const double MaximumMultiplier = 3;
    public static bool IsSupported(double value) => double.IsFinite(value) && value is >= MinimumMultiplier and <= MaximumMultiplier;

    public static bool TryGetMultiplier(double sourcePixels, double finalSize, double destinationDpi, out double multiplier)
    {
        multiplier = double.NaN;
        if (!double.IsFinite(sourcePixels) || sourcePixels <= 0 || !FontMatchPolicy.IsSupportedSize(finalSize)
            || !double.IsFinite(destinationDpi) || destinationDpi <= 0) return false;
        multiplier = sourcePixels / destinationDpi / finalSize;
        return IsSupported(multiplier);
    }
}

[Flags]
public enum ReadingMatchFields { None = 0, Font = 1, Size = 2, LineHeight = 4, Weight = 8, CharacterSpacing = 16, All = Font | Size | LineHeight | Weight | CharacterSpacing }

public sealed record ReadingMatchStyle(ReadingFontStyle Font, double LineHeight, double CharacterSpacing = 0)
{
    public ReadingMatchStyle SelectFrom(ReadingMatchStyle chosen, ReadingMatchFields fields) => new(
        new((fields & ReadingMatchFields.Font) != 0 ? chosen.Font.Family : Font.Family,
            (fields & ReadingMatchFields.Font) != 0 ? chosen.Font.AssetId : Font.AssetId,
            (fields & ReadingMatchFields.Size) != 0 ? chosen.Font.Size : Font.Size,
            (fields & ReadingMatchFields.Weight) != 0 ? chosen.Font.Weight : Font.Weight),
        (fields & ReadingMatchFields.LineHeight) != 0 ? chosen.LineHeight : LineHeight,
        (fields & ReadingMatchFields.CharacterSpacing) != 0 ? chosen.CharacterSpacing : CharacterSpacing);
}
