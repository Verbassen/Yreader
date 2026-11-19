using System.Globalization;
using System.Windows.Data;
using Yreader.Core.Models;

namespace Yreader.App.Converters;

public sealed class ProgressConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double progress ? $"{progress:P0}" : "0%";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        ReadingStatus.Reading => "在读",
        ReadingStatus.Finished => "已读完",
        _ => "未开始"
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class DateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is DateTimeOffset date ? date.LocalDateTime.ToString("yyyy-MM-dd HH:mm", culture) : "尚未打开";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BookmarkExcerptConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var excerpt = values.ElementAtOrDefault(0) as string ?? string.Empty;
        var lines = values.ElementAtOrDefault(1) is int count ? Math.Clamp(count, 1, 5) : 2;
        var normalized = string.Join(" ", excerpt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var limit = lines * 18;
        return normalized.Length <= limit ? normalized : $"{normalized[..limit].TrimEnd()}…";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BookmarkLineHeightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Math.Clamp(value is int lines ? lines : 2, 1, 5) * 17d;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BookmarkCardHeightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        48d + Math.Clamp(value is int lines ? lines : 2, 1, 5) * 17d;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
