using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace Yreader.App.Converters;

/// <summary>Small, reusable paper jackets. Never opens the source book or fetches artwork.</summary>
public sealed class BookCoverConverter : IValueConverter
{
    private readonly DrawingImage[] _jackets =
    [
        Jacket("#96C6B8", "#438879", "#1E544E", 24, 13, "M0 33 L13 17 L23 28 L30 23 L36 30 V48 H0 Z", "M0 42 L27 26 L36 34 V48 H0 Z"),
        Jacket("#EAB190", "#C06D46", "#824438", 14, 17, "M0 30 Q14 16 36 33 V48 H0 Z", "M0 39 Q15 34 36 25 V48 H0 Z"),
        Jacket("#5D7696", "#344F73", "#213954", 24, 13, "M0 27 L20 35 L36 21 V48 H0 Z", "M0 43 L17 27 L36 41 V48 H0 Z"),
        Jacket("#D3BA73", "#A27B39", "#73552D", 23, 20, "M0 26 Q22 34 36 21 V48 H0 Z", "M0 26 Q15 28 36 43 V48 H0 Z"),
        Jacket("#B9ACCA", "#87739C", "#514467", 15, 12, "M0 29 Q22 8 36 34 V48 H0 Z", "M0 35 Q15 42 36 28 V48 H0 Z")
    ];

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        _jackets[value is Guid id ? (int)((uint)id.GetHashCode() % _jackets.Length) : 0];

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static DrawingImage Jacket(string sky, string hills, string shore, int x, int y, string far, string near)
    {
        static Brush Ink(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, 36, 48), 3, 3));
            dc.DrawRectangle(Ink(sky), null, new Rect(0, 0, 36, 48));
            dc.DrawEllipse(Ink("#FFF0CC"), null, new Point(x, y), 5, 5);
            dc.DrawGeometry(Ink(hills), null, Geometry.Parse(far));
            dc.DrawGeometry(Ink(shore), null, Geometry.Parse(near));
            dc.DrawRectangle(Ink("#32000000"), null, new Rect(0, 0, 4, 48));
            dc.DrawRectangle(Ink("#45FFFFFF"), null, new Rect(4, 0, 1, 48));
            dc.Pop();
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
