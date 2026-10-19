using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yreader.App.Fonts;

namespace Yreader.Tests;

[Collection("Font matching desktop")]
public sealed class FontModelTests
{
    [Fact]
    public void Preprocessing_keeps_rgb_channels_white_padding_and_nchw_order()
    {
        byte[] bgra = [0, 0, 255, 255, 0, 255, 0, 255];
        var input = FontModelPreprocessor.ResizeNormalize(bgra, 2, 1);
        Assert.Equal(3 * 320 * 320, input.Length);
        Assert.InRange(input[0], 2.24f, 2.26f); // White top padding.
        Assert.InRange(input[80 * 320], 2.24f, 2.26f); // Red first pixel.
        Assert.InRange(input[320 * 320 + 80 * 320], -2.04f, -2.03f); // Green channel zero.
        Assert.InRange(input[2 * 320 * 320 + 80 * 320], -1.81f, -1.80f); // Blue channel zero.
        Assert.InRange(input[320 * 320 + 80 * 320 + 319], 2.42f, 2.44f);
    }

    [Fact]
    public void CutMax_uses_top_left_slice_and_rejects_degenerate_dimensions()
    {
        var pixels = Enumerable.Repeat((byte)255, 1025 * 8 * 4).ToArray();
        for (var y = 0; y < 8; y++) for (var c = 0; c < 3; c++) pixels[(y * 1025 + 1024) * 4 + c] = 0;
        var input = FontModelPreprocessor.ResizeNormalize(pixels, 1025, 8);
        Assert.True(input.Min() > 2);
        Assert.Throws<InvalidDataException>(() => FontModelPreprocessor.ResizeNormalize([0], 0, 0));
    }

    [Fact]
    public void Valid_crop_excludes_symbol_pixels_between_retained_words() => Sta(() =>
    {
        var pixels = Enumerable.Repeat((byte)255, 12 * 4 * 4).ToArray();
        for (var y = 0; y < 4; y++) for (var x = 5; x < 7; x++)
            for (var c = 0; c < 3; c++) pixels[(y * 12 + x) * 4 + c] = 0;
        pixels[0] = pixels[1] = pixels[2] = 0; // Tight OCR corner touches a retained glyph.
        var image = BitmapSource.Create(12, 4, 96, 96, PixelFormats.Bgra32, null, pixels, 48); image.Freeze();
        var sample = new FontSample { Width = 12, Height = 4, Pixels = pixels, Image = image, ScreenBounds = new(0, 0, 12, 4), Pointer = new(0, 0) };
        var group = new FontTextGroup("AB", new(0, 0, 12, 4), [new("A", new(0, 0, 4, 4)), new("B", new(8, 0, 4, 4))]);
        var clean = FontModelPreprocessor.ValidPixels(sample, group, out var width, out var height);
        Assert.Equal(12, width); Assert.Equal(4, height);
        Assert.Equal((byte)0, clean[0]); // Retain real letter pixels.
        Assert.All(clean.Skip(4), b => Assert.Equal((byte)255, b)); // Excluded symbol area uses white background.
    });

    [Fact]
    public void Missing_identity_and_variable_font_file_are_preserved_separately_from_local_family()
    {
        var identity = new ModelFontIdentity("NotoSansSC[wght]", "NotoSansSC[wght].ttf", "Noto Sans SC", "regular", "official-tsv");
        var missing = FontCandidateProvider.MapIdentity(identity, [new("SimSun", "宋体", "SimSun", true)]);
        Assert.Equal("NotoSansSC[wght]", missing.Name); Assert.False(missing.Available); Assert.False(missing.CanDownload);
        var available = FontCandidateProvider.MapIdentity(identity, [new("noto", "Noto Sans SC", "Noto Sans SC", true)]);
        Assert.True(available.Available); Assert.Equal(missing.Id, available.Id);
        Assert.NotEqual("noto", available.Id);
        Assert.False(FontCandidateProvider.MapIdentity(identity with { Family = "" }, [available]).Available);
    }

    [Theory]
    [InlineData("Arial")]
    [InlineData("Uninstalled known original")]
    public void Source_evidence_skips_model_even_for_uninstalled_source(string source) => Sta(() =>
    {
        var model = new FixtureClassifier((_, _, _) => throw new InvalidOperationException("must not run"));
        var (sample, group) = Fixture();
        var result = new FontCandidateProvider(model).AnalyzeAsync(sample, group, Fonts, source, "Arial", 18, 1, CancellationToken.None).GetAwaiter().GetResult();
        Assert.Equal(0, model.Calls); Assert.Null(result.Model); Assert.True(result.Candidates[0].ReportedBySource);
        Assert.Equal(source, result.Candidates[0].Font.Family);
    });

    [Theory]
    [InlineData("missing")]
    [InlineData("damaged")]
    [InlineData("inference-error")]
    public void Model_failures_keep_original_local_matching_available(string failure) => Sta(() =>
    {
        var (sample, group) = Fixture();
        var directory = Path.Combine(Path.GetTempPath(), "model-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        if (failure == "damaged") File.WriteAllText(Path.Combine(directory, "model.onnx"), "not an onnx model");
        using var real = new FontModelClassifier(directory);
        IFontClassifier classifier = failure == "inference-error" ? new FixtureClassifier((_, _, _) => throw new InvalidDataException("invalid output")) : real;
        var result = new FontCandidateProvider(classifier).AnalyzeAsync(sample, group, Fonts, null, "Arial", 18, 1, CancellationToken.None).GetAwaiter().GetResult();
        Assert.Null(result.Model); Assert.Contains("回退", result.Notice!); Assert.NotEmpty(result.Candidates);
        Assert.All(result.Candidates, candidate => Assert.Null(candidate.ModelPrediction));
    });

    [Fact]
    public void Cancelled_model_results_are_discarded_even_if_classifier_ignores_cancellation() => Sta(() =>
    {
        var (sample, group) = Fixture();
        using var cancellation = new CancellationTokenSource();
        var pending = new TaskCompletionSource<FontModelResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var classifier = new FixtureClassifier((_, _, _) => pending.Task);
        var task = new FontCandidateProvider(classifier).AnalyzeAsync(sample, group, Fonts, null, "Arial", 18, 1, cancellation.Token);
        cancellation.Cancel(); pending.SetResult(Prediction("Stale font"));
        Assert.ThrowsAny<OperationCanceledException>(() => task.GetAwaiter().GetResult());
    });

    [Fact]
    public void Real_cpu_session_loads_once_ranks_model_classes_and_can_be_cancelled() => Sta(() =>
    {
        var (sample, group) = Fixture();
        using var classifier = new FontModelClassifier(Path.Combine(AppContext.BaseDirectory, "Models", "font-classify"));
        var first = classifier.ClassifyAsync(sample, group, CancellationToken.None).GetAwaiter().GetResult();
        var second = classifier.ClassifyAsync(sample, group, CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(first.LoadMs > 0); Assert.Equal(0, second.LoadMs); Assert.Equal(2, classifier.InferenceCount);
        Assert.Equal(3, first.Predictions.Count);
        Assert.Equal(first.Predictions.Select(p => p.Identity.ClassName), second.Predictions.Select(p => p.Identity.ClassName));
        Assert.All(first.Predictions, p => Assert.EndsWith(".ttf", p.Identity.FileName));
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => classifier.ClassifyAsync(sample, group, cancelled.Token).GetAwaiter().GetResult());
        Assert.Equal(2, classifier.InferenceCount);
    });

    internal static ReaderFont[] Fonts => [new("Arial", "Arial", "Arial", true), new("SimSun", "宋体", "SimSun", true)];
    internal static FontModelResult Prediction(string name) => new([new(new(name, name + ".ttf", name, "regular", "fixture"), 1)], 0, 0);
    internal static (FontSample, FontTextGroup) Fixture()
    {
        const string text = "Example";
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, 160, 48));
            drawing.DrawText(new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Arial"), 24, Brushes.Black, 1), new Point(8, 6));
        }
        var bitmap = new RenderTargetBitmap(160, 48, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Freeze();
        var pixels = new byte[160 * 48 * 4]; bitmap.CopyPixels(pixels, 640, 0);
        return (new() { Width = 160, Height = 48, Pixels = pixels, Image = bitmap, ScreenBounds = new(0, 0, 160, 48), Pointer = new(20, 20) },
            new(text, new(0, 0, 160, 48), [new(text, new(0, 0, 160, 48))]));
    }

    private static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal sealed class FixtureClassifier(Func<FontSample, FontTextGroup, CancellationToken, Task<FontModelResult>> handler) : IFontClassifier
    {
        public int Calls { get; private set; }
        public Task<FontModelResult> ClassifyAsync(FontSample sample, FontTextGroup group, CancellationToken token)
        { Calls++; return handler(sample, group, token); }
    }
}
