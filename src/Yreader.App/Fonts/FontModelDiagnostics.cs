using System.Globalization;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yreader.App.Fonts;

/// <summary>Explicit command-line smoke test. No mutex, settings, user screenshots or reader window.</summary>
internal static class FontModelDiagnostics
{
    public static async Task RunAsync()
    {
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, 160, 48));
            context.DrawText(new FormattedText("Sample", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Arial"), 24, Brushes.Black, 1), new Point(8, 6));
        }
        var image = new RenderTargetBitmap(160, 48, 96, 96, PixelFormats.Pbgra32); image.Render(drawing); image.Freeze();
        var pixels = new byte[160 * 48 * 4]; image.CopyPixels(pixels, 640, 0);
        var sample = new FontSample { Width = 160, Height = 48, Image = image, Pixels = pixels,
            ScreenBounds = new(0, 0, 160, 48), Pointer = new(20, 20) };
        var group = new FontTextGroup("Sample", new(0, 0, 160, 48), [new("Sample", new(0, 0, 160, 48))]);
        var result = await FontIdClassifier.Current.ClassifyAsync(sample, group, CancellationToken.None);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            version = typeof(FontModelDiagnostics).Assembly.GetName().Version?.ToString(3),
            modelRevision = FontIdClassifier.Revision, result.ModelName, input = "synthetic WPF Arial Sample; not a recognition accuracy test",
            result.LoadMs, result.InferenceMs, candidates = result.Predictions.Select(p => p.Identity.ClassName)
        }));
    }
}
