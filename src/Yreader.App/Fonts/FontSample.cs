using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Drawing = System.Drawing;

namespace Yreader.App.Fonts;

public sealed record SampleWord(string Text, Int32Rect Bounds);
public sealed record SampleTextLine(int Id, string Text, Int32Rect Bounds, IReadOnlyList<SampleWord> Words);
public sealed record FontTextGroup(string Text, Int32Rect Bounds, IReadOnlyList<SampleWord> Words)
{
    public override string ToString() => Text;
}
public sealed record NativeFontHint(string Text, string Family, double PointSize, bool Mixed, Rect Bounds);

public sealed class FontSample
{
    public required byte[] Pixels { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required Drawing.Rectangle ScreenBounds { get; init; }
    public required Drawing.Point Pointer { get; init; }
    public required BitmapSource Image { get; init; }
    public IReadOnlyList<SampleTextLine> Lines { get; private set; } = [];

    public static FontSample Capture(Drawing.Rectangle area, Drawing.Point pointer)
    {
        if (area.Width <= 0 || area.Height <= 0 || (long)area.Width * area.Height > 25_000_000)
            throw new InvalidOperationException("选区过大，请缩小到一小段正文。");
        using var bitmap = new Drawing.Bitmap(area.Width, area.Height, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(area.Location, Drawing.Point.Empty, area.Size, Drawing.CopyPixelOperation.SourceCopy);
        var data = bitmap.LockBits(new Drawing.Rectangle(0, 0, area.Width, area.Height), Drawing.Imaging.ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
        byte[] pixels;
        try
        {
            pixels = new byte[area.Width * area.Height * 4];
            for (var row = 0; row < area.Height; row++)
                Marshal.Copy(data.Scan0 + row * data.Stride, pixels, row * area.Width * 4, area.Width * 4);
        }
        finally { bitmap.UnlockBits(data); }
        var image = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgra32, null, pixels, area.Width * 4);
        image.Freeze();
        return new FontSample { Pixels = pixels, Width = area.Width, Height = area.Height, ScreenBounds = area, Pointer = pointer, Image = image };
    }

    public FontSample Crop(Int32Rect area)
    {
        var pixels = new byte[area.Width * area.Height * 4];
        for (var row = 0; row < area.Height; row++)
            System.Buffer.BlockCopy(Pixels, ((area.Y + row) * Width + area.X) * 4, pixels, row * area.Width * 4, area.Width * 4);
        var image = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgra32, null, pixels, area.Width * 4);
        image.Freeze();
        return new FontSample { Pixels = pixels, Width = area.Width, Height = area.Height, Image = image,
            ScreenBounds = new(ScreenBounds.X + area.X, ScreenBounds.Y + area.Y, area.Width, area.Height),
            Pointer = new(ScreenBounds.X + area.X + area.Width / 2, ScreenBounds.Y + area.Y + area.Height / 2) };
    }

    public async Task<IReadOnlyList<FontTextGroup>> RecognizeAsync(CancellationToken cancellationToken)
    {
        Lines = [];
        var engine = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans"))
            ?? OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"));
        if (engine is null) throw new InvalidOperationException("系统未提供可用的文字识别语言。可以尝试可读取文字的应用，或在 Windows 语言设置中添加识别语言。");
        if (Width > OcrEngine.MaxImageDimension || Height > OcrEngine.MaxImageDimension)
            throw new InvalidOperationException("选区尺寸超过识别限制，请选择更小的一段文字。");
        using var writer = new DataWriter();
        writer.WriteBytes(Pixels);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8, Width, Height, BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken);
        if (result.TextAngle is { } angle && Math.Abs(angle) > 4)
            throw new InvalidOperationException("请选取横排、未旋转的正文。");
        var lines = new List<IReadOnlyList<SampleWord>>();
        var textLines = new List<SampleTextLine>();
        foreach (var line in result.Lines.Take(20))
        {
            var words = new List<SampleWord>();
            foreach (var word in line.Words)
            {
                var rect = word.BoundingRect;
                var bounds = new Int32Rect(Math.Max(0, (int)rect.X), Math.Max(0, (int)rect.Y),
                    Math.Min(Width - Math.Max(0, (int)rect.X), (int)Math.Ceiling(rect.Width)),
                    Math.Min(Height - Math.Max(0, (int)rect.Y), (int)Math.Ceiling(rect.Height)));
                if (bounds.Width < 2 || bounds.Height < 3 || string.IsNullOrWhiteSpace(word.Text)) continue;
                words.Add(new(FontSampleText.NormalizeOcrText(word.Text), bounds));
            }
            lines.Add(words);
            if (words.Count > 0)
            {
                var left = words.Min(word => word.Bounds.X);
                var top = words.Min(word => word.Bounds.Y);
                var right = words.Max(word => word.Bounds.X + word.Bounds.Width);
                var bottom = words.Max(word => word.Bounds.Y + word.Bounds.Height);
                textLines.Add(new(lines.Count - 1, FontSampleText.NormalizeOcrText(line.Text), new(left, top, right - left, bottom - top), words.ToArray()));
            }
        }
        Lines = textLines;
        return FontSampleText.GroupLines(this, lines);
    }
}

public static class NativeFontSampler
{
    private static int _reading;

    // Some providers block inside COM. Keep at most one outstanding request, never wait on the UI thread.
    public static async Task<NativeFontHint?> ReadAsync(Drawing.Point point, CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _reading, 1, 0) != 0) return null;
        var job = Task.Run(() =>
        {
            try
            {
                var element = AutomationElement.FromPoint(new Point(point.X, point.Y));
                if (element.Current.ProcessId == Environment.ProcessId || element.Current.IsPassword) return null;
                var provider = element;
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    if (provider.TryGetCurrentPattern(TextPattern.Pattern, out var value) && value is TextPattern pattern)
                    {
                        var range = pattern.RangeFromPoint(new Point(point.X, point.Y));
                        range.ExpandToEnclosingUnit(TextUnit.Line);
                        var familyValue = range.GetAttributeValue(TextPattern.FontNameAttribute);
                        var mixed = ReferenceEquals(familyValue, TextPattern.MixedAttributeValue)
                            || ReferenceEquals(range.GetAttributeValue(TextPattern.FontSizeAttribute), TextPattern.MixedAttributeValue);
                        if (mixed || range.GetText(101).Length > 100)
                        {
                            range = pattern.RangeFromPoint(new Point(point.X, point.Y));
                            range.ExpandToEnclosingUnit(TextUnit.Word);
                            familyValue = range.GetAttributeValue(TextPattern.FontNameAttribute);
                            mixed = ReferenceEquals(familyValue, TextPattern.MixedAttributeValue)
                                || ReferenceEquals(range.GetAttributeValue(TextPattern.FontSizeAttribute), TextPattern.MixedAttributeValue);
                        }
                        var text = range.GetText(101).Trim();
                        if (text.Length > 100) return null;
                        if (familyValue is not string family || text.Length == 0) return null;
                        var size = range.GetAttributeValue(TextPattern.FontSizeAttribute);
                        var rectangles = range.GetBoundingRectangles();
                        if (rectangles.Length < 1 || rectangles[0].IsEmpty) return null;
                        return new NativeFontHint(text, family, size is double number && double.IsFinite(number) ? number : 0, mixed,
                            rectangles[0]);
                    }
                    provider = TreeWalker.ControlViewWalker.GetParent(provider);
                    if (provider is null) return null;
                }
                return null;
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException or ArgumentException or UnauthorizedAccessException) { return null; }
            finally { Volatile.Write(ref _reading, 0); }
        }, CancellationToken.None);
        return await Task.WhenAny(job, Task.Delay(550, cancellationToken)) == job ? await job : null;
    }
}
