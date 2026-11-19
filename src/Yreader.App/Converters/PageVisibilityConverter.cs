using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Yreader.App.Models;

namespace Yreader.App.Converters;

public sealed class PageVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is PageKind page && parameter is string expected &&
               expected.Split('|').Any(candidate => page.ToString().Equals(candidate, StringComparison.OrdinalIgnoreCase))
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
