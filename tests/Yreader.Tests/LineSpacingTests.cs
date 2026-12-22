using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Reflection;
using System.Globalization;
using System.Windows.Documents;
using Yreader.App.Fonts;
using Yreader.App.ViewModels;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.Tests;

[Collection("Font matching desktop")]
public sealed class LineSpacingTests
{
    [Fact]
    public void Match_can_apply_character_spacing_without_touching_other_fields()
    {
        var original = new ReadingMatchStyle(new("SimSun", null, 20), 1.65, 1);
        var choice = new ReadingMatchStyle(new("Arial", null, 24, 700), 1.2, -.75);
        Assert.Equal(original with { CharacterSpacing = -.75 }, original.SelectFrom(choice, ReadingMatchFields.CharacterSpacing));
        Assert.Equal(choice, original.SelectFrom(choice, ReadingMatchFields.All));
        Assert.Equal(original, original.SelectFrom(choice, ReadingMatchFields.None));
        var intent = new FontMatchIntent(null, original.Font, 1.65, originalCharacterSpacing: 1);
        Assert.True(intent.CanApply(null, original.Font, false, 1.65, 1));
        Assert.False(intent.CanApply(null, original.Font, false, 1.65, .5));
    }

    [Theory]
    [InlineData(36.5, 18, 2, .25)]
    [InlineData(33.75, 24, 1.5, -1.5)]
    [InlineData(26, 20, 1, 6)]
    public void Horizontal_pitch_uses_the_final_size_and_reader_scale(double pitch, double size, double dpi, double expected)
    {
        Assert.True(CharacterSpacingPolicy.TryMatch(pitch, size, dpi, out var gap));
        Assert.Equal(expected, gap);
        Assert.False(CharacterSpacingPolicy.TryMatch(pitch, size, 0, out _));
        Assert.False(CharacterSpacingPolicy.TryMatch(double.NaN, size, dpi, out _));
        Assert.False(CharacterSpacingPolicy.TryMatch(95, size, dpi, out _));
    }

    [Theory]
    [InlineData(30, 20, 1, 1.5)]
    [InlineData(45, 30, 1, 1.5)] // Source application zooms to 150%.
    [InlineData(45, 20, 1, 2.25)] // Only spacing is applied.
    [InlineData(45, 20, 1.5, 1.5)]
    [InlineData(60, 20, 2, 1.5)]
    [InlineData(10, 20, 1, .5)]
    [InlineData(24, 20, 1.5, .8)]
    public void Conversion_uses_visible_pixels_final_size_and_destination_dpi(double pixels, double size, double dpi, double expected)
    {
        Assert.True(LineSpacingPolicy.TryGetMultiplier(pixels, size, dpi, out var multiplier));
        Assert.Equal(expected, multiplier, 6);
    }

    [Theory]
    [InlineData(0, 20, 1)] [InlineData(double.NaN, 20, 1)] [InlineData(30, 0, 1)]
    [InlineData(30, 20, 0)] [InlineData(9, 20, 1)] [InlineData(100, 20, 1)]
    public void Unreachable_or_invalid_values_are_rejected_without_clamping(double pixels, double size, double dpi) =>
        Assert.False(LineSpacingPolicy.TryGetMultiplier(pixels, size, dpi, out _));

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Four_complete_rows_measure_physical_spacing_on_light_and_dark_backgrounds(bool dark) => Sta(() =>
    {
        var (sample, lines, group) = Fixture([20, 50, 80, 110], dark);
        var result = LineSpacingMatcher.Estimate(sample, lines, group);
        Assert.True(result.IsReliable, result.Reason);
        Assert.Equal(30, result.PixelDistance, 1);
        Assert.Equal(3, result.IntervalCount);
        Assert.Equal(4, result.Lines.Count);
    });

    [Fact]
    public void Paragraph_breaks_and_irregular_rows_do_not_become_body_spacing() => Sta(() =>
    {
        foreach (var positions in new[] { new[] { 20, 50, 100, 130 }, new[] { 20, 50, 83, 120 }, new[] { 20, 50, 80 } })
        {
            var (sample, lines, group) = Fixture(positions);
            Assert.False(LineSpacingMatcher.Estimate(sample, lines, group).IsReliable);
        }
    });

    [Fact]
    public void Clipped_lines_and_separate_columns_are_not_combined() => Sta(() =>
    {
        var (sample, lines, group) = Fixture([0, 30, 60, 90]);
        Assert.False(LineSpacingMatcher.Estimate(sample, lines, group).IsReliable);
        (sample, lines, group) = Fixture([20, 50, 80, 110]);
        var columns = lines.Select((line, index) => index > 1 ? line with { Bounds = new(170, line.Bounds.Y, 60, 16) } : line).ToArray();
        Assert.False(LineSpacingMatcher.Estimate(sample, columns, group).IsReliable);
    });

    [Fact]
    public void No_ink_or_bad_ocr_geometry_never_reports_a_match() => Sta(() =>
    {
        var (sample, lines, group) = Fixture([20, 50, 80, 110]);
        Array.Fill(sample.Pixels, (byte)255);
        Assert.False(LineSpacingMatcher.Estimate(sample, lines, group).IsReliable);
    });

    [Theory]
    [InlineData(1)] [InlineData(1.25)] [InlineData(1.5)] [InlineData(2)]
    public void Real_wpf_line_boxes_reproduce_target_pixels(double dpi) => Sta(() =>
    {
        var layout = LineSpacingLayout.Evaluate(new FontFamily("Arial"), 20, 1.5, dpi, ["Reading sample", "Second body line", "Third body line", "Fourth body line"]);
        Assert.True(layout.IsMatch, layout.Reason);
        Assert.InRange(Math.Abs(layout.ActualPixels - 30 * dpi), 0, Math.Max(1, 30 * dpi * .05));
        foreach (var multiplier in new[] { .5, .8, 1.0 })
            foreach (var weight in new[] { 300, 400, 700, 900 })
            {
                var dense = LineSpacingLayout.Evaluate(new FontFamily("Arial"), 20, multiplier, dpi,
                    ["Reading sample", "Second body line", "Third body line", "Fourth body line"], weight);
                Assert.True(dense.IsMatch, dense.Reason);
                Assert.InRange(Math.Abs(dense.ActualPixels - 20 * multiplier * dpi), 0, 1);
            }
    });

    [Fact]
    public void Intent_expires_if_line_height_changes()
    {
        var font = new ReadingFontStyle("Arial", null, 20);
        var intent = new FontMatchIntent(null, font, 1.5);
        Assert.True(intent.CanApply(null, font, false, 1.5));
        Assert.False(intent.CanApply(null, font, false, 1.6));
        Assert.False(intent.CanApply(null, font with { Weight = 700 }, false, 1.5));
    }

    [Fact]
    public void Four_line_preview_does_not_wrap_long_source_lines_into_extra_rows() => Sta(() =>
    {
        var texts = Enumerable.Repeat("A long line of body text that must remain one source line in the preview. ", 4).ToArray();
        var document = LineSpacingLayout.CreateDocument(new FontFamily("Arial"), 24, 1.5, texts);
        var viewer = new FlowDocumentScrollViewer { Document = document, IsToolBarVisible = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        viewer.Measure(new Size(300, 200)); viewer.Arrange(new Rect(0, 0, 300, 200)); viewer.UpdateLayout();
        var origins = ((Paragraph)document.Blocks.FirstBlock).Inlines.OfType<Run>().Select(run => run.ContentStart.GetCharacterRect(LogicalDirection.Forward).Y).ToArray();
        Assert.All(origins.Zip(origins.Skip(1), (a, b) => b - a), gap => Assert.InRange(Math.Abs(gap - 36), 0, 1));
        viewer.Document = null;
    });

    internal static void VerifySpacingCommit(bool fail)
    {
        var settings = new AppSettings();
        settings.Appearance.ParagraphSpacing = 17;
        var store = new TestStore(fail);
        var workspace = new WorkspaceViewModel(null!, null!, store, null!, null!, settings);
        var previous = workspace.ReadingMatchStyle;
        var chosen = previous with { Font = new("SimSun", null, 24, 700), LineHeight = .8 };
        Assert.Equal(!fail, workspace.ApplyMatchedStyleAsync(chosen, ReadingMatchFields.LineHeight | ReadingMatchFields.Weight).GetAwaiter().GetResult());
        Assert.Equal(previous.Font with { Weight = fail ? previous.Font.Weight : 700 }, workspace.ReadingFontStyle);
        Assert.Equal(fail ? previous.LineHeight : .8, settings.Appearance.LineHeight);
        Assert.Equal(17, settings.Appearance.ParagraphSpacing);
        Assert.Equal(1, store.Saves);
        var before = workspace.ReadingMatchStyle;
        var track = chosen with { CharacterSpacing = 1.25 };
        Assert.Equal(!fail, workspace.ApplyMatchedStyleAsync(track, ReadingMatchFields.CharacterSpacing).GetAwaiter().GetResult());
        Assert.Equal(before with { CharacterSpacing = fail ? 0 : 1.25 }, workspace.ReadingMatchStyle);
        Assert.False(workspace.ApplyMatchedStyleAsync(track with { CharacterSpacing = double.NaN }, ReadingMatchFields.CharacterSpacing).GetAwaiter().GetResult());
        Assert.Equal(2, store.Saves);
    }

    internal static void VerifyControllerSpacing()
    {
        var settings = new AppSettings();
        settings.Appearance.FontFamily = "Arial";
        settings.Appearance.FontSize = 20;
        settings.Appearance.ParagraphSpacing = 17;
        var store = new TestStore(false);
        var workspace = new WorkspaceViewModel(null!, null!, store, null!, null!, settings);
        Application.Current.Resources["PageVisibilityConverter"] = new Yreader.App.Converters.PageVisibilityConverter();
        Application.Current.Resources["StatusConverter"] = new Yreader.App.Converters.StatusConverter();
        Application.Current.Resources["DateConverter"] = new Yreader.App.Converters.DateConverter();
        var host = new Yreader.App.MainWindow(workspace);
        using var controller = new FontMatchController(host);
        var card = new FontMatchWindow();
        using var cancellation = new CancellationTokenSource();
        var dpi = VisualTreeHelper.GetDpi(host).DpiScaleY;
        var (sample, lines, group) = Fixture(new[] { 20, 50, 80, 110 }.Select(value => (int)Math.Round(value * dpi)).ToArray());
        var local = new ReaderFont("SimSun", "宋体", "SimSun", true);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Set(string name, object value) => typeof(FontMatchController).GetField(name, flags)!.SetValue(controller, value);
        object? Invoke(string name) => typeof(FontMatchController).GetMethod(name, flags)!.Invoke(controller, null);
        try
        {
            Set("_card", card); Set("_sample", sample); Set("_session", cancellation);
            Set("_fonts", new ReaderFont[] { local, new("Arial", "Arial", "Arial", true) });
            Set("_intent", new FontMatchIntent(null, workspace.ReadingFontStyle, settings.Appearance.LineHeight));
            Set("_candidateDpi", dpi);
            card.ChoiceChanged += () => Invoke("RefreshChoice");
            card.SetGroups([group], group);
            card.SetCandidates([new(local, 24, 0, false)], [local]);
            card.SetSpacingEstimate(LineSpacingMatcher.Estimate(sample, lines, group));
            Invoke("RefreshChoice");
            Assert.False(card.ApplyLineHeight);
            Assert.Equal(1.65, settings.Appearance.LineHeight);
            card.SelectSpacingOnly();
            Assert.True(card.CanApply, $"spacing only: size={card.SelectedSize}, ratio={card.SelectedLineHeight}, dpi={dpi}, {card.FeedbackText}");
            Assert.Equal("仅应用行距", card.PrimaryText);
            Assert.Equal(1.5, card.SelectedLineHeight, 6);
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.Equal(1.5, settings.Appearance.LineHeight, 6);
            Assert.Equal("Arial", settings.Appearance.FontFamily);
            Assert.Equal(20, settings.Appearance.FontSize);
            settings.Appearance.ParagraphSpacing = 23;
            ((Task)Invoke("UndoAsync")!).GetAwaiter().GetResult();
            Assert.Equal(1.65, settings.Appearance.LineHeight);
            Assert.Equal(23, settings.Appearance.ParagraphSpacing);
            card.SetApplicationFields(ReadingMatchFields.All);
            Assert.True(card.CanApply, $"all fields: size={card.SelectedSize}, ratio={card.SelectedLineHeight}, dpi={dpi}, {card.FeedbackText}");
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.Equal("SimSun", settings.Appearance.FontFamily);
            Assert.Equal(24, settings.Appearance.FontSize);
            Assert.Equal(1.25, settings.Appearance.LineHeight, 6);
            Assert.Equal(23, settings.Appearance.ParagraphSpacing);
            ((Task)Invoke("UndoAsync")!).GetAwaiter().GetResult();
            Assert.Equal("Arial", settings.Appearance.FontFamily);
            Assert.Equal(20, settings.Appearance.FontSize);
            Assert.Equal(1.65, settings.Appearance.LineHeight);
            card.SetSpacingEstimate(LineSpacingEstimate.Unavailable("至少四行"));
            Assert.False(card.ApplyLineHeight);
            Assert.False(card.CanMatchLineSpacing);
            Assert.Equal(4, store.Saves);
            Invoke("RefreshChoice");
            card.SelectSpacingOnly();
            var heightInput = (TextBox)typeof(FontMatchWindow).GetField("_lineHeight", flags)!.GetValue(card)!;
            heightInput.Text = .8.ToString(CultureInfo.CurrentCulture);
            Invoke("RefreshChoice");
            Assert.True(card.CanApply, card.FeedbackText + card.SpacingText);
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.Equal(.8, settings.Appearance.LineHeight);
            Assert.Equal("Arial", settings.Appearance.FontFamily);
            Assert.Equal(20, settings.Appearance.FontSize);
            ((Task)Invoke("UndoAsync")!).GetAwaiter().GetResult();
            Assert.Equal(1.65, settings.Appearance.LineHeight);
            card.SetWeight(450);
            Assert.Equal(450, card.SelectedWeight);
            card.SetWeight(700);
            card.SetApplicationFields(ReadingMatchFields.Weight);
            Assert.True(card.CanApply, card.FeedbackText);
            Assert.Equal("仅应用粗细", card.PrimaryText);
            Assert.Equal(FontWeights.Bold, ((TextBlock)typeof(FontMatchWindow).GetField("_preview", flags)!.GetValue(card)!).FontWeight);
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.Equal(700, settings.Appearance.FontWeight);
            Assert.Equal("Arial", settings.Appearance.FontFamily);
            Assert.Equal(20, settings.Appearance.FontSize);
            Assert.Equal(1.65, settings.Appearance.LineHeight);
            ((Task)Invoke("UndoAsync")!).GetAwaiter().GetResult();
            Assert.Equal(400, settings.Appearance.FontWeight);
            Assert.Equal(23, settings.Appearance.ParagraphSpacing);
            Assert.Equal(8, store.Saves);
            var pitchInput = Assert.IsType<TextBox>(card.FindName("_characterSpacing"));
            pitchInput.Text = 1.25.ToString(CultureInfo.CurrentCulture);
            card.SetApplicationFields(ReadingMatchFields.CharacterSpacing);
            Assert.Equal("仅应用字距", card.PrimaryText);
            Assert.True(card.CanApply, card.FeedbackText);
            var beforeSpacing = workspace.ReadingMatchStyle;
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.Equal(beforeSpacing with { CharacterSpacing = 1.25 }, workspace.ReadingMatchStyle);
            ((Task)Invoke("UndoAsync")!).GetAwaiter().GetResult();
            Assert.Equal(beforeSpacing, workspace.ReadingMatchStyle);
            pitchInput.Text = "999";
            Invoke("RefreshChoice");
            Assert.False(card.CanApply);
            Assert.Contains("字距", card.FeedbackText);
            card.SelectSizeOnly();
            Assert.Equal(ReadingMatchFields.Size, card.SelectedFields);
            card.SetCharacterPitch(21.5 * dpi);
            card.SetApplicationFields(ReadingMatchFields.CharacterSpacing);
            Assert.Equal(1.5, card.SelectedCharacterSpacing, 2);
            Assert.True(card.CanApply, card.FeedbackText);
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.Equal(beforeSpacing with { CharacterSpacing = 1.5 }, workspace.ReadingMatchStyle);
            ((Task)Invoke("UndoAsync")!).GetAwaiter().GetResult();
            Assert.Equal(beforeSpacing, workspace.ReadingMatchStyle);
            RenderCardQa();
        }
        finally
        {
            controller.Dispose();
            var closed = typeof(Yreader.App.MainWindow).GetMethod("OnClosed", flags | BindingFlags.DeclaredOnly)!;
            host.Closed -= (EventHandler)closed.CreateDelegate(typeof(EventHandler), host);
            typeof(Yreader.App.MainWindow).GetField("_allowClose", flags)!.SetValue(host, true);
            host.Close();
        }
    }

    private static void RenderCardQa()
    {
        var output = Environment.GetEnvironmentVariable("YREADER_QA_OUTPUT");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        const string text = "春天的阳光落在窗前，今天适合安静阅读。";
        var card = new FontMatchWindow();
        var dpi = VisualTreeHelper.GetDpi(card).DpiScaleY;
        var sample = RenderSample(dpi);
        var lines = Enumerable.Range(0, 4).Select(index =>
        {
            var bounds = new Int32Rect((int)(12 * dpi), (int)((12 + index * 36) * dpi), (int)(380 * dpi), (int)(28 * dpi));
            return new SampleTextLine(index, text, bounds, [new(text, bounds)]);
        }).ToArray();
        var group = new FontTextGroup(text, lines[1].Bounds, lines[1].Words);
        var font = new ReaderFont("Microsoft YaHei", "微软雅黑", "Microsoft YaHei", true);
        try
        {
            card.SetGroups([group], group);
            card.SetCandidates([new(font, 20, 0, false)], [font], "Microsoft YaHei");
            card.SetSpacingEstimate(LineSpacingMatcher.Estimate(sample, lines, group));
            card.SetCharacterPitch(20 * dpi);
            card.SetSize(19.5);
            card.SetApplicationFields(ReadingMatchFields.Size | ReadingMatchFields.LineHeight | ReadingMatchFields.CharacterSpacing);
            card.ShowPreview(sample, group, new FontFamily(font.Family), 19.5, dpi);
            card.RefreshSpacingPreview(sample, new FontFamily(font.Family), 19.5, dpi, 1.65);
            Assert.Equal(.5, card.SelectedCharacterSpacing);
            card.SetReady("仅应用所选样式，字体、粗细和段距保持原值。", true, false);
            var body = (StackPanel)((Border)card.Content).Child;
            var comparison = body.Children.OfType<Expander>().Single(expander => expander.Header.ToString()!.Contains("四行"));
            comparison.IsExpanded = true;
            var surface = (FrameworkElement)card.Content;
            surface.Measure(new Size(card.Width, double.PositiveInfinity));
            surface.Arrange(new Rect(0, 0, card.Width, surface.DesiredSize.Height)); surface.UpdateLayout();
            Assert.Equal("字中心距 " + (20 * dpi).ToString("0.##", CultureInfo.CurrentCulture) + " px",
                ((TextBlock)card.FindName("PreviewMetric")).Text.Split("    ")[0]);
            var leftGuide = (System.Windows.Shapes.Line)((Canvas)card.FindName("SourceRules")).Children[0];
            var rightGuide = (System.Windows.Shapes.Line)((Canvas)card.FindName("PreviewRules")).Children[0];
            Assert.InRange(Math.Abs(leftGuide.Y1 - rightGuide.Y1), 0, .1);
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth * dpi), (int)Math.Ceiling(surface.ActualHeight * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var version = typeof(FontMatchWindow).Assembly.GetName().Version!.ToString(3);
            using var stream = File.Create(Path.Combine(output, $"match-{version}-spacing-card.png")); encoder.Save(stream);
        }
        finally { card.Close(); }
    }

    [Theory]
    [InlineData(1)] [InlineData(1.5)]
    public void System_ocr_retains_complete_lines_and_measures_application_zoom(double zoom) => Sta(() =>
    {
        var sample = RenderSample(zoom);
        var groups = sample.RecognizeAsync(CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(sample.Lines.Count >= 4, $"OCR returned {sample.Lines.Count} lines.");
        Assert.Contains(sample.Lines, line => line.Text.Contains('，'));
        var group = groups.OrderBy(item => item.Bounds.Y).Skip(1).First();
        var spacing = LineSpacingMatcher.Estimate(sample, sample.Lines, group);
        Assert.True(spacing.IsReliable, spacing.Reason);
        Assert.InRange(Math.Abs(spacing.PixelDistance - 36 * zoom), 0, 1);
        var output = Environment.GetEnvironmentVariable("YREADER_QA_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, $"ocr-zoom-{zoom.ToString(CultureInfo.InvariantCulture)}.json"),
                System.Text.Json.JsonSerializer.Serialize(new { zoom, expectedPixels = 36 * zoom, measuredPixels = spacing.PixelDistance,
                    lineCount = sample.Lines.Count, intervalCount = spacing.IntervalCount, deviation = spacing.RelativeDeviation }));
        }
    });

    internal static FontSample RenderSample(double zoom)
    {
        const string text = "春天的阳光落在窗前，今天适合安静阅读。";
        var width = (int)(600 * zoom); var height = (int)(180 * zoom);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            for (var row = 0; row < 4; row++)
                drawing.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei"), 20 * zoom, Brushes.Black, 1), new Point(12 * zoom, (12 + row * 36) * zoom));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze();
        var pixels = new byte[width * height * 4]; bitmap.CopyPixels(pixels, width * 4, 0);
        return new FontSample { Width = width, Height = height, Image = bitmap, Pixels = pixels, ScreenBounds = new(0, 0, width, height), Pointer = new(40, 60) };
    }

    internal static (FontSample Sample, SampleTextLine[] Lines, FontTextGroup Group) Fixture(int[] tops, bool dark = false)
    {
        const int width = 240;
        var height = tops.Max() + 38;
        var pixels = Enumerable.Repeat(dark ? (byte)20 : (byte)245, width * height * 4).ToArray();
        var lines = tops.Select((top, index) => new SampleTextLine(index, "正文示例，Sample 123。", new(10, top, 110, 16), [new("正文示例", new(10, top, 110, 16))])).ToArray();
        foreach (var line in lines)
            for (var y = line.Bounds.Y + 2; y < line.Bounds.Y + 14; y++)
                for (var x = 12; x < 118; x++)
                {
                    if (x % 12 > 8) continue;
                    var offset = (y * width + x) * 4;
                    pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = dark ? (byte)230 : (byte)25;
                    pixels[offset + 3] = 255;
                }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        image.Freeze();
        var sample = new FontSample { Width = width, Height = height, Pixels = pixels, Image = image, ScreenBounds = new(0, 0, width, height), Pointer = new(40, tops[1] + 8) };
        var selected = lines[1];
        return (sample, lines, new(selected.Text, selected.Bounds, selected.Words));
    }

    internal static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class TestStore(bool fail) : ISettingsStore
    {
        public int Saves { get; private set; }
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AppSettings());
        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Saves++;
            if (fail) throw new IOException("fixture write failure");
            return Task.CompletedTask;
        }
    }
}
