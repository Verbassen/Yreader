using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yreader.App.Fonts;
using Yreader.App.ViewModels;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.Tests;

[CollectionDefinition("Font matching desktop", DisableParallelization = true)]
public sealed class FontMatchingCollection;

[Collection("Font matching desktop")]
public sealed class FontMatchTests
{
    [Theory]
    [InlineData(24, 30, 32, 1, 25.6)]
    [InlineData(24, 30, 32, 1.5, 17.07)]
    [InlineData(12, 24, 32, 2, 8)]
    public void Size_estimate_uses_candidate_ink_height_and_reader_monitor(double source, double reference, double size, double dpi, double expected) =>
        Assert.Equal(expected, FontMatchPolicy.EstimateSize(source, reference, size, dpi));

    [Theory]
    [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(0)] [InlineData(5.9)] [InlineData(96.1)]
    public void Invalid_or_out_of_range_sizes_are_not_silently_reported_as_matches(double size) => Assert.False(FontMatchPolicy.IsSupportedSize(size));

    [Fact]
    public void Flip_same_book_keeps_intent_but_cancel_boss_changed_book_or_style_rejects_it()
    {
        var book = Guid.NewGuid();
        var style = new ReadingFontStyle("SimSun", null, 18);
        var intent = new FontMatchIntent(book, style);
        Assert.True(intent.CanApply(book, style, false));
        Assert.False(intent.CanApply(Guid.NewGuid(), style, false));
        Assert.False(intent.CanApply(book, style with { Size = 19 }, false));
        Assert.False(intent.CanApply(book, style, true));
        intent.Cancel();
        Assert.False(intent.CanApply(book, style, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_matching_keeps_initial_hidden_state_and_rejects_later_state_change(bool hidden)
    {
        var book = Guid.NewGuid();
        var style = new ReadingFontStyle("SimSun", null, 18);
        var intent = new FontMatchIntent(book, style, 1.5, hidden);
        Assert.True(intent.CanApply(book, style, hidden, 1.5));
        Assert.False(intent.CanApply(book, style, !hidden, 1.5));
        Assert.False(intent.CanApply(Guid.NewGuid(), style, hidden, 1.5));
        Assert.False(intent.CanApply(book, style with { Size = 20 }, hidden, 1.5));
        Assert.False(intent.CanApply(book, style, hidden, 2));
        intent.Cancel();
        Assert.False(intent.CanApply(book, style, hidden, 1.5));
    }

    [Fact]
    public void New_shortcut_does_not_reuse_retired_minimal_mode_value()
    {
        Assert.Equal(3, (int)HotkeyAction.MatchFont);
        Assert.False(Enum.IsDefined((HotkeyAction)2));
        Assert.Equal("Ctrl + Alt + F", Yreader.App.Windows.HotkeyText.Format(HotkeyBinding.MatchFontDefault));
    }

    [Theory]
    [InlineData("宋体", "SimSun")]
    [InlineData("微软雅黑 UI", "Microsoft YaHei UI")]
    [InlineData("思源宋体", "Source Han Serif SC")]
    public void Localized_font_names_resolve_to_same_identity(string left, string right) => Assert.True(ReaderFontCatalog.MatchesName(left, right));

    [Fact]
    public void Glyph_coverage_does_not_claim_a_latin_font_can_display_chinese() => Sta(() =>
    {
        Assert.True(ReaderFontCatalog.Covers(new FontFamily("Arial"), "Sample 123"));
        Assert.False(ReaderFontCatalog.Covers(new FontFamily("Arial"), "中文正文"));
    });

    [Fact]
    public void Unknown_source_font_is_preserved_as_missing_instead_of_becoming_local_candidate()
    {
        ReaderFont[] fonts = [new("Arial", "Arial", "Arial", true), new("serif", "思源宋体", "Source Han Serif SC", false, "serif")];
        var missing = ReaderFontCatalog.ReportedFont(fonts, "Fixture Not Installed Font");
        Assert.Equal("Fixture Not Installed Font", missing.Family);
        Assert.False(missing.Available);
        Assert.False(missing.CanDownload);
        Assert.Contains("暂无法自动获取", missing.Availability);
        Assert.Same(fonts[1], ReaderFontCatalog.ReportedFont(fonts, "思源宋体"));
        Assert.True(fonts[1].CanDownload);
    }

    [Fact]
    public void Chinese_fallback_uses_real_glyphs_and_identifies_each_missing_character() => Sta(() =>
    {
        var report = FontFallback.Inspect(new FontFamily("Arial"), "Sample 中文正文测试内容");
        Assert.True(report.MostlyChinese);
        Assert.False(report.HasUnresolved);
        Assert.Equal(8, report.ChineseFallbackCount);
        Assert.Contains(report.Characters, c => c.Text == "中" && !c.Unresolved && c.Font.Length > 0);
        Assert.Contains("U+4E2D", report.Details);
        Assert.Contains("中文将使用备用字体", report.Summary);
        Assert.Empty(FontFallback.Inspect(new FontFamily("SimSun"), "中文正文").Characters);
    });

    [Fact]
    public void Small_fallback_and_unknown_glyph_are_not_reported_as_successful_whole_font_coverage() => Sta(() =>
    {
        var minor = FontFallback.Inspect(new FontFamily("Arial"), "Regular English text 中");
        Assert.False(minor.MostlyChinese);
        Assert.False(minor.HasUnresolved);
        Assert.Single(minor.Characters);
        var unsupported = FontFallback.Inspect(new FontFamily("Arial"), char.ConvertFromUtf32(0x10fffd));
        Assert.True(unsupported.HasUnresolved);
        Assert.Contains("仍无可用字形", unsupported.Details);
        // Combining sequences remain one text element, not separate missing accent/control warnings.
        Assert.Empty(FontFallback.Inspect(new FontFamily("Arial"), "cafe\u0301 A\u200dB").Characters);
    });

    [Fact]
    public void Missing_or_invalid_font_family_does_not_pass_loading_validation() => Sta(() =>
        Assert.Throws<InvalidOperationException>(() => FontFallback.Inspect(new FontFamily("Yreader nonexistent fixture 984351"), "正文")));

    [Theory]
    [InlineData("——第三章：新的开始。", "第三章新的开始")]
    [InlineData("一、二、十、口-。123😀", "一二十口")]
    [InlineData("cafe\u0301,Hello!", "cafe\u0301Hello")]
    [InlineData("123-。😀", "")]
    [InlineData("𠮷・あ・한", "𠮷あ한")]
    public void Sample_text_keeps_letters_and_graphemes_only(string source, string expected) =>
        Assert.Equal(expected, FontSampleText.LettersOnly(source));

    [Fact]
    public void Sample_filter_excludes_symbol_pixels_and_preserves_simple_chinese_characters() => Sta(() =>
    {
        // Use controlled, individually boxed glyphs as OCR would provide them.
        var sample = CreateSample("一二十口 -。", "Microsoft YaHei", 24);
        var symbols = new SampleWord("-。", new(0, 0, sample.Width, sample.Height));
        Assert.Empty(FontSampleText.FilterWord(sample, symbols));
        var chinese = new SampleWord("一二十口", new(0, 0, 60, sample.Height));
        Assert.Same(chinese, FontSampleText.FilterWord(sample, chinese).Single());
        var latin = CreateSample("Hello,", "Microsoft YaHei", 32);
        var filtered = FontSampleText.FilterWord(latin, new("Hello,", new(10, 10, latin.Width - 20, latin.Height - 20)));
        Assert.Equal("Hello", string.Concat(filtered.Select(w => w.Text)));
        Assert.True(filtered.Sum(w => w.Bounds.Width) < latin.Width - 20);
    });

    [Theory]
    [InlineData("正文。", "正文")]
    [InlineData("第三章：新的开始。", "第三章新的开始")]
    [InlineData("office!", "office")]
    public void Mixed_ocr_boxes_split_at_text_symbol_boundaries(string source, string expected) => Sta(() =>
    {
        var sample = CreateSample(source, "Microsoft YaHei", 32);
        var words = FontSampleText.FilterWord(sample, new(source, new(10, 10, sample.Width - 20, sample.Height - 20)));
        Assert.Equal(expected, string.Concat(words.Select(word => word.Text)));
        Assert.All(words, word => Assert.True(word.Bounds.Width > 0 && word.Bounds.Height > 0));
    });

    [Fact]
    public void Touching_decoration_is_omitted_when_it_cannot_be_separated_from_text_safely() => Sta(() =>
    {
        var sample = CreateSample("——第三章", "Microsoft YaHei", 32);
        Assert.Empty(FontSampleText.FilterWord(sample, new("——第三章", new(10, 10, sample.Width - 20, sample.Height - 20))));
    });

    [Fact]
    public void Actual_raster_matching_keeps_correct_font_candidate_and_visual_size() => Sta(() =>
    {
        var sample = CreateSample("春天的阳光落在窗前", "SimSun", 24);
        var group = new FontTextGroup("春天的阳光落在窗前", new(0, 0, sample.Width, sample.Height), [new("春天的阳光落在窗前", new(0, 0, sample.Width, sample.Height))]);
        ReaderFont[] fonts = [new("SimSun", "宋体", "SimSun", true), new("KaiTi", "楷体", "KaiTi", true), new("Microsoft YaHei", "微软雅黑", "Microsoft YaHei", true)];
        var result = FontVisualMatcher.MatchAsync(sample, group, fonts, null, "KaiTi", 1.5, CancellationToken.None).GetAwaiter().GetResult();
        Assert.NotEmpty(result);
        Assert.Equal("SimSun", result[0].Font.Family);
        Assert.InRange(result[0].Size, 15, 17);
        Assert.False(result[0].ReportedBySource);
    });

    [Fact]
    public void Explicit_reselection_targets_crop_center_instead_of_old_button_position() => Sta(() =>
    {
        var sample = CreateSample("春天的阳光落在窗前", "SimSun", 24);
        var crop = sample.Crop(new(20, 5, 100, 24));
        Assert.Equal(new System.Drawing.Rectangle(20, 5, 100, 24), crop.ScreenBounds);
        Assert.Equal(new System.Drawing.Point(70, 17), crop.Pointer);
        Assert.Equal(sample.Pixels[(5 * sample.Width + 20) * 4], crop.Pixels[0]);
    });

    [Fact]
    public void Missing_download_never_silently_uses_system_fallback() => Sta(() =>
    {
        var catalog = new ReaderFontCatalog(Path.Combine(Path.GetTempPath(), "yreader-missing-" + Guid.NewGuid().ToString("N")));
        Assert.Throws<InvalidOperationException>(() => catalog.Resolve(new ReaderFont("source-han-serif-sc", "思源宋体", "Source Han Serif SC", false, "source-han-serif-sc")));
    });

    [Fact]
    public async Task Default_catalog_initializes_download_definitions_before_first_use()
    {
        var choices = await ReaderFontCatalog.Current.GetChoicesAsync();
        Assert.NotEmpty(choices);
        Assert.Contains(choices, choice => ReaderFontCatalog.MatchesName(choice.Family, "SimSun"));
    }

    [Theory]
    [InlineData("license")] [InlineData("family")] [InlineData("truncated")] [InlineData("oversize")]
    public void Failed_font_download_is_not_published_as_available(string failure) => Sta(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "yreader-font-reject-" + Guid.NewGuid().ToString("N"));
        var bytes = File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"));
        var definition = new FontDownload("fixture", "fixture", failure == "family" ? "SimSun" : "Arial", "source-han-sans", "fixture.ttf");
        var catalog = new ReaderFontCatalog(root, [definition], () => new HttpClient(new MemoryHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("LICENSE.txt", StringComparison.Ordinal))
                return new(HttpStatusCode.OK) { Content = new StringContent(failure == "license" ? "not a license" : "SIL OPEN FONT LICENSE Version 1.1") };
            var content = new ByteArrayContent(bytes);
            if (failure == "truncated") content.Headers.ContentLength = bytes.Length + 100;
            if (failure == "oversize") content.Headers.ContentLength = 65 * 1024 * 1024;
            return new(HttpStatusCode.OK) { Content = content };
        })));
        Assert.ThrowsAny<Exception>(() => catalog.DownloadAsync(new("fixture", "fixture", definition.Family, false, "fixture"),
            new Progress<double>(), CancellationToken.None).GetAwaiter().GetResult());
        Assert.False(catalog.IsAssetAvailable("fixture"));
        Assert.False(File.Exists(Path.Combine(root, "Fonts", "fixture", "fixture.ttf")));
    });

    [Fact]
    public void Incremental_coverage_detects_missing_characters_after_first_batch() => Sta(() =>
    {
        using var coverage = new ChapterFontCoverage();
        var chapter = new BookChapter("late", "test", 0,
            [new(StyledBlockKind.Paragraph, [new(new string('a', 1100) + "中文")])]);
        Assert.False(coverage.CheckAsync(chapter, new("Arial", null, 18)).GetAwaiter().GetResult());
        Assert.True(coverage.CheckAsync(chapter, new("SimSun", null, 18)).GetAwaiter().GetResult());
    });

    [Fact]
    public void Download_validates_font_persists_license_and_reuses_resource_without_network() => Sta(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "yreader-font-" + Guid.NewGuid().ToString("N"));
        var bytes = File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"));
        var calls = 0;
        var definition = new FontDownload("fixture", "Arial fixture", "Arial", "source-han-sans", "fixture.ttf");
        var catalog = new ReaderFontCatalog(root, [definition], () => new HttpClient(new MemoryHandler(request =>
        {
            calls++;
            return request.RequestUri!.AbsolutePath.EndsWith("LICENSE.txt", StringComparison.Ordinal)
                ? new(HttpStatusCode.OK) { Content = new StringContent("SIL OPEN FONT LICENSE Version 1.1 — test fixture") }
                : new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        })));
        var choice = new ReaderFont("fixture", "Arial fixture", "Arial", false, "fixture");
        try
        {
            var loaded = catalog.DownloadAsync(choice, new Progress<double>(), CancellationToken.None).GetAwaiter().GetResult();
            Assert.True(loaded.Available);
            Assert.True(catalog.IsAssetAvailable("fixture"));
            Assert.True(ReaderFontCatalog.Covers(catalog.Resolve(loaded), "Example"));
            var privateCoverage = FontFallback.Inspect(catalog.Resolve(loaded), "Example 中文");
            Assert.False(privateCoverage.HasUnresolved);
            Assert.Equal(2, privateCoverage.Characters.Count);
            Assert.DoesNotContain(privateCoverage.Characters, item => item.Text == "E");
            catalog.DownloadAsync(choice, new Progress<double>(), CancellationToken.None).GetAwaiter().GetResult();
            Assert.Equal(2, calls);
            var nextRun = new ReaderFontCatalog(root, [definition]);
            Assert.True(nextRun.IsAssetAvailable("fixture"));
            File.WriteAllText(Path.Combine(root, "Fonts", "fixture", "font.json"), "{\"Sha256\":\"00\",\"Length\":0}");
            Assert.False(new ReaderFontCatalog(root, [definition]).IsAssetAvailable("fixture"));
        }
        finally
        {
            // Single explicit paths only. Empty temporary directories are intentionally retained.
            File.Delete(Path.Combine(root, "Fonts", "fixture", "fixture.ttf"));
            File.Delete(Path.Combine(root, "Fonts", "fixture", "font.json"));
            File.Delete(Path.Combine(root, "Fonts", "fixture", "LICENSE.txt"));
        }
    });

    internal static void VerifyFontCommitRollback()
    {
        var settings = new AppSettings();
        settings.Appearance.ParagraphSpacing = 17;
        var workspace = new WorkspaceViewModel(null!, null!, new FailingStore(), null!, null!, settings);
        var old = workspace.ReadingFontStyle;
        var refreshes = 0;
        workspace.ApplyReaderAppearance = () => refreshes++;
        Assert.False(workspace.ApplyMatchedFontAsync(new("SimSun", null, 15.5)).GetAwaiter().GetResult());
        Assert.Equal(old, workspace.ReadingFontStyle);
        Assert.Equal(17, settings.Appearance.ParagraphSpacing);
        Assert.Equal(2, refreshes);
    }

    internal static void VerifyFontCommitPreservesBook()
    {
        var chapter = new BookChapter("one", "第一章", 0, [new(StyledBlockKind.Paragraph, [new("正文")])]);
        var document = new BookDocument("测试", BookFormat.Txt, [chapter], 2);
        var store = new MemoryStore();
        var workspace = new WorkspaceViewModel(null!, null!, store, null!, null!, new AppSettings()) { CurrentChapter = chapter, CurrentDocument = document };
        Assert.True(workspace.ApplyMatchedFontAsync(new("SimSun", null, 9.5)).GetAwaiter().GetResult());
        Assert.Same(chapter, workspace.CurrentChapter);
        Assert.Same(document, workspace.CurrentDocument);
        Assert.Equal(9.5, store.Saved?.Size);
        Assert.Equal(1, store.Saves);
    }

    internal static void VerifyWpfCaptureVisibilityAndGeometry()
    {
        var window = new Window { Width = 320, Height = 140, Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
            AllowsTransparency = true, Background = Brushes.Transparent,
            Content = new TextBlock { Text = "正文不能压缩成残影", FontSize = 28 } };
        try
        {
            window.Show();
            window.UpdateLayout();
            var handle = new WindowInteropHelper(window).Handle;
            SetWindowPos(handle, IntPtr.Zero, -20000, -20000, 0, 0, 0x0015);
            window.UpdateLayout();
            var original = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
            Assert.True(window.IsVisible, "The WPF fixture must be visible before capture.");
            Assert.True(IsWindowVisible(handle), "The native fixture must be visible before capture.");
            using (var visibility = new FontCaptureVisibility(window, new(-20100, -20100, 1000, 1000), () => true))
            {
                Assert.True(visibility.WasHidden, "An exposed fixture must be hidden for capture.");
                Assert.False(window.IsVisible); // Native-only hiding leaves WPF rendering a visible layered window.
                Assert.False(IsWindowVisible(handle));
            }
            window.UpdateLayout();
            Assert.True(window.IsVisible, "Capture disposal must restore WPF visibility.");
            Assert.True(IsWindowVisible(handle), "Capture disposal must restore native visibility.");
            Assert.Equal(original, new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight));
            using (var interrupted = new FontCaptureVisibility(window, new(-20100, -20100, 1000, 1000), () => false))
                Assert.True(interrupted.WasHidden, "The restored fixture must remain exposed for a second capture.");
            Assert.False(window.IsVisible); // A boss/exit transition must not be undone by disposal.
            Assert.False(IsWindowVisible(handle));
        }
        finally { window.Close(); }
    }

    internal static void VerifyNativeCaptureVisibility()
    {
        // Own offscreen HWND only: never read desktop pixels, send input, or touch the user's reader instance.
        var window = new Window { Width = 100, Height = 80, Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(handle, IntPtr.Zero, -20000, -20000, 100, 80, 0x0014);
        var area = new System.Drawing.Rectangle(-20100, -20100, 1000, 1000);
        var foreground = GetForegroundWindow();
        try
        {
            using (var hidden = new FontCaptureVisibility(window, area, () => true)) Assert.False(hidden.WasHidden);
            Assert.False(IsWindowVisible(handle));

            ShowWindow(handle, 8);
            Assert.True(IsWindowVisible(handle));
            using (var visible = new FontCaptureVisibility(window, area, () => true))
            {
                Assert.True(visible.WasHidden);
                Assert.False(IsWindowVisible(handle));
            }
            Assert.True(IsWindowVisible(handle));
            Assert.Equal(foreground, GetForegroundWindow());

            ShowWindow(handle, 7); // SW_SHOWMINNOACTIVE.
            Assert.True(IsIconic(handle));
            using (var minimized = new FontCaptureVisibility(window, area, () => true)) Assert.False(minimized.WasHidden);
            Assert.True(IsIconic(handle));
            Assert.Equal(foreground, GetForegroundWindow());

            ShowWindow(handle, 4);
            Assert.False(IsIconic(handle));
            using (var interrupted = new FontCaptureVisibility(window, area, () => true))
            {
                Assert.True(interrupted.WasHidden);
                ShowWindow(handle, 7); // Minimized while the asynchronous native text lookup is pending.
            }
            Assert.True(IsIconic(handle));

            ShowWindow(handle, 4);
            using (var cancelled = new FontCaptureVisibility(window, area, () => false)) Assert.True(cancelled.WasHidden);
            Assert.False(IsWindowVisible(handle)); // Boss / close must win over restoring a capture.
        }
        finally { window.Close(); }
    }

    internal static void VerifyFontCardDragHandle()
    {
        var card = new FontMatchWindow();
        try
        {
            var body = (StackPanel)((Border)card.Content).Child;
            var header = body.Children.OfType<DockPanel>().Single();
            var title = header.Children.OfType<TextBlock>().Single();
            Assert.Equal(Cursors.Arrow, header.Cursor);
            var completed = 0;
            card.DragCompleted += () => completed++;
            Assert.Null(card.Owner);
            Assert.False(card.ShowActivated);
            Assert.False(card.HasUserPosition);
            title.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseDownEvent });
            // Released-button race is harmless; the real header route still reserves the user's chosen position.
            Assert.True(card.HasUserPosition);
            Assert.Equal(1, completed);
            card.SetBusy("重新分析");
            card.SetDownloading(.5);
            card.FinishDownloading();
            Assert.True(card.HasUserPosition);
        }
        finally { card.Close(); }
    }

    internal static void VerifyFontSearch()
    {
        var card = new FontMatchWindow { Left = -20000, Top = -20000 };
        var original = new ReaderFont("SimSun", "宋体", "SimSun", true);
        var local = new ReaderFont("Microsoft YaHei", "微软雅黑", "Microsoft YaHei", true);
        var sans = new ReaderFont("sans", "思源黑体", "Source Han Sans SC", false, "sans");
        var serif = new ReaderFont("serif", "思源宋体", "Source Han Serif SC", false, "serif");
        var reported = new ReaderFont("reported", "示例字体", "Fixture Original", false);
        var changes = 0;
        var applies = 0;
        try
        {
            card.SetCandidates([new(original, 22, 0, false), new(reported, 22, 0, true)],
                [original, local, sans, serif], reported.Family);
            card.SetReady("请对照", true, false);
            card.ChoiceChanged += () => changes++;
            card.ApplyRequested += () => applies++;
            card.Show();
            Pump();
            var picker = Assert.IsType<FontChoicePicker>(card.FindName("_fonts"));
            var search = Assert.IsType<TextBox>(picker.FindName("Search"));
            var results = Assert.IsType<ListBox>(picker.FindName("Results"));
            IEnumerable<ReaderFont> Matches() => results.Items.Cast<FontChoice>().Select(item => item.Font);
            void Press(Key key)
            {
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search)!, 0, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                search.RaiseEvent(args);
                Pump();
                Assert.True(args.Handled);
            }

            picker.Open();
            Pump();
            Assert.True(picker.IsOpen);
            Assert.Equal(new[] { original, reported, local, sans, serif }, Matches());
            search.Text = " 微 软 ";
            Assert.Equal(local, Assert.Single(Matches()));
            search.Text = "oSoFt YaH";
            Assert.Equal(local, Assert.Single(Matches()));
            search.Text = "fixture";
            Assert.Equal(reported, Assert.Single(Matches()));
            search.Text = "不匹配的名称";
            Assert.Empty(Matches());
            Assert.Contains("未找到", Assert.IsType<TextBlock>(picker.FindName("Hint")).Text);
            Press(Key.Enter);
            Assert.True(picker.IsOpen);
            Assert.IsType<Button>(picker.FindName("Clear")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(search.Text);
            Assert.Equal(new[] { original, reported, local, sans, serif }, Matches());

            search.Text = "sourceHAN";
            Assert.Equal(new[] { sans, serif }, Matches());
            Press(Key.Down);
            Assert.Equal(serif, Assert.IsType<FontChoice>(results.SelectedItem).Font);
            Press(Key.Up);
            Assert.Equal(sans, Assert.IsType<FontChoice>(results.SelectedItem).Font);
            Press(Key.Escape);
            Assert.False(picker.IsOpen);
            Assert.True(card.IsVisible);
            Assert.Equal(original, card.SelectedFont);
            Assert.Equal(0, changes);
            Assert.Equal(0, applies);

            picker.Open();
            Pump();
            search.Text = "思源黑";
            Press(Key.Enter);
            Assert.False(picker.IsOpen);
            Assert.Equal(sans, card.SelectedFont);
            Assert.Equal(1, changes);
            Assert.Equal(0, applies);
            Assert.Equal(reported.Family, card.ReportedFamily);
            card.ReplaceDownloadedFont(sans with { Available = true });
            picker.Open();
            Pump();
            search.Text = "hanSans";
            Assert.True(Assert.Single(Matches()).Available);

            // A stale Popup.Closed from the previous selection must not clear the new result list.
            picker.Dismiss();
            card.SetCandidates([new(local, 18, 0, false)], [original, local]);
            picker.Open();
            Pump();
            Assert.Empty(search.Text);
            Assert.Equal(new[] { local, original }, Matches());
            Assert.Equal(local, card.SelectedFont);
            card.Hide();
            Pump();
            Assert.False(picker.IsOpen);
            Assert.Equal(0, applies);
        }
        finally { card.Close(); }

        void Pump() => card.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    internal static void VerifyFontChoiceAndFallbackCard()
    {
        var card = new FontMatchWindow();
        try
        {
            var sample = CreateSample("Example", "Arial", 24);
            var group = new FontTextGroup("Example", new(0, 0, sample.Width, sample.Height), [new("Example", new(0, 0, sample.Width, sample.Height))]);
            var local = new ReaderFont("Arial", "Arial", "Arial", true);
            var download = new ReaderFont("serif", "思源宋体", "Source Han Serif SC", false, "serif");
            card.SetGroups([group], group);
            card.SetCandidates([new(local, 18, .3, false)], [local, download]);
            card.SetReady("请对照", true, false);
            Assert.Contains("原字体未识别", card.RecognitionText);
            Assert.Equal("应用替代字体", card.PrimaryText);
            card.SelectFont(download);
            card.SetReady("下载", true, true);
            Assert.Equal("下载并预览", card.PrimaryText);
            card.ReplaceDownloadedFont(download with { Available = true });
            card.SetReady("预览", true, false);
            Assert.Equal("应用替代字体", card.PrimaryText);
            card.SetCandidates([new(download, 18, 0, true), new(local, 18, .3, false)], [local], download.Family);
            card.SetReady("下载", true, true);
            Assert.Equal("下载并应用", card.PrimaryText);
            card.SelectFont(local);
            card.SetReady("替代", true, false);
            Assert.Contains(download.Family, card.RecognitionText); // Choosing a substitute never changes the reported original.
            Assert.Equal("应用替代字体", card.PrimaryText);
            card.SelectSizeOnly();
            card.SetReady("仅字号", true, false);
            Assert.False(card.ApplyFont);
            Assert.Equal("仅应用字号", card.PrimaryText);

            card.SetCandidates([new(local, 18, .3, false)], [local]);
            Assert.IsType<CheckBox>(card.FindName("_applyFont")).IsChecked = true;
            Assert.True(card.ApplyFont);
            card.ShowPreview(sample, group, new FontFamily("Arial"), 18, 1);
            var report = FontFallback.Inspect(new FontFamily("Arial"), "Example 中文正文测试内容");
            card.ShowCoverage(report);
            card.SetReady("当前选择：Arial · 替代字体，原字体未确认。\n" + report.Summary, true, false);
            var body = (Border)card.Content;
            foreach (var width in new[] { 380d, card.Width })
            {
                body.Measure(new Size(width, double.PositiveInfinity));
                body.Arrange(new Rect(0, 0, width, body.DesiredSize.Height));
                body.UpdateLayout();
                Assert.InRange(body.ActualHeight, 250, 700);
            }
            if (Environment.GetEnvironmentVariable("YREADER_QA_OUTPUT") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(body.ActualWidth), (int)Math.Ceiling(body.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(body);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(directory, "font-match-0.1.54.png")); encoder.Save(file);
            }
        }
        finally { card.Close(); }
    }

    internal static void VerifyFontControllerAppliesFallbackAndPreservesMissingSource()
    {
        var chapter = new BookChapter("font-fixture", "字体测试", 0, [new(StyledBlockKind.Paragraph, [new("中文正文测试内容")])]);
        var store = new MemoryStore();
        var document = new BookDocument("测试", BookFormat.Txt, [chapter], 8);
        var workspace = new WorkspaceViewModel(null!, null!, store, new MemoryReaderSession(document, chapter.Key), null!, new AppSettings())
            { CurrentChapter = chapter, CurrentDocument = document };
        Application.Current.Resources["PageVisibilityConverter"] = new Yreader.App.Converters.PageVisibilityConverter();
        Application.Current.Resources["StatusConverter"] = new Yreader.App.Converters.StatusConverter();
        Application.Current.Resources["DateConverter"] = new Yreader.App.Converters.DateConverter();
        // Never show/initialize this host HWND: no tray, hotkeys, desktop sampling or user instance.
        var host = new Yreader.App.MainWindow(workspace);
        using var controller = new FontMatchController(host);
        var card = new FontMatchWindow();
        using var cancellation = new CancellationTokenSource();
        try
        {
            var sample = CreateSample("Example", "Arial", 24);
            var group = new FontTextGroup("Example", new(0, 0, sample.Width, sample.Height), [new("Example", new(0, 0, sample.Width, sample.Height))]);
            var local = new ReaderFont("Arial", "Arial", "Arial", true);
            var missing = ReaderFontCatalog.ReportedFont([local], "Uninstalled fixture original");
            Set("_card", card); Set("_sample", sample); Set("_session", cancellation);
            Set("_fonts", new ReaderFont[] { local });
            Set("_intent", new FontMatchIntent(null, workspace.ReadingFontStyle));
            card.ChoiceChanged += () => Invoke("RefreshChoice");
            card.SetGroups([group], group);
            card.SetCandidates([new(missing, 18, 0, true), new(local, 18, .3, false)], [local], missing.Family);
            Invoke("RefreshChoice");
            Assert.False(card.CanApply);
            Assert.Contains("未安装", card.FeedbackText);
            card.SelectSizeOnly();
            Assert.True(card.CanApply);
            Assert.Equal("仅应用字号", card.PrimaryText);
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.NotEqual(missing.Family, workspace.ReadingFontStyle.Family);

            // A Latin choice with predominantly Chinese visible text is allowed with explicit fallback.
            Assert.IsType<CheckBox>(card.FindName("_applyFont")).IsChecked = true;
            Assert.True(card.ApplyFont);
            card.SelectFont(local);
            Assert.True(card.CanApply);
            Assert.Contains("中文将使用备用字体", card.FeedbackText);
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.Equal("Arial", workspace.ReadingFontStyle.Family);
            Assert.Contains("原字体尚未确认", card.FeedbackText);
            Assert.Contains(missing.Family, card.RecognitionText);
            Assert.Equal(2, store.Saves);

            var before = workspace.ReadingFontStyle;
            var corrupt = new ReaderFont("broken", "损坏字体", "Arial", true, "nonexistent-asset");
            card.SetCandidates([new(corrupt, 18, 0, false)], [corrupt]);
            Invoke("RefreshChoice");
            Assert.False(card.CanApply);
            ((Task)Invoke("ApplyAsync")!).GetAwaiter().GetResult();
            Assert.Equal(before, workspace.ReadingFontStyle);
            Assert.Equal(2, store.Saves);
            Assert.False(card.CanApply);
        }
        finally
        {
            controller.Dispose();
            // Detach only this fixture's app-shutdown callback before closing its never-shown host.
            var method = typeof(Yreader.App.MainWindow).GetMethod("OnClosed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)!;
            host.Closed -= (EventHandler)method.CreateDelegate(typeof(EventHandler), host);
            typeof(Yreader.App.MainWindow).GetField("_allowClose", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(host, true);
            host.Close();
        }

        void Set(string name, object value) => typeof(FontMatchController).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(controller, value);
        object? Invoke(string name) => typeof(FontMatchController).GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(controller, null);
    }

    internal static void VerifyBackgroundReaderStaysBehindSource()
    {
        var reader = new Window { Width = 100, Height = 80, Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, AllowsTransparency = true };
        var source = new Window { Width = 180, Height = 160, Left = -20040, Top = -20040,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        try
        {
            var readerHandle = new WindowInteropHelper(reader).EnsureHandle();
            var sourceHandle = new WindowInteropHelper(source).EnsureHandle();
            SetWindowPos(readerHandle, IntPtr.Zero, -20000, -20000, 100, 80, 0x0214);
            SetWindowPos(sourceHandle, IntPtr.Zero, -20040, -20040, 180, 160, 0x0214);
            ShowWindow(readerHandle, 8);
            ShowWindow(sourceHandle, 8);
            var foreground = GetForegroundWindow();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                SetWindowPos(sourceHandle, IntPtr.Zero, 0, 0, 0, 0, 0x0213);
                Assert.True(IsAbove(sourceHandle, readerHandle));
                using (var capture = new FontCaptureVisibility(reader, new(-20100, -20100, 1000, 1000), () => true))
                    Assert.False(capture.WasHidden, "An already occluded layered reader must not be hidden and shown at all.");
                Assert.True(IsWindowVisible(readerHandle));
                Assert.True(IsAbove(sourceHandle, readerHandle), "Sampling must not raise an inactive reader above the source application.");
                Assert.Equal(foreground, GetForegroundWindow());
            }
            SetWindowPos(sourceHandle, IntPtr.Zero, -20000, -20000, 45, 80, 0x0210);
            using (var partial = new FontCaptureVisibility(reader, new(-20100, -20100, 1000, 1000), () => true))
                Assert.True(partial.WasHidden, "A partially exposed reader still needs to be removed from the sample.");
        }
        finally { source.Close(); reader.Close(); }

        static bool IsAbove(IntPtr upper, IntPtr lower)
        {
            for (var next = GetWindow(upper, 2); next != IntPtr.Zero; next = GetWindow(next, 2))
                if (next == lower) return true;
            return false;
        }
    }

    internal static void VerifyCaptureWaitsForNewPaint()
    {
        var window = new Window();
        var bitmap = new RenderTargetBitmap(8, 8, 96, 96, PixelFormats.Pbgra32);
        void Paint(Brush brush)
        {
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen()) drawing.DrawRectangle(brush, null, new Rect(0, 0, 8, 8));
            bitmap.Render(visual);
        }
        try
        {
            Paint(Brushes.Red);
            window.Dispatcher.BeginInvoke(() => Paint(Brushes.Blue), DispatcherPriority.Render);
            using var visibility = new FontCaptureVisibility(window, new(0, 0, 8, 8), () => true);
            var capture = visibility.CaptureAfterRepaintAsync(() =>
            {
                var pixels = new byte[8 * 8 * 4];
                bitmap.CopyPixels(pixels, 32, 0);
                return pixels;
            }, CancellationToken.None);
            Pump(capture);
            Assert.Equal(255, capture.Result[0]);
            Assert.Equal(0, capture.Result[2]); // Read the newly painted blue pixels, never the old red frame.

            using var cancellation = new CancellationTokenSource();
            var sampled = false;
            var cancelled = visibility.CaptureAfterRepaintAsync(() => sampled = true, cancellation.Token);
            cancellation.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => Pump(cancelled));
            Assert.False(sampled);
        }
        finally { window.Close(); }

        static void Pump(Task task)
        {
            if (!task.IsCompleted)
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var frame = new DispatcherFrame();
                _ = task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
            }
            task.GetAwaiter().GetResult();
        }
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    private static FontSample CreateSample(string text, string family, double size)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(family), size, Brushes.Black, 1);
        var width = (int)Math.Ceiling(formatted.Width) + 20;
        var height = (int)Math.Ceiling(formatted.Height) + 20;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) { context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height)); context.DrawText(formatted, new Point(10, 10)); }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze();
        var pixels = new byte[width * height * 4]; bitmap.CopyPixels(pixels, width * 4, 0);
        return new() { Width = width, Height = height, Pixels = pixels, Image = bitmap, ScreenBounds = new(0, 0, width, height), Pointer = new(15, 15) };
    }

    private static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class MemoryHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
    }
    private sealed class FailingStore : ISettingsStore
    {
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AppSettings());
        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) => throw new IOException("disk full");
    }
    private sealed class MemoryStore : ISettingsStore
    {
        public int Saves { get; private set; }
        public ReadingFontStyle? Saved { get; private set; }
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AppSettings());
        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Saves++; Saved = new(settings.Appearance.FontFamily, settings.Appearance.FontAssetId, settings.Appearance.FontSize); return Task.CompletedTask;
        }
    }

    private sealed class MemoryReaderSession(BookDocument document, string key) : IReaderSession
    {
        public BookRecord? CurrentBook => null;
        public BookDocument? CurrentDocument => document;
        public ReadingLocator? CurrentLocator { get; private set; } = ReadingPositionResolver.Create(document, Guid.Empty, key, 0);
        public Task OpenAsync(BookRecord book, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task MoveToAsync(string chapterKey, int characterOffset = 0, CancellationToken cancellationToken = default)
        {
            CurrentLocator = ReadingPositionResolver.Create(document, Guid.Empty, chapterKey, characterOffset);
            return Task.CompletedTask;
        }
    }
}
