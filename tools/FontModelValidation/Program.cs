using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Yreader.App.Fonts;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var root = Path.GetFullPath(args.Length > 0 ? args[0] : Environment.CurrentDirectory);
        var directory = Path.Combine(root, "artifacts", "qa", "font-model-0.1.57");
        var modelDir = Path.Combine(root, "models", "font-classify");
        using var process = Process.GetCurrentProcess();
        object Memory() { process.Refresh(); return new { privateBytes = process.PrivateMemorySize64, workingSet = process.WorkingSet64, peakWorkingSet = process.PeakWorkingSet64 }; }
        var before = Memory();
        using var classifier = new FontModelClassifier(modelDir);
        var provider = new FontCandidateProvider(classifier);
        var fonts = ReaderFontCatalog.Current.GetChoicesAsync().GetAwaiter().GetResult();
        var labels = JsonSerializer.Deserialize<ModelFontIdentity[]>(File.ReadAllText(Path.Combine(modelDir, "labels.json")))!;
        var python = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "python-results.json")));
        var records = new List<object>();
        var evidence = new List<object>();
        foreach (var row in python.RootElement.GetProperty("samples").EnumerateArray())
        {
            var id = row.GetProperty("id").GetString()!;
            var expected = row.GetProperty("expected").GetString()!;
            var groundTruthFamily = labels.FirstOrDefault(label => label.ClassName == expected)?.Family ?? expected;
            var text = row.GetProperty("text").GetString()!;
            var bitmap = new BitmapImage(new Uri(Path.Combine(directory, id + ".png")));
            var image = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0); image.Freeze();
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4]; image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            var sample = new FontSample { Pixels = pixels, Width = image.PixelWidth, Height = image.PixelHeight, Image = image,
                ScreenBounds = new(0, 0, image.PixelWidth, image.PixelHeight), Pointer = new(12, 12) };
            var group = new FontTextGroup(text, new(0, 0, sample.Width, sample.Height), [new(text, new(0, 0, sample.Width, sample.Height))]);
            var input = FontModelPreprocessor.Create(sample, group);
            var pyInput = Floats(Path.Combine(directory, id + ".python-input.f32"));
            var inputError = input.Zip(pyInput, (a, b) => Math.Abs(a - b)).ToArray();
            if (inputError.Max() > .018f) throw new InvalidDataException("Preprocessing exceeded one-byte OpenCV interpolation tolerance.");
            var preModelMemory = Memory();
            var watch = Stopwatch.StartNew();
            var prediction = classifier.ClassifyAsync(sample, group, CancellationToken.None).GetAwaiter().GetResult();
            if (!prediction.Predictions.Select(p => p.Identity.ClassName).SequenceEqual(row.GetProperty("top3").EnumerateArray().Select(x => x.GetString())))
                throw new InvalidDataException("C# and Python top-three rankings differ: " + id);
            var classifyMs = watch.Elapsed.TotalMilliseconds;
            var modelMemory = Memory();
            // Original 0.1.56 raster algorithm, unchanged, on the identical image and installed catalog.
            watch.Restart();
            var baseline = FontVisualMatcher.MatchAsync(sample, group, fonts, null, "SimSun", 1, CancellationToken.None).GetAwaiter().GetResult();
            var baselineMs = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            var full = provider.AnalyzeAsync(sample, group, fonts, null, "SimSun", 18, 1, CancellationToken.None).GetAwaiter().GetResult();
            var card = new FontMatchWindow();
            card.SetGroups([group], group); card.SetCandidates(full.Candidates, fonts);
            var chosen = full.Candidates.First();
            card.ShowPreview(sample, group, chosen.Font.Available ? ReaderFontCatalog.Current.Resolve(chosen.Font) : null, chosen.Size, 1);
            card.SetReady(full.Notice ?? "", true, false);
            var body = (FrameworkElement)card.Content;
            body.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Yreader;component/Themes/Colors.xaml", UriKind.Relative) });
            body.Measure(new Size(380, double.PositiveInfinity)); body.Arrange(new Rect(0, 0, 380, body.DesiredSize.Height)); body.UpdateLayout();
            var fullMs = watch.Elapsed.TotalMilliseconds;
            if (records.Count == 0 || id.StartsWith("NotoSansSC-36", StringComparison.Ordinal))
            {
                var render = new RenderTargetBitmap(380, (int)Math.Ceiling(body.ActualHeight), 96, 96, PixelFormats.Pbgra32); render.Render(body);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(render));
                using var file = File.Create(Path.Combine(directory, id + ".card.png")); encoder.Save(file);
            }
            card.Close();
            records.Add(new { id, expected, groundTruthFamily,
                groundTruthFamilyInstalled = fonts.Any(font => font.Available && ReaderFontCatalog.MatchesName(font.Family, groundTruthFamily)),
                preprocessingMaxAbs = inputError.Max(), preprocessingMeanAbs = inputError.Average(),
                prediction.LoadMs, prediction.InferenceMs, classifyMs, preModelMemory, modelMemory, baselineMs,
                baselineTop3 = baseline.Select(c => c.Font.Family),
                baselineTop1Hit = baseline.FirstOrDefault() is { } first && ReaderFontCatalog.MatchesName(first.Font.Family, groundTruthFamily),
                baselineTop3Hit = baseline.Any(c => ReaderFontCatalog.MatchesName(c.Font.Family, groundTruthFamily)),
                modelTop3 = prediction.Predictions.Select(p => p.Identity.ClassName),
                top1Hit = prediction.Predictions[0].Identity.ClassName == expected,
                top3Hit = prediction.Predictions.Any(p => p.Identity.ClassName == expected),
                pythonTop3Agrees = prediction.Predictions.Select(p => p.Identity.ClassName).SequenceEqual(row.GetProperty("top3").EnumerateArray().Select(x => x.GetString())),
                fullKnownTextToOffscreenPreviewMs = fullMs,
                choices = full.Candidates.Select(c => new { c.Font.Name, c.Font.Available, c.Font.CanDownload, model = c.ModelPrediction is not null, c.VisualReview }) });
            if (id.StartsWith("SimSun-24", StringComparison.Ordinal))
            {
                var count = classifier.InferenceCount;
                var source = provider.AnalyzeAsync(sample, group, fonts, "SimSun", "Arial", 18, 1, CancellationToken.None).GetAwaiter().GetResult();
                evidence.Add(new { scenario = "source-priority", modelSkipped = classifier.InferenceCount == count, source = source.Candidates[0].ReportedBySource });
                using var missing = new FontModelClassifier(Path.Combine(directory, "intentionally-absent-model"));
                var fallback = new FontCandidateProvider(missing).AnalyzeAsync(sample, group, fonts, null, "Arial", 18, 1, CancellationToken.None).GetAwaiter().GetResult();
                evidence.Add(new { scenario = "missing-model", safeFallback = fallback.Model is null && fallback.Candidates.Count > 0, fallback.Notice });
                watch.Restart();
                try
                {
                    var groups = sample.RecognizeAsync(CancellationToken.None).GetAwaiter().GetResult();
                    var ocrMs = watch.Elapsed.TotalMilliseconds;
                    if (groups.Count == 0) throw new InvalidDataException("OCR returned no valid text groups on this PIL synthetic image.");
                    var target = groups.First();
                    var endToEnd = provider.AnalyzeAsync(sample, target, fonts, null, "SimSun", 18, 1, CancellationToken.None).GetAwaiter().GetResult();
                    evidence.Add(new { scenario = "synthetic-ocr-to-candidates", ocrMs, completeMs = watch.Elapsed.TotalMilliseconds,
                        ocrText = target.Text, candidateCount = endToEnd.Candidates.Count });
                }
                catch (Exception e) { evidence.Add(new { scenario = "synthetic-ocr", error = e.Message }); }
            }
        }
        var after = Memory();
        // Separate WPF-rendered sample matching the established 0.1.56 OCR probe.
        try
        {
            const string text = "春天的阳光落在窗前";
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, 400, 70));
                drawing.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("SimSun"), 24, Brushes.Black, 1), new Point(10, 10));
            }
            var bitmap = new RenderTargetBitmap(400, 70, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Freeze();
            var pixels = new byte[400 * 70 * 4]; bitmap.CopyPixels(pixels, 1600, 0);
            var sample = new FontSample { Pixels = pixels, Width = 400, Height = 70, Image = bitmap, ScreenBounds = new(0, 0, 400, 70), Pointer = new(20, 20) };
            var watch = Stopwatch.StartNew();
            var groups = Wait(sample.RecognizeAsync(CancellationToken.None));
            var ocrMs = watch.Elapsed.TotalMilliseconds;
            if (groups.Count == 0) throw new InvalidDataException("WPF synthetic OCR returned no valid text groups.");
            var group = groups.First();
            var resultWithOcr = provider.AnalyzeAsync(sample, group, fonts, null, "SimSun", 18, 1, CancellationToken.None).GetAwaiter().GetResult();
            var card = new FontMatchWindow(); card.SetGroups(groups, group); card.SetCandidates(resultWithOcr.Candidates, fonts);
            var first = resultWithOcr.Candidates.First();
            card.ShowPreview(sample, group, ReaderFontCatalog.Current.Resolve(first.Font), first.Size, 1);
            var body = (FrameworkElement)card.Content;
            body.Measure(new Size(380, double.PositiveInfinity)); body.Arrange(new Rect(0, 0, 380, body.DesiredSize.Height)); body.UpdateLayout();
            evidence.Add(new { scenario = "WPF-synthetic-OCR-to-offscreen-preview", ocrMs, completeMs = watch.Elapsed.TotalMilliseconds,
                ocrText = group.Text, candidateCount = resultWithOcr.Candidates.Count });
            card.Close();
        }
        catch (Exception e) { evidence.Add(new { scenario = "WPF-synthetic-OCR", error = e.Message }); }
        var result = new { environment = new { cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"), cores = Environment.ProcessorCount,
                os = Environment.OSVersion.ToString(), runtime = Environment.Version.ToString(), installedFontCount = fonts.Count },
            before, after, records, evidence, methodology = "Synthetic PIL known-font raster images, local OCR and offscreen WPF card. No desktop capture, user data, global hotkeys, tray, downloads or real-window acceptance." };
        File.WriteAllText(Path.Combine(directory, "csharp-results.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Verified {records.Count} synthetic samples; results: {directory}");

        // Same tensor through separate official runtime session: record full output numeric parity.
        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL };
        using var session = new InferenceSession(Path.Combine(modelDir, "model.onnx"), options);
        var comparisons = new List<object>();
        foreach (var row in python.RootElement.GetProperty("samples").EnumerateArray())
        {
            var id = row.GetProperty("id").GetString()!;
            var bitmap = new FormatConvertedBitmap(new BitmapImage(new Uri(Path.Combine(directory, id + ".png"))), PixelFormats.Bgra32, null, 0);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4]; bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            var input = FontModelPreprocessor.ResizeNormalize(pixels, bitmap.PixelWidth, bitmap.PixelHeight);
            using var output = session.Run([NamedOnnxValue.CreateFromTensor("input", new DenseTensor<float>(input, [1, 3, 320, 320]))]);
            var logits = output.First().AsTensor<float>().ToArray();
            var reference = Floats(Path.Combine(directory, id + ".python-logits.f32"));
            var pyInput = Floats(Path.Combine(directory, id + ".python-input.f32"));
            using var sameTensorOutput = session.Run([NamedOnnxValue.CreateFromTensor("input", new DenseTensor<float>(pyInput, [1, 3, 320, 320]))]);
            var sameTensorLogits = sameTensorOutput.First().AsTensor<float>().ToArray();
            if (sameTensorLogits.Zip(reference, (a, b) => Math.Abs(a - b)).Max() > .0001f)
                throw new InvalidDataException("Same-tensor runtime output mismatch: " + id);
            comparisons.Add(new { id, logitsMaxAbs = logits.Zip(reference, (a, b) => Math.Abs(a - b)).Max(),
                logitsMeanAbs = logits.Zip(reference, (a, b) => Math.Abs(a - b)).Average(),
                sameTensorMaxAbs = sameTensorLogits.Zip(reference, (a, b) => Math.Abs(a - b)).Max() });
        }
        File.WriteAllText(Path.Combine(directory, "numeric-parity.json"), JsonSerializer.Serialize(comparisons, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static float[] Floats(string path)
    {
        var bytes = File.ReadAllBytes(path); var result = new float[bytes.Length / 4]; Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length); return result;
    }

    private static T Wait<T>(Task<T> task)
    {
        if (!task.IsCompleted)
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var frame = new System.Windows.Threading.DispatcherFrame();
            task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        return task.GetAwaiter().GetResult();
    }
}
