using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yreader.App.Fonts;

internal static class FontMatchProbe
{
    public static void Run(Dictionary<string, object> results)
    {
        const string text = "春天的阳光落在窗前";
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, 400, 70));
            drawing.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("SimSun"), 24, Brushes.Black, 1), new Point(10, 10));
        }
        var bitmap = new RenderTargetBitmap(400, 70, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze();
        var pixels = new byte[400 * 70 * 4]; bitmap.CopyPixels(pixels, 1600, 0);
        var sample = new FontSample { Width = 400, Height = 70, Pixels = pixels, Image = bitmap, ScreenBounds = new(0, 0, 400, 70), Pointer = new(50, 25) };
        var group = new FontTextGroup(text, new(8, 8, 245, 32), [new(text, new(8, 8, 245, 32))]);
        var watch = Stopwatch.StartNew();
        var fonts = Pump(ReaderFontCatalog.Current.GetChoicesAsync());
        results["catalogMs"] = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        results["fontCount"] = fonts.Count;
        watch.Restart();
        var candidates = Pump(FontVisualMatcher.MatchAsync(sample, group, fonts, null, "SimSun", 1, CancellationToken.None));
        results["coldMatchMs"] = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        results["firstCandidate"] = candidates.FirstOrDefault()?.Font.Name ?? "none";
        watch.Restart();
        Pump(FontVisualMatcher.MatchAsync(sample, group, fonts, null, "SimSun", 1, CancellationToken.None));
        results["warmMatchMs"] = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        try
        {
            watch.Restart();
            var recognized = Pump(sample.RecognizeAsync(CancellationToken.None));
            results["localOcrMs"] = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
            results["localOcrText"] = string.Join("|", recognized.Select(item => item.Text));
        }
        catch (Exception e) { results["localOcrError"] = e.GetType().Name + ": " + e.Message; }
        var card = new FontMatchWindow();
        card.SetGroups([group], group);
        card.SetCandidates(candidates, fonts);
        card.ShowPreview(sample, group, ReaderFontCatalog.Current.Resolve(candidates[0].Font), candidates[0].Size, 1);
        card.SetReady("相近字体与视觉字号 · 请对照原图确认；其他样式和阅读位置保留。", true, false);
        SaveCard(card, "yreader-0.1.50-font-card.png");
        card.SetDownloading(.42);
        SaveCard(card, "yreader-0.1.50-font-download.png");
        card.FinishDownloading(); card.Close();
    }

    private static void SaveCard(FontMatchWindow card, string name)
    {
        var root = (FrameworkElement)card.Content;
        if (root.Resources.MergedDictionaries.Count == 0)
            foreach (var dictionaryName in new[] { "Colors", "Controls" })
                root.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri($"/Yreader;component/Themes/{dictionaryName}.xaml", UriKind.Relative) });
        root.Measure(new Size(328, double.PositiveInfinity));
        root.Arrange(new Rect(0, 0, 328, root.DesiredSize.Height)); root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(656, (int)Math.Ceiling(root.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var directory = Path.Combine(Environment.CurrentDirectory, "output", "playwright");
        Directory.CreateDirectory(directory);
        using var stream = File.Create(Path.Combine(directory, name)); encoder.Save(stream);
    }

    private static T Pump<T>(Task<T> task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => Dispatcher.CurrentDispatcher.BeginInvoke(() => frame.Continue = false),
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.PushFrame(frame);
        }
        return task.GetAwaiter().GetResult();
    }
}
