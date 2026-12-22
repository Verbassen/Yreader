namespace Yreader.Core.Services;

/// <summary>Extra advance of a full-width Chinese character, in the same logical units as the font size.</summary>
public static class CharacterSpacingPolicy
{
    public const double Minimum = -2;
    public const double Maximum = 12;
    public static bool IsSupported(double value) => double.IsFinite(value) && value is >= Minimum and <= Maximum;

    public static bool TryMatch(double sourcePitch, double fontSize, double dpi, out double spacing)
    {
        spacing = double.NaN;
        if (!double.IsFinite(sourcePitch) || sourcePitch <= 0 || !FontMatchPolicy.IsSupportedSize(fontSize)
            || !double.IsFinite(dpi) || dpi <= 0) return false;
        spacing = Math.Round(sourcePitch / dpi - fontSize, 2, MidpointRounding.AwayFromZero);
        return IsSupported(spacing);
    }
}
