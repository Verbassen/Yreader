using System.Text.RegularExpressions;

namespace Yreader.Infrastructure.Parsing;

public sealed class ChapterDetector(string? customPattern = null)
{
    private static readonly Regex DefaultPattern = new(
        @"^\s*(?:第[零〇一二两三四五六七八九十百千万0-9]+[章节卷部篇回]|chapter\s+[0-9ivxlcdm]+)\b.*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly Regex? _customPattern = string.IsNullOrWhiteSpace(customPattern)
        ? null
        : new Regex(customPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public bool IsChapterTitle(string line)
    {
        var candidate = line.Trim();
        return candidate.Length is > 0 and <= 120 &&
               (DefaultPattern.IsMatch(candidate) || (_customPattern?.IsMatch(candidate) ?? false));
    }
}

