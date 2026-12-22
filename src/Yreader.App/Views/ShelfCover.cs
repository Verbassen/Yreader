using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yreader.App.Services;
using Yreader.Core.Models;

namespace Yreader.App.Views;

/// <summary>Use embedded EPUB artwork when available, otherwise typeset a local jacket.</summary>
public sealed class ShelfCover : FrameworkElement
{
    public static readonly DependencyProperty BookProperty = DependencyProperty.Register(
        nameof(Book), typeof(BookRecord), typeof(ShelfCover),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender,
            (sender, _) => ((ShelfCover)sender).RefreshCover()));

    private BitmapSource? _image;
    private CancellationTokenSource? _pending;
    private ScrollViewer? _viewport;
    private bool _nearViewport;

    public ShelfCover()
    {
        Loaded += (_, _) => RefreshCover();
        Unloaded += (_, _) => Detach();
        IsVisibleChanged += (_, _) => RefreshCover();
    }

    private void Detach()
    {
        if (_viewport is not null) _viewport.ScrollChanged -= OnScroll;
        _viewport = null;
        _nearViewport = false;
        ClearCover();
    }

    private void RefreshCover()
    {
        Detach();
        if (!IsLoaded || !IsVisible || Book is not { Format: BookFormat.Epub, SourceAvailable: true }) return;
        // The grid uses a nonvirtualizing UniformGrid. Keep just one extra row ready on either side.
        for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ScrollViewer viewer) continue;
            if (!viewer.CanContentScroll)
            {
                _viewport = viewer;
                viewer.ScrollChanged += OnScroll;
            }
            break;
        }
        UpdateViewport();
    }

    private void OnScroll(object sender, ScrollChangedEventArgs args) => UpdateViewport();

    private void UpdateViewport()
    {
        var near = true;
        if (_viewport is { } viewer)
        {
            if (!viewer.IsAncestorOf(this)) return;
            var y = TranslatePoint(new Point(), viewer).Y;
            near = y >= -2 * ActualHeight && y <= viewer.ActualHeight + ActualHeight;
        }
        if (_nearViewport == near) return;
        _nearViewport = near;
        if (near && Book is { } book) LoadCover(book);
        else ClearCover();
    }

    private void ClearCover()
    {
        _pending?.Cancel();
        _pending = null;
        if (_image is null) return;
        _image = null;
        InvalidateVisual();
    }

    private async void LoadCover(BookRecord book)
    {
        using var request = new CancellationTokenSource();
        _pending = request;
        try
        {
            var image = await EpubCoverLoader.LoadAsync(book, IsVisible, request.Token);
            if (request.IsCancellationRequested || image is null) return;
            _image = image;
            InvalidateVisual();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (_pending == request) _pending = null;
        }
    }

    public BookRecord? Book
    {
        get => (BookRecord?)GetValue(BookProperty);
        set => SetValue(BookProperty, value);
    }

    private static readonly Typeface TitleFace = new(new FontFamily("Georgia, SimSun, Microsoft YaHei UI"),
        FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly DrawingGroup[] Jackets = [MakeJacket(0), MakeJacket(1), MakeJacket(2), MakeJacket(3)];

    protected override void OnRender(DrawingContext context)
    {
        if (Book is not { } book || ActualWidth <= 0 || ActualHeight <= 0) return;
        if (_image is { } image)
        {
            var scale = Math.Min(ActualWidth / image.PixelWidth, ActualHeight / image.PixelHeight);
            var width = image.PixelWidth * scale;
            var height = image.PixelHeight * scale;
            context.DrawImage(image, new Rect((ActualWidth - width) / 2, (ActualHeight - height) / 2, width, height));
            return;
        }
        var title = book.Title.AsSpan();
        var index = title.IndexOfAny("夜月星航船舟帆海潮洋".AsSpan()) >= 0 ? 1
            : title.IndexOfAny("冬雪霜寒冰北".AsSpan()) >= 0 ? 3
            : title.IndexOfAny("山峰岭森林树松溪谷".AsSpan()) >= 0 ? 0
            : title.IndexOfAny("书页卷集诗稿".AsSpan()) >= 0 ? 2
            : (int)((uint)book.Id.GetHashCode() % Jackets.Length);
        context.PushTransform(new ScaleTransform(ActualWidth / 200, ActualHeight / 272));
        context.DrawDrawing(Jackets[index]);
        var text = new FormattedText(book.Title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            TitleFace, book.Title.Length <= 6 ? 27 : 19, index == 1 ? Brushes.Ivory : Brushes.MidnightBlue,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = 166,
            MaxLineCount = 2,
            TextAlignment = TextAlignment.Center,
            Trimming = TextTrimming.CharacterEllipsis
        };
        context.DrawText(text, new Point(20, Math.Max(14, 49 - text.Height / 2)));
        context.Pop();
    }

    private static DrawingGroup MakeJacket(int variant)
    {
        static Color Tone(string color) => (Color)ColorConverter.ConvertFromString("#" + color);
        static Brush Ink(string color) => new SolidColorBrush(Tone(color));
        static Brush Wash(string top, string bottom) => new LinearGradientBrush(Tone(top), Tone(bottom), 90);
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            void Shape(Brush fill, string path) => dc.DrawGeometry(fill, null, Geometry.Parse(path));
            void Dot(string fill, double x, double y, double r) => dc.DrawEllipse(Ink(fill), null, new Point(x, y), r, r);
            void Pine(double x, double y, double height, string color)
            {
                dc.PushTransform(new TranslateTransform(x, y));
                dc.PushTransform(new ScaleTransform(height / 60, height / 60));
                Shape(Ink(color), "M0 -60 L6 -39 3 -40 10 -26 5 -27 14 -11 8 -12 16 0 -16 0 -8 -12 -14 -11 -5 -27 -10 -26 -3 -40 -6 -39 Z");
                dc.Pop();
                dc.Pop();
            }

            var bounds = new Rect(0, 0, 200, 272);
            dc.PushClip(new RectangleGeometry(bounds, 4, 4));
            switch (variant)
            {
                case 0:
                    dc.DrawRectangle(Wash("BEDCD7", "FFF2D6"), null, bounds);
                    Dot("FFF0D3", 143, 101, 22);
                    Shape(Wash("609098", "EFF8EE"), "M0 142 30 109 42 117 75 87 106 119 113 113 140 132 165 111 200 137V226H0Z");
                    Shape(Wash("386777", "DBEFE6"), "M0 145 31 134 68 154 85 150 112 169 174 129 200 122V247H0Z");
                    Shape(Wash("437579", "BCCFC9"), "M0 161 56 179 76 177 114 197 167 171 200 157V272H0Z");
                    Shape(Wash("265B60", "13343D"), "M0 222Q84 254 200 186V272H0Z");
                    for (var x = 0; x < 220; x += 9)
                        Pine(x, 232 - Math.Max(0, x - 95) * .34, 12 + x * 7 % 25, "275259");
                    for (var x = 2; x < 215; x += 16)
                        Pine(x, 275, 30 + x * 3 % 41 + Math.Abs(x - 80) * .24, "142F3A");
                    break;
                case 1:
                    dc.DrawRectangle(Wash("111B43", "6579A5"), null, bounds);
                    for (var i = 1; i <= 106; ++i)
                        Dot("87F8F7FF", i * 73 % 199, i * i * 23 % 195, i % 5 == 0 ? .9 : .48);
                    Shape(Ink("FFEDBF"), "M142 88 A19 19 0 1 1 115 111 A18 18 0 0 0 142 88Z");
                    Shape(Ink("24365A"), "M0 178Q55 166 104 188L154 173 199 155V210H0Z");
                    dc.DrawRectangle(Wash("445A8A", "101F40"), null, new Rect(0, 194, 200, 78));
                    for (var i = 0; i < 22; i++)
                        dc.DrawRectangle(Ink("90F5D396"), null, new Rect(134 - i * 9 % 24, 196 + 3 * i, 4 + i * 7 % 30, 1));
                    Shape(Ink("F9EBCF"), "M83 147V203H58Q78 174 83 147 M87 166L105 203H87Z");
                    Shape(Ink("111E41"), "M54 206H110L100 214H66Z");
                    break;
                case 2:
                    dc.DrawRectangle(Wash("F1DAB9", "FFF7E4"), null, bounds);
                    Shape(Wash("F5B264", "BA502B"), "M0 92Q130 162 200 106V272H0Z");
                    Shape(Wash("FCE5BD", "D56E32"), "M0 210C102 212 106 140 205 72V272H0Z");
                    Shape(Wash("B24922", "F6A64D"), "M0 199Q72 213 111 258Q128 157 200 137V272H0Z");
                    Shape(Wash("FFF9DC", "E4AA71"), "M0 203C72 179 86 92 185 107Q111 142 111 258Q89 200 0 203");
                    Shape(Wash("C57B45", "FFE7B8"), "M111 258Q100 164 185 107Q139 144 111 258");
                    Shape(Ink("EFBC80"), "M0 204Q74 187 111 258Q68 211 0 204");
                    break;
                default:
                    dc.DrawRectangle(Wash("9CAFD7", "F9F0E5"), null, bounds);
                    Shape(Wash("5978AB", "D7E1F8"), "M0 123 32 129 83 166 139 135 156 142 200 115V212H0Z");
                    Shape(Ink("546E9A"), "M0 158Q40 141 119 188L200 141V242H0Z");
                    for (var x = 5; x < 210; x += 13)
                        Pine(x, 222, 30 + x * 7 % 30, "324A71");
                    Shape(Ink("B7CDEA"), "M0 198Q113 220 200 189V272H0Z");
                    Shape(Ink("263555"), "M87 209 124 178H164L193 207H186V235H93V209Z");
                    Shape(Ink("E0E9F6"), "M81 209 116 174H165L200 209H190L161 182 133 209Z");
                    dc.DrawRectangle(Ink("FFCC85"), null, new Rect(151, 210, 9, 12));
                    dc.DrawRectangle(Ink("FFCC85"), null, new Rect(163, 210, 9, 12));
                    Shape(Wash("E0E9F6", "92A8D1"), "M0 221Q66 241 200 230V272H0Z");
                    for (var i = 2; i < 77; i++)
                        Dot("AFEBF2FF", i * 47 % 200, i * i % 171 + 74, i % 4 == 0 ? 1.6 : .9);
                    break;
            }

            var cloth = new LinearGradientBrush();
            cloth.StartPoint = new Point(0, 0);
            cloth.EndPoint = new Point(1, 0);
            cloth.GradientStops.Add(new GradientStop(Tone("60081924"), 0));
            cloth.GradientStops.Add(new GradientStop(Tone("3BFFFFFF"), .38));
            cloth.GradientStops.Add(new GradientStop(Tone("50010F21"), .57));
            cloth.GradientStops.Add(new GradientStop(Tone("2DFFFFFF"), .74));
            cloth.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            dc.DrawRectangle(cloth, null, new Rect(0, 0, 17, 272));
            dc.Pop();
        }
        drawing.Freeze();
        return drawing;
    }
}
