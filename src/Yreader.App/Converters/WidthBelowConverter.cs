using System.Globalization;
using System.Windows.Data;

namespace Yreader.App.Converters;

public sealed class WidthBelowConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double width && parameter is string text
        && double.TryParse(text, CultureInfo.InvariantCulture, out var breakpoint) && width < breakpoint;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
