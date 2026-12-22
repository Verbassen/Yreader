using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Yreader.App.Converters;
using Yreader.App.ViewModels;
using Yreader.App.Views;
using Yreader.Core.Models;
using Yreader.Core.Abstractions;
using Yreader.Core.Services;
using Yreader.App.Models;
using Yreader.App.Windows;
using Yreader.Infrastructure.Storage;
using Yreader.Infrastructure.Parsing;
using Yreader.Infrastructure.Services;

namespace Yreader.Tests;

public sealed class ReaderLayoutIntegrationTests
{
    [Fact]
    public void Real_reader_layout_keeps_middle_of_chapter_across_transparent_mode_reflow()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // Never instantiate Yreader.App.App or open real user data. Native capture/selection
                // checks use short-lived synthetic windows in this fixture's own dispatcher.
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                application.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("/Yreader;component/Themes/Colors.xaml", UriKind.Relative) });
                application.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("/Yreader;component/Themes/Controls.xaml", UriKind.Relative) });
                application.Resources["ProgressConverter"] = new ProgressConverter();
                application.Resources["PageVisibilityConverter"] = new PageVisibilityConverter();
                application.Resources["StatusConverter"] = new StatusConverter();
                application.Resources["DateConverter"] = new DateConverter();
                application.Resources["BookmarkCardHeightConverter"] = new BookmarkCardHeightConverter();
                application.Resources["BookmarkLineHeightConverter"] = new BookmarkLineHeightConverter();
                application.Resources["BookmarkExcerptConverter"] = new BookmarkExcerptConverter();
                application.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();
                Assert.Multiple(VerifyTrayFrame, VerifySearchSubmission, VerifyFullScreenViewport, VerifyFullScreenWindow);
                VerifyReadingRestart();
                VerifyCharacterSpacing();
                Await(EpubCoverTests.VerifyShelfCoverAsync());
                var chapter = new BookChapter("long", "长章节", 0,
                    Enumerable.Range(0, 80).Select(index => new StyledBlock(StyledBlockKind.Paragraph,
                        [new StyledTextSpan($"第{index}段，" + new string('文', 100))])).ToArray());
                var previousChapter = chapter with { Key = "previous", Order = 0 };
                chapter = chapter with { Order = 1 };
                var book = new BookDocument("测试", BookFormat.Txt, [previousChapter, chapter], chapter.PlainText.Length * 2);
                var session = new InMemorySession(book, chapter.Key);
                var settingsStore = new MemorySettingsStore();
                var workspace = new WorkspaceViewModel(null!, null!, settingsStore, session, null!, new AppSettings())
                    { CurrentChapter = chapter, CurrentDocument = book, CurrentPage = PageKind.Reader };
                var view = new ReaderView { DataContext = workspace };
                var reader = (FlowDocumentReader)view.FindName("Reader");
                view.SetReadingMode(true);
                Layout(view, new Size(640, 400));
                var documentViewer = Find<FlowDocumentScrollViewer>(reader)!;
                var scroll = Find<ScrollViewer>(documentViewer)!;
                scroll.ScrollToVerticalOffset(scroll.ScrollableHeight / 2);
                Layout(view, new Size(640, 400));
                Assert.True(scroll.VerticalOffset > 100, $"Scroll range {scroll.ScrollableHeight}, actual {scroll.VerticalOffset}");
                var before = CapturedOffset(view, chapter);
                Assert.True(before > chapter.PlainText.Length / 4, $"Captured {before} at scroll offset {scroll.VerticalOffset}");
                using (view.PreservePosition())
                {
                    view.SetSidePanelVisible(false);
                    view.SetTransparentTextMode(true);
                    Layout(view, new Size(350, 180));
                }
                Layout(view, new Size(350, 180));
                Assert.Equal(new Thickness(12, 8, 12, 8), reader.Document.PagePadding);
                Assert.Equal(0, ((RowDefinition)view.FindName("TopChromeRow")).Height.Value);
                Assert.Equal(0, ((RowDefinition)view.FindName("BottomChromeRow")).Height.Value);
                Assert.Equal((byte)0, ((SolidColorBrush)((Border)view.FindName("ReaderBackground")).Background).Color.A);
                Assert.Equal((byte)0, ((SolidColorBrush)((Grid)view.FindName("ReaderLayout")).Background).Color.A);
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(350, 180, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(view);
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect(1, 1, 1, 1), pixel, 4, 0);
                Assert.Equal((byte)0, pixel[3]);
                var after = CapturedOffset(view, chapter);
                Assert.InRange(Math.Abs(after - before), 0, 60);
                scroll.PageDown();
                Layout(view, new Size(350, 180));
                after = CapturedOffset(view, chapter);
                Assert.True(after > before);
                using (view.PreservePosition())
                {
                    view.SetSidePanelVisible(true);
                    view.SetTransparentTextMode(false);
                    Layout(view, new Size(640, 400));
                }
                Layout(view, new Size(640, 400));
                Assert.InRange(Math.Abs(CapturedOffset(view, chapter) - after), 0, 60);
                Assert.Equal(new Thickness(36, 28, 36, 36), reader.Document.PagePadding);
                var modeButton = (Button)view.FindName("ReadingModeButton");
                Assert.Same(workspace.ToggleReadingViewModeCommand, modeButton.Command);
                var controls = ((StackPanel)modeButton.Parent).Children;
                var modeIndex = controls.IndexOf(modeButton);
                Assert.Equal("Library", ((Button)controls[modeIndex - 1]).CommandParameter);
                Assert.Same(workspace.AddBookmarkCommand, ((Button)controls[modeIndex + 1]).Command);
                workspace.ToggleReadingViewModeCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.True(settingsStore.Saves > 0);
                Layout(view, new Size(640, 400));
                Assert.True(reader.PageNumber > 1, $"Paged reading returned to {reader.PageNumber}/{reader.PageCount}");
                var pageOffset = CapturedOffset(view, chapter);
                Assert.True(pageOffset > 0);
                using (view.PreservePosition())
                {
                    view.SetSidePanelVisible(false);
                    view.SetTransparentTextMode(true);
                    Layout(view, new Size(350, 180));
                }
                Layout(view, new Size(350, 180));
                Assert.True(reader.PageNumber > 1);
                Assert.True(CapturedOffset(view, chapter) > 0);
                Assert.Equal(new Thickness(12, 8, 12, 8), reader.Document.PagePadding);
                // Exercise the actual chapter transition, not just a helper returning an offset.
                Find<FlowDocumentPageViewer>(reader)!.GoToPage(1);
                Layout(view, new Size(350, 180));
                // Synthetic routed input on a detached tree. Do not assume the user's real Ctrl key is up.
                var modifiers = System.Windows.Input.Keyboard.Modifiers;
                var wheel = new System.Windows.Input.MouseWheelEventArgs(
                    System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, 120)
                    { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                reader.RaiseEvent(wheel);
                if (modifiers != System.Windows.Input.ModifierKeys.None)
                {
                    Assert.False(wheel.Handled);
                    Assert.Same(chapter, workspace.CurrentChapter);
                    Await(view.PreviousPageAsync());
                }
                Layout(view, new Size(350, 180));
                Assert.Same(previousChapter, workspace.CurrentChapter);
                Assert.Equal(new Thickness(12, 8, 12, 8), reader.Document.PagePadding);
                Assert.Equal(reader.PageCount, reader.PageNumber);
                Assert.True(view.CurrentCharacterOffset > previousChapter.PlainText.Length / 2);
                view.NextPageAsync().GetAwaiter().GetResult();
                Layout(view, new Size(350, 180));
                Assert.Same(chapter, workspace.CurrentChapter);
                Assert.Equal(1, reader.PageNumber);

                workspace.Settings.Appearance.ViewMode = ReaderViewMode.Scroll;
                view.RefreshAppearance();
                Layout(view, new Size(640, 400));
                documentViewer = Find<FlowDocumentScrollViewer>(reader)!;
                scroll = Find<ScrollViewer>(documentViewer)!;
                scroll.ScrollToTop();
                Layout(view, new Size(640, 400));
                view.PreviousPageAsync().GetAwaiter().GetResult();
                Layout(view, new Size(640, 400));
                Assert.Same(previousChapter, workspace.CurrentChapter);
                scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
                Assert.InRange(scroll.ScrollableHeight - scroll.VerticalOffset, 0, 1);
                view.NextPageAsync().GetAwaiter().GetResult();
                Layout(view, new Size(640, 400));
                Assert.Same(chapter, workspace.CurrentChapter);
                scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
                Assert.InRange(scroll.VerticalOffset, 0, 1);

                // Small layout retains an actual overflow button without showing a desktop window.
                view.SetSidePanelVisible(false);
                Layout(view, new Size(320, 240));
                Assert.Equal(Visibility.Visible, ((Button)view.FindName("ReaderMoreButton")).Visibility);
                Assert.Equal(Visibility.Visible, ((StackPanel)view.FindName("ReaderWindowControls")).Visibility);

                workspace.Settings.Shortcuts.FullScreen = "F9";
                workspace.Settings.Shortcuts.TransparentTextMode = "Alt + Q";
                workspace.NotifyOperationHelpChanged();
                Assert.Contains("F9", workspace.FullScreenToolTip);
                Assert.Contains("Alt + Q", workspace.TransparentModeDescription);
                var guideView = new GuideView { DataContext = workspace };
                Layout(guideView, new Size(320, 300));
                Assert.Equal(5, Find<ItemsControl>(guideView)!.Items.Count);
                var guideBodies = FindAll<GuideTextBlock>(guideView).ToArray();
                Assert.Equal(5, guideBodies.Length);
                Assert.All(guideBodies, body => Assert.Equal(14, body.FontSize));
                Assert.Contains(guideBodies.SelectMany(body => body.Inlines.OfType<Run>()),
                    run => run.Text == "Alt + Q" && run.FontWeight == FontWeights.Bold);
                Assert.Equal(Visibility.Collapsed, FindAll<Button>(guideView).Single(button => Equals(button.Content, "继续阅读")).Visibility);
                Assert.Equal(Visibility.Visible, new PageVisibilityConverter().Convert(PageKind.Guide, typeof(Visibility), "Settings|Guide", System.Globalization.CultureInfo.InvariantCulture));

                // Shortcut conflicts are visible state, not merely a message in a hidden status bar.
                workspace.Settings.Shortcuts.FullScreen = workspace.Settings.Shortcuts.TransparentTextMode;
                Assert.False(workspace.ApplySettingsImmediatelyAsync().GetAwaiter().GetResult());
                Assert.True(workspace.SettingsFeedbackIsError);
                Assert.Contains("冲突", workspace.SettingsFeedback);
                Assert.NotNull(workspace.SettingsErrorField);
                var settingsView = new SettingsView { DataContext = workspace };
                Layout(settingsView, new Size(640, 400));
                settingsView.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                foreach (var field in FindAll<TextBox>(settingsView).Where(field => field.Tag is string tag && tag.StartsWith("Shortcut:")))
                    field.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                var conflictingField = FindAll<TextBox>(settingsView).Single(field =>
                    field.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path?.Path == workspace.SettingsErrorField);
                Assert.Contains(((StackPanel)conflictingField.Parent).Children.OfType<TextBlock>(),
                    feedback => feedback.Visibility == Visibility.Visible && feedback.Text == workspace.SettingsFeedback);
                workspace.Settings.Shortcuts.FullScreen = "F9";
                Assert.True(workspace.ApplySettingsImmediatelyAsync().GetAwaiter().GetResult());
                Assert.False(workspace.SettingsFeedbackIsError);
                Assert.Equal("设置已保存", workspace.SettingsFeedback);

                var introductions = 0;
                workspace.ConfirmEdgeHideIntroduction = () => { introductions++; return Task.FromResult(true); };
                workspace.Settings.EdgeHide.Enabled = true;
                Assert.True(workspace.ApplySettingsImmediatelyAsync().GetAwaiter().GetResult());
                Assert.True(workspace.ApplySettingsImmediatelyAsync().GetAwaiter().GetResult());
                Assert.Equal(1, introductions); // Other settings edits must not re-open an accepted explanation.
                workspace.DisableEdgeHide();
                workspace.Settings.EdgeHide.Enabled = true;
                Assert.True(workspace.ApplySettingsImmediatelyAsync().GetAwaiter().GetResult());
                Assert.Equal(2, introductions); // Opting to explain again applies to the next enable gesture.
                workspace.DisableEdgeHide();
                workspace.ConfirmEdgeHideIntroduction = () => Task.FromResult(false);
                workspace.Settings.EdgeHide.Enabled = true;
                Assert.False(workspace.ApplySettingsImmediatelyAsync().GetAwaiter().GetResult());
                Assert.False(workspace.Settings.EdgeHide.Enabled);

                settingsStore.FailSaves = true;
                workspace.ToggleReadingViewModeCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.True(workspace.SettingsFeedbackIsError);
                Assert.Contains("无法保存", workspace.SettingsFeedback);
                Assert.Equal(ReaderViewMode.Page, workspace.Settings.Appearance.ViewMode);
                settingsStore.FailSaves = false;
                settingsView.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

                // Pause has an explicit callable entry point and updates the reading control.
                ((Button)view.FindName("AutoReadButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(view.IsAutoReading);
                workspace.CurrentPage = PageKind.Guide;
                Assert.False(view.IsAutoReading);

                // Preferences reset uses the existing settings object and preserves reading state.
                var rootSettings = workspace.Settings;
                var originalDocument = workspace.CurrentDocument;
                var originalPosition = workspace.CurrentLocator;
                workspace.Settings.Appearance.Theme = "Sepia";
                workspace.Settings.Appearance.FontSize = 25;
                workspace.Settings.FirstUse.TransparentModeExplained = true;
                workspace.Settings.TransparentWindow.LastWindowWidth = 370;
                workspace.Settings.CustomChapterRegex = "自定义规则";
                workspace.BossHotkeyText = "Alt + F8";
                workspace.Settings.Hotkeys = [new(HotkeyAction.Boss, HotkeyModifiers.Alt, 0x77)];
                workspace.ApplyHotkeys = _ => "模拟默认组合被占用";
                var savesBeforeReset = settingsStore.Saves;
                Assert.False(workspace.RestoreDefaultsAsync(false).GetAwaiter().GetResult());
                Assert.Equal("Alt + Q", workspace.Settings.Shortcuts.TransparentTextMode);
                Assert.Equal("Alt + F8", workspace.BossHotkeyText);
                Assert.Equal(25, workspace.Settings.Appearance.FontSize);
                Assert.Equal(savesBeforeReset, settingsStore.Saves);
                workspace.ApplyHotkeys = bindings => { Assert.Equal(3, bindings.Count); Assert.Contains(bindings, binding => binding.Action == HotkeyAction.MatchFont); return null; };
                Assert.True(workspace.RestoreDefaultsAsync(true).GetAwaiter().GetResult());
                Assert.Equal("Ctrl + B", workspace.Settings.Shortcuts.TransparentTextMode);
                Assert.Equal("Up", workspace.Settings.Shortcuts.PreviousPage);
                Assert.Equal(HotkeyText.Format(HotkeyBinding.BossDefault), workspace.BossHotkeyText);
                Assert.Equal(25, workspace.Settings.Appearance.FontSize);
                Assert.Equal("Sepia", workspace.Settings.Appearance.Theme);
                Assert.Equal(370, workspace.Settings.TransparentWindow.LastWindowWidth);
                Layout(guideView, new Size(320, 300));
                Assert.Contains(FindAll<GuideTextBlock>(guideView).SelectMany(body => body.Inlines.OfType<Run>()),
                    run => run.Text == "Ctrl + B" && run.FontWeight == FontWeights.Bold);
                Assert.True(workspace.RestoreDefaultsAsync(false).GetAwaiter().GetResult());
                Assert.Same(rootSettings, workspace.Settings);
                Assert.Equal(18, workspace.Settings.Appearance.FontSize);
                Assert.Equal("Mist", workspace.Settings.Appearance.Theme);
                Assert.Null(workspace.Settings.TransparentWindow.LastWindowWidth);
                Assert.Null(workspace.Settings.CustomChapterRegex);
                Assert.True(workspace.Settings.FirstUse.TransparentModeExplained);
                Assert.Same(originalDocument, workspace.CurrentDocument);
                Assert.Equal(originalPosition, workspace.CurrentLocator);
                settingsStore.FailSaves = true;
                Assert.False(workspace.RestoreDefaultsAsync(true).GetAwaiter().GetResult());
                Assert.Contains("无法保存", workspace.SettingsFeedback);
                settingsStore.FailSaves = false;

                VerifySearchResults();
                VerifyContentsCenteringAndScrollThumb();
                Assert.Multiple(VerifyReaderToolbarLayout, VerifyDayNightThemes, VerifyReaderScrollbarAndTray, VerifyContinueReading);
                Assert.Multiple(TransparentHeadingTests.VerifyDefaultHeadingSizes,
                    FontMatchFlowTests.VerifyMatchingHidesReaderWithoutRestoringIt);
                Assert.Multiple(FontCaptureRepairTests.VerifyLatePaintIsNotCaptured,
                    FontCaptureRepairTests.VerifyCardEscape, FontCaptureRepairTests.VerifyHiddenCardStopsPreview,
                    FontCaptureRepairTests.VerifyCaptureParkingRestoresCard, FontCaptureRepairTests.VerifyCardEscapeLifetime);
                FontMatchTests.VerifyFontCommitRollback();
                LineSpacingTests.VerifySpacingCommit(false);
                LineSpacingTests.VerifySpacingCommit(true);
                LineSpacingTests.VerifyControllerSpacing();
                TransparentHeadingTests.VerifyDenseBodyAndWeightReflow();
                FontMatchFlowTests.VerifyShortcutSelectionAndCancellation();
                FontMatchFlowTests.VerifySingleLetterGroupStillOffersLineSpacing();
                FontRegionTests.VerifyEscapeCancelsRealSelector();
                FontRegionTests.VerifyTemporaryEscapeRegistration();
                FontMatchTests.VerifyFontCommitPreservesBook();
                FontMatchTests.VerifyWpfCaptureVisibilityAndGeometry();
                FontMatchTests.VerifyNativeCaptureVisibility();
                FontMatchTests.VerifyBackgroundReaderStaysBehindSource();
                FontMatchTests.VerifyCaptureWaitsForNewPaint();
                FontMatchTests.VerifyFontCardDragHandle();
                FontMatchTests.VerifyFontSearch();
                FontMatchTests.VerifyFontChoiceAndFallbackCard();
                FontMatchTests.VerifyFontControllerAppliesFallbackAndPreservesMissingSource();
                VerifyTransparentModePosition();

                FontMatchFlowTests.VerifyHiddenAndMinimizedShortcut();
            }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void VerifyTransparentModePosition()
    {
        var chapter = new BookChapter("pure-position", "位置测试", 0,
            Enumerable.Range(0, 80).Select(index => new StyledBlock(StyledBlockKind.Paragraph,
                [new StyledTextSpan($"第{index}段，" + new string('文', 100))])).ToArray());
        var document = new BookDocument("测试", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var settings = new AppSettings();
        settings.FirstUse.TransparentModeExplained = true;
        var workspace = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(), new InMemorySession(document, chapter.Key), null!, settings)
            { CurrentDocument = document, CurrentChapter = chapter, CurrentPage = PageKind.Reader };
        var host = CreateHiddenHost(workspace);
        var hostType = typeof(Yreader.App.MainWindow);
        var policy = (TransparentWindowSizePolicy)typeof(Yreader.App.MainWindow)
            .GetField("_transparentWindowSizes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(host)!;
        var view = (ReaderView)host.FindName("ReaderContent");
        view.SetReadingMode(true);
        host.SetReaderSidePanelVisible(true, resizeWindow: false);
        ((ColumnDefinition)view.FindName("SideColumn")).Width = new GridLength(280);
        host.SetReaderToolbarVisible(true);
        host.SetChromeVisible(false);
        policy.RememberBounds(settings.TransparentWindow, 312.25, 151.75, 350, 160);
        try
        {
            Layout(host, new Size(host.Width, host.Height));
            Await(host.RequestTransparentTextModeAsync());
            Layout(host, new Size(host.Width, host.Height));
            Assert.InRange(Math.Abs(host.Left - 312.25), 0, 1);
            Assert.InRange(Math.Abs(host.Top - 151.75), 0, 1);
            Assert.True((bool)hostType.GetField("_transparentTextMode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(host)!);
            var reader = (FlowDocumentReader)view.FindName("Reader");
            var scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
            scroll.ScrollToVerticalOffset(scroll.ScrollableHeight * .47);
            Layout(host, new Size(host.Width, host.Height));
            Assert.True(CapturedOffset(view, chapter) > 80);

            // Apply actual font/size changes while matching has hidden the reader. The frame and
            // remembered transparent dimensions must survive small/large fonts and undo alike.
            workspace.ApplyReaderAppearance = host.RefreshReaderAppearance;
            var originalStyle = workspace.ReadingFontStyle;
            var fixedSize = new Size(host.Width, host.Height);
            var hideForMatch = hostType.GetMethod("HideForFontMatching", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            hideForMatch.Invoke(host, null);
            foreach (var style in new[] { new ReadingFontStyle("SimSun", null, 9.5), new ReadingFontStyle("Arial", null, 36), originalStyle })
            {
                using (host.PreserveFontMatchLayout()) Await(workspace.ApplyMatchedFontAsync(style));
                Layout(host, fixedSize);
                Assert.Equal(fixedSize, new Size(host.Width, host.Height));
                Assert.Equal(fixedSize.Width, settings.TransparentWindow.LastWindowWidth);
                Assert.Equal(fixedSize.Height, settings.TransparentWindow.LastWindowHeight);
                Assert.Equal(style, workspace.ReadingFontStyle);
                Assert.False(host.IsVisible);
            }

            foreach (var keepSize in new[] { false, true })
            {
                settings.TransparentWindow.KeepWindowSizeOnExit = keepSize;
                foreach (var resized in new[] { new Rect(270.5, 105.25, 430, 210), new Rect(366.25, 188.5, 280, 24) })
                {
                    // West/north resizing changes left/top as well as dimensions.
                    host.Left = resized.Left; host.Top = resized.Top;
                    host.Width = resized.Width; host.Height = resized.Height;
                    Layout(host, resized.Size);
                    // Native window coordinates round to physical pixels once; compare subsequent
                    // toggles against that observed position, not an unrepresentable fraction.
                    var pureBounds = new Rect(host.Left, host.Top, host.ActualWidth, host.ActualHeight);
                    Assert.InRange(Math.Abs(pureBounds.Left - resized.Left), 0, 1);
                    Assert.InRange(Math.Abs(pureBounds.Top - resized.Top), 0, 1);
                    Assert.InRange(Math.Abs(pureBounds.Width - resized.Width), 0, 1);
                    Assert.InRange(Math.Abs(pureBounds.Height - resized.Height), 0, 1);
                    for (var cycle = 0; cycle < 3; cycle++)
                    {
                        Assert.True(view.ReaderSurfaceOriginOnScreen(out var pureOrigin));
                        var characterOffset = CapturedOffset(view, chapter);
                        var originalScrollOffset = scroll.VerticalOffset;
                        var originalAnchorY = AnchorY(characterOffset);
                        var beforeDescription = Describe();
                        Await(host.RequestTransparentTextModeAsync());
                        Layout(host, new Size(host.Width, host.Height));
                        AssertReadingOrigin(pureOrigin);
                        if (pureBounds.Height > 100)
                        {
                            Assert.True(Math.Abs(CapturedOffset(view, chapter) - characterOffset) <= 60,
                                $"Exit keep={keepSize} cycle={cycle}; before {beforeDescription}; after {Describe()}");
                            Assert.True(Math.Abs(AnchorY(characterOffset) - originalAnchorY) <= 1,
                                $"Exit glyph keep={keepSize} cycle={cycle}: {originalAnchorY} -> {AnchorY(characterOffset)}; {Describe()}");
                        }
                        // Recovery from the tray also expands the window and restores both panels.
                        // Exercise its shared layout path without showing/activating this fixture.
                        if (cycle == 1)
                        {
                            using (view.PreservePosition())
                            {
                                var recovery = hostType.GetMethod("RestoreNormalReadingLayoutAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                                Await((Task)recovery.Invoke(host, new object?[] { (Point?)pureOrigin })!);
                            }
                            Layout(host, new Size(host.Width, host.Height));
                            AssertReadingOrigin(pureOrigin);
                            if (pureBounds.Height > 100)
                            {
                                Assert.True(Math.Abs(CapturedOffset(view, chapter) - characterOffset) <= 60,
                                    $"Recovery keep={keepSize} cycle={cycle}; before {beforeDescription}; after {Describe()}");
                                Assert.True(Math.Abs(AnchorY(characterOffset) - originalAnchorY) <= 1,
                                    $"Recovery glyph keep={keepSize} cycle={cycle}: {originalAnchorY} -> {AnchorY(characterOffset)}; {Describe()}");
                            }
                        }
                        // Normal-mode geometry must not replace the saved pure-mode origin.
                        using (view.PreservePosition())
                        {
                            host.Left += 55; host.Top += 42; host.Width = 680; host.Height = 440;
                            Layout(host, new Size(680, 440));
                        }
                        Layout(host, new Size(680, 440));
                        Await(host.RequestTransparentTextModeAsync());
                        Layout(host, new Size(host.Width, host.Height));
                        AssertBounds(pureBounds);
                        AssertReadingOrigin(pureOrigin);
                        if (pureBounds.Height > 100)
                        {
                            Assert.True(Math.Abs(CapturedOffset(view, chapter) - characterOffset) <= 60,
                                $"Reentry keep={keepSize} cycle={cycle}; before {beforeDescription}; after {Describe()}");
                            Assert.InRange(Math.Abs(scroll.VerticalOffset - originalScrollOffset), 0, 1);
                        }
                    }
                }
            }
        }
        finally
        {
            CloseHiddenHost(host);
        }

        void AssertBounds(Rect expected)
        {
            Assert.Equal(expected.Left, host.Left);
            Assert.Equal(expected.Top, host.Top);
            Assert.InRange(Math.Abs(expected.Width - host.ActualWidth), 0, .01);
            Assert.InRange(Math.Abs(expected.Height - host.ActualHeight), 0, .01);
        }

        void AssertReadingOrigin(Point expected)
        {
            Assert.True(view.ReaderSurfaceOriginOnScreen(out var actual));
            var dpi = VisualTreeHelper.GetDpi(host);
            Assert.InRange(Math.Abs(expected.X - actual.X) * dpi.DpiScaleX, 0, 1);
            Assert.InRange(Math.Abs(expected.Y - actual.Y) * dpi.DpiScaleY, 0, 1);
        }

        string Describe()
        {
            var reader = (FlowDocumentReader)view.FindName("Reader");
            var scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
            var pending = typeof(ReaderView).GetField("_pendingPosition", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view);
            return $"character={view.CurrentCharacterOffset}, scroll={scroll.VerticalOffset:0.##}/{scroll.ScrollableHeight:0.##}, viewport={scroll.ViewportWidth:0.##}x{scroll.ViewportHeight:0.##}, pending={pending is not null}";
        }

        double AnchorY(int characterOffset)
        {
            var reader = (FlowDocumentReader)view.FindName("Reader");
            var scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
            var first = reader.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward)!;
            return ReaderTextPosition.AtOffset(reader.Document, chapter, characterOffset).GetCharacterRect(LogicalDirection.Forward).Y
                - first.GetCharacterRect(LogicalDirection.Forward).Y - scroll.VerticalOffset;
        }
    }

    private static int CapturedOffset(ReaderView view, BookChapter chapter)
    {
        Assert.NotNull(view.CurrentCharacterOffset);
        return view.CurrentCharacterOffset.Value;
    }

    private static void VerifyContentsCenteringAndScrollThumb()
    {
        var chapters = Enumerable.Range(1, 1200).Select(index => new BookChapter($"toc-{index}", $"第{index}章 测试章节", index - 1,
            [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan("正文测试内容。")])])).ToArray();
        var document = new BookDocument("大量目录", BookFormat.Txt, chapters, chapters.Sum(chapter => chapter.PlainText.Length));
        var settings = new AppSettings();
        var workspace = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(), new InMemorySession(document, chapters[260].Key), null!, settings)
            { CurrentDocument = document, CurrentChapter = chapters[260], CurrentPage = PageKind.Reader };
        var view = new ReaderView { DataContext = workspace };
        view.SetReadingMode(true);
        var size = new Size(640, 400);
        Layout(view, size);
        var list = (ListBox)view.FindName("ContentsList");
        var scroll = Find<ScrollViewer>(list)!;
        var viewport = Find<ScrollContentPresenter>(scroll)!;
        Assert.Equal(System.Windows.Data.BindingMode.OneWay, list.GetBindingExpression(Selector.SelectedItemProperty)!.ParentBinding.Mode);
        AssertCentered(chapters[260]); // Opening directly at chapter 261, not merely selecting a nearby item.
        Assert.InRange(FindAll<ListBoxItem>(list).Count(), 1, 100); // Only the viewport and cache, never all 1200 chapters.
        AssertThumb();
        list.SetCurrentValue(Selector.SelectedItemProperty, chapters[2]);
        Layout(view, size);
        Assert.Same(chapters[260], workspace.CurrentChapter);
        Assert.Same(chapters[260], list.SelectedItem);

        // Looking elsewhere in the TOC is allowed; no scroll event should snap it back to the current chapter.
        scroll.ScrollToTop();
        Layout(view, size);
        Assert.Equal(0, scroll.VerticalOffset);
        Assert.Same(chapters[260], workspace.CurrentChapter);
        workspace.CurrentPage = PageKind.Library;
        view.SetReadingMode(false);
        workspace.CurrentPage = PageKind.Reader;
        view.SetReadingMode(true);
        Layout(view, size);
        AssertCentered(chapters[260]); // Re-entering with unchanged CurrentChapter must also center.

        Await(workspace.SelectChapterCommand.ExecuteAsync(chapters[700]));
        Layout(view, size);
        AssertCentered(chapters[700]);
        view.ToggleAuxiliaryPanel("Bookmarks");
        Await(workspace.SelectChapterCommand.ExecuteAsync(chapters[400]));
        Layout(view, size);
        Assert.Equal(Visibility.Visible, ((Grid)view.FindName("BookmarksPanel")).Visibility);
        view.ToggleAuxiliaryPanel("Contents");
        Layout(view, size);
        AssertCentered(chapters[400]);
        view.SetSidePanelVisible(false);
        view.SetSidePanelVisible(true);
        Layout(view, size);
        AssertCentered(chapters[400]);

        // Fast successive chapter changes must leave the latest chapter centered, not a stale queued request.
        workspace.CurrentChapter = chapters[500];
        workspace.CurrentChapter = chapters[900];
        Layout(view, size);
        AssertCentered(chapters[900]);
        Assert.InRange(FindAll<ListBoxItem>(list).Count(), 1, 100);
        size = new Size(520, 280);
        Layout(view, size);
        AssertCentered(chapters[900]);
        AssertThumb();

        Await(workspace.SelectChapterCommand.ExecuteAsync(chapters[0]));
        Layout(view, size);
        Assert.InRange(scroll.VerticalOffset, 0, 1);
        AssertThumb();
        var dragBar = FindAll<ScrollBar>(list).Single(bar => bar.Orientation == Orientation.Vertical);
        var dragTrack = (Track)dragBar.Template.FindName("PART_Track", dragBar);
        var dragTravel = dragTrack.ActualHeight - dragTrack.Thumb.ActualHeight;
        dragTrack.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        dragTrack.Thumb.RaiseEvent(new DragDeltaEventArgs(0, dragTravel / 4) { RoutedEvent = Thumb.DragDeltaEvent });
        dragTrack.Thumb.RaiseEvent(new DragCompletedEventArgs(0, dragTravel / 4, false) { RoutedEvent = Thumb.DragCompletedEvent });
        Layout(view, size);
        Assert.InRange(Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight / 4), 0, 1);
        var beforePage = scroll.VerticalOffset;
        ScrollBar.PageDownCommand.Execute(null, dragTrack.IncreaseRepeatButton);
        Layout(view, size);
        Assert.True(scroll.VerticalOffset > beforePage);
        Assert.Same(chapters[0], workspace.CurrentChapter); // Scrolling the directory never navigates the book.
        Await(workspace.SelectChapterCommand.ExecuteAsync(chapters[^1]));
        Layout(view, size);
        Assert.InRange(scroll.ScrollableHeight - scroll.VerticalOffset, 0, 1);
        AssertThumb();

        size = new Size(440, 140); // A short rail still draws a complete, draggable rounded thumb.
        Layout(view, size);
        AssertThumb();

        var replacement = chapters.Select(chapter => chapter with { Key = $"second-{chapter.Key}" }).ToArray();
        workspace.CurrentDocument = document with { Chapters = replacement };
        workspace.CurrentChapter = replacement[260];
        size = new Size(640, 400);
        Layout(view, size);
        AssertCentered(replacement[260]); // Replacing the book must not retain an old selection or centering request.
        AssertThumb();
        var longDirectoryLength = CurrentThumbLength();
        Assert.InRange(longDirectoryLength, 19.99, 20.01);
        var lengths = new List<double>();
        foreach (var count in new[] { 20, 40 })
        {
            var shorter = replacement.Take(count).ToArray();
            workspace.CurrentDocument = document with { Chapters = shorter };
            workspace.CurrentChapter = shorter[count / 2];
            Layout(view, size);
            AssertThumb();
            lengths.Add(CurrentThumbLength());
        }
        Assert.True(lengths[0] > lengths[1] && lengths[1] > longDirectoryLength);

        double CurrentThumbLength()
        {
            var bar = FindAll<ScrollBar>(list).Single(bar => bar.Orientation == Orientation.Vertical);
            return ((Track)bar.Template.FindName("PART_Track", bar)).Thumb.ActualHeight;
        }

        void AssertCentered(BookChapter chapter)
        {
            Assert.Same(chapter, list.SelectedItem);
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(chapter);
            var center = item.TranslatePoint(new Point(0, item.ActualHeight / 2), viewport).Y;
            Assert.InRange(Math.Abs(center - viewport.ActualHeight / 2), 0, 1);
            Assert.True(scroll.VerticalOffset > 0);
        }

        void AssertThumb()
        {
            var bar = FindAll<ScrollBar>(list).Single(bar => bar.Orientation == Orientation.Vertical);
            Assert.Equal(Visibility.Visible, bar.Visibility);
            var track = (Track)bar.Template.FindName("PART_Track", bar);
            var thumb = track.Thumb;
            var surface = (Border)thumb.Template.FindName("ScrollThumb", thumb);
            var slot = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(thumb);
            Assert.True(slot.Height >= Math.Min(20, Math.Floor(track.ActualHeight / 2)));
            var proportionalLength = track.ActualHeight * bar.ViewportSize / (bar.Maximum - bar.Minimum + bar.ViewportSize);
            Assert.InRange(Math.Abs(slot.Height - Math.Max(proportionalLength, Math.Min(20, Math.Floor(track.ActualHeight / 2)))), 0, 0.01);
            Assert.True(thumb.ActualWidth > surface.ActualWidth, $"Hit area {thumb.ActualWidth}, visible {surface.ActualWidth}, window {size}"); // Invisible drag area is wider than the visible line.
            Assert.InRange(Math.Abs(slot.Height - thumb.ActualHeight), 0, 0.01);
            Assert.InRange(Math.Abs(thumb.ActualHeight - surface.ActualHeight), 0, 0.01);
            var bounds = surface.TransformToAncestor(track).TransformBounds(new Rect(surface.RenderSize));
            Assert.True(bounds.Top >= -0.01 && bounds.Bottom <= track.ActualHeight + 0.01);
            Assert.True(bounds.Left >= -0.01 && bounds.Right <= track.ActualWidth + 0.01);
            Assert.True(track.ActualHeight - slot.Height > 0, $"Thumb does not have travel at {size}, slot {slot}, track {track.RenderSize}."); // Preserve usable travel even in a short window.
            var travel = track.ActualHeight - slot.Height;
            Assert.InRange(Math.Abs(track.ValueFromDistance(0, travel) - (bar.Maximum - bar.Minimum)), 0, 0.01);
        }
    }

    private static void VerifyCharacterSpacing()
    {
        const string body = "春山春水春风吹，长路长亭长夜归。";
        var chapter = new BookChapter("pitch", "字距", 0, Enumerable.Range(0, 40)
            .Select(_ => new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan(body + body + body)])).ToArray());
        var book = new BookDocument("字距", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var settings = new AppSettings();
        var style = settings.Appearance;
        style.FontFamily = "SimSun";
        style.FontSize = 20;
        style.LineHeight = 1.8;
        var workspace = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(), new InMemorySession(book, chapter.Key), null!, settings)
            { CurrentDocument = book, CurrentChapter = chapter, CurrentPage = PageKind.Reader };
        var view = new ReaderView { DataContext = workspace };
        var reader = (FlowDocumentReader)view.FindName("Reader");
        view.SetReadingMode(true);
        view.SetSidePanelVisible(false);
        var size = new Size(540, 390);
        Layout(view, size);
        var first = reader.Document;
        var scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
        scroll.ScrollToVerticalOffset(scroll.ScrollableHeight / 2);
        Layout(view, size);
        var original = CapturedOffset(view, chapter);
        foreach (var spacing in new[] { 2.5, 4.75, -1.0, .25, 0 })
        {
            using (view.PreservePosition())
            {
                style.CharacterSpacing = spacing;
                view.RefreshAppearance();
                Layout(view, size);
            }
            Layout(view, size);
            Assert.Same(first, reader.Document);
            var glyphs = FindAll<DrawingVisual>(reader).SelectMany(visual => Glyphs(visual.Drawing))
                .Where(g => g.AdvanceWidths.Count >= 3 && g.FontRenderingEmSize >= 15).ToArray();
            Assert.NotEmpty(glyphs);
            Assert.Contains(glyphs, g => Math.Abs(g.AdvanceWidths[0] - (20 + spacing)) < .05);
            Assert.All(glyphs, g => Assert.InRange(Math.Abs(g.FontRenderingEmSize - 20), 0, .05));
            Assert.Equal(36, first.LineHeight);
            Assert.Equal(body + body + body, ((Run)((Paragraph)first.Blocks.FirstBlock).Inlines.FirstInline).Text);
            Assert.InRange(Math.Abs(CapturedOffset(view, chapter) - original), 0, 70);
            var anchor = ReaderTextPosition.AtOffset(first, chapter, 210);
            Assert.Equal(210, ReaderTextPosition.ToOffset(first, chapter, anchor));
        }

        style.CharacterSpacing = 1.5;
        foreach (var page in new[] { true, false })
        {
            style.ViewMode = page ? ReaderViewMode.Page : ReaderViewMode.Scroll;
            view.RefreshAppearance();
            if (!page) view.SetTransparentTextMode(true);
            Layout(view, size);
            var glyphs = FindAll<DrawingVisual>(reader).SelectMany(visual => Glyphs(visual.Drawing))
                .Where(g => g.AdvanceWidths.Count >= 3 && g.FontRenderingEmSize >= 15).ToArray();
            Assert.NotEmpty(glyphs);
            Assert.Contains(glyphs, g => Math.Abs(g.AdvanceWidths[0] - 21.5) < .05 && Math.Abs(g.FontRenderingEmSize - 20) < .05);
        }
        view.SetTransparentTextMode(false);
        style.CharacterSpacing = 0;
        view.RefreshAppearance();

        static IEnumerable<GlyphRun> Glyphs(Drawing? drawing)
        {
            if (drawing is GlyphRunDrawing glyph) yield return glyph.GlyphRun;
            if (drawing is DrawingGroup group)
                foreach (var nested in group.Children.SelectMany(Glyphs)) yield return nested;
        }
    }

    private static void VerifyReaderToolbarLayout()
    {
        var chapter = new BookChapter("toolbar", "第261章 狼妖", 0,
            [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan("测试正文。")])]);
        var document = new BookDocument("测试", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var workspace = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(), new InMemorySession(document, chapter.Key), null!, new AppSettings())
            { CurrentDocument = document, CurrentChapter = chapter, CurrentPage = PageKind.Reader };
        var view = new ReaderView { DataContext = workspace };
        view.SetReadingMode(true);
        Layout(view, new Size(640, 400));
        var hiddenToolbar = (Border)view.FindName("ToolbarPanel");
        Assert.Equal(Visibility.Hidden, hiddenToolbar.Visibility);
        Assert.False(view.ToolbarVisible);
        var preparedMoreButton = (Button)view.FindName("ReaderMoreButton");
        Assert.NotNull(preparedMoreButton.Template);
        Assert.True(preparedMoreButton.ActualHeight > 0); // Layout happens before the first hover.
        Assert.NotNull(preparedMoreButton.ContextMenu);
        Assert.False(preparedMoreButton.ContextMenu.IsOpen); // Preparation never shows a native popup.
        view.ToolbarVisible = true;
        Layout(view, new Size(640, 400));
        var surface = (Border)view.FindName("ReaderBackground");
        var title = (TextBlock)view.FindName("ReaderChapterTitle");
        var left = (StackPanel)view.FindName("ReaderToolbarLeftControls");
        var right = (StackPanel)view.FindName("ReaderToolbarRightControls");
        Assert.InRange(surface.ActualWidth, 419, 421);
        AssertWindowControlsAndTitle();
        var titleText = new FormattedText(title.Text, System.Globalization.CultureInfo.InvariantCulture, title.FlowDirection,
            new Typeface(title.FontFamily, title.FontStyle, title.FontWeight, title.FontStretch), title.FontSize, Brushes.Black,
            VisualTreeHelper.GetDpi(title).PixelsPerDip);
        Assert.True(title.ActualWidth >= titleText.Width - 0.01); // Default title need not be truncated.
        Assert.Equal(Visibility.Visible, ((Button)view.FindName("ReadingModeButton")).Visibility);
        Assert.Equal(Visibility.Visible, ((Button)view.FindName("ReaderBookmarkButton")).Visibility);
        VerifyReadingModeIcons();
        var moreButton = (Button)view.FindName("ReaderMoreButton");
        Assert.Equal("查看选项", moreButton.ToolTip);
        Assert.IsType<Viewbox>(moreButton.Content); // A drawn menu icon, not font-dependent bullet characters.
        var windowControls = (StackPanel)view.FindName("ReaderWindowControls");
        Assert.All(windowControls.Children.Cast<UIElement>(), control => Assert.IsType<Button>(control));
        Assert.True(windowControls.Margin.Left >= 8); // Whitespace replaces the separator.
        VerifyMenuAndFullScreenState();
        view.UpdateMaximizeVisual(true);
        Assert.Equal("还原", ((Button)view.FindName("ReaderMaximizeButton")).ToolTip);
        Assert.Equal(Visibility.Collapsed, ((System.Windows.Shapes.Path)view.FindName("ReaderMaximizeTitleBar")).Visibility);
        view.UpdateMaximizeVisual(false);
        Assert.Equal("最大化", ((Button)view.FindName("ReaderMaximizeButton")).ToolTip);
        Assert.Equal(Visibility.Visible, ((System.Windows.Shapes.Path)view.FindName("ReaderMaximizeTitleBar")).Visibility);

        foreach (var size in new[] { new Size(700, 400), new Size(880, 500), new Size(1200, 600) })
        {
            Layout(view, size);
            AssertWindowControlsAndTitle();
        }
        workspace.CurrentChapter = chapter with { Title = "第261章 " + new string('长', 100) };
        Layout(view, new Size(640, 400));
        AssertWindowControlsAndTitle();
        view.SetSidePanelVisible(false);
        Layout(view, new Size(640, 400));
        AssertWindowControlsAndTitle();
        Layout(view, new Size(320, 240));
        AssertWindowControlsAndTitle();
        Layout(view, new Size(200, 180));
        Assert.Equal(Visibility.Collapsed, ((StackPanel)view.FindName("ReaderWindowControls")).Visibility);
        Assert.Equal(Visibility.Visible, ((Button)view.FindName("ReaderMoreButton")).Visibility);

        // The bottom bar must not clip the last page button as the sidebar narrows.
        view.SetSidePanelVisible(true);
        var footer = (Border)view.FindName("ReaderFooterPanel");
        foreach (var width in new[] { 640, 420, 320, 640 })
        {
            Layout(view, new Size(width, 400));
            var visibleButtons = FindAll<Button>(footer).Where(b => b.Visibility == Visibility.Visible).ToArray();
            Assert.Contains(visibleButtons, b => Equals(b.ToolTip, "上一页"));
            Assert.Contains(visibleButtons, b => Equals(b.ToolTip, "下一页"));
            foreach (var button in visibleButtons)
            {
                var leftEdge = button.TranslatePoint(default, footer).X;
                Assert.InRange(leftEdge, 0, footer.ActualWidth - button.ActualWidth + 0.01);
            }
            Assert.InRange(surface.ActualWidth, Math.Min(width - 140, 280), width);
        }
        Assert.InRange(surface.ActualWidth, 419, 421);

        void VerifyReadingModeIcons()
        {
            var button = (Button)view.FindName("ReadingModeButton");
            var box = Assert.IsType<Viewbox>(button.Content);
            var canvas = Assert.IsType<Canvas>(box.Child);
            var icon = (System.Windows.Shapes.Path)view.FindName("ReadingModeIcon");
            Assert.Equal(17, box.Width);
            Assert.Equal(17, box.Height);
            Assert.Equal(24, canvas.Width);
            Assert.Equal(24, canvas.Height);
            Assert.Equal(1.7, icon.StrokeThickness);
            Assert.Equal(PenLineCap.Round, icon.StrokeStartLineCap);
            Assert.Equal(PenLineCap.Round, icon.StrokeEndLineCap);
            var originalMode = workspace.Settings.Appearance.ViewMode;
            for (var index = 0; index < 3; index++)
            {
                var isPage = workspace.Settings.Appearance.ViewMode == ReaderViewMode.Page;
                Assert.Same(view.FindResource(isPage ? "PageReadingIconGeometry" : "ScrollReadingIconGeometry"), icon.Data);
                Assert.Equal(isPage ? new Rect(2, 3, 20, 18) : new Rect(3, 2, 18, 20), icon.Data.Bounds);
                Assert.Equal(isPage ? "当前：分页阅读；点击切换为滚动阅读" : "当前：滚动阅读；点击切换为分页阅读", button.ToolTip);
                var center = icon.TranslatePoint(new Point(12, 12), button);
                Assert.InRange(Math.Abs(center.X - button.ActualWidth / 2), 0, 0.01);
                Assert.InRange(Math.Abs(center.Y - button.ActualHeight / 2), 0, 0.01);
                var library = (Button)view.FindName("ReaderLibraryButton");
                var bookmark = (Button)view.FindName("ReaderBookmarkButton");
                Assert.True(library.TranslatePoint(new Point(), view).X < button.TranslatePoint(new Point(), view).X);
                Assert.True(button.TranslatePoint(new Point(), view).X < bookmark.TranslatePoint(new Point(), view).X);
                Assert.Equal(chapter.Key, workspace.CurrentChapter!.Key);
                if (index < 2)
                {
                    Await(workspace.ToggleReadingViewModeCommand.ExecuteAsync(null));
                    Layout(view, new Size(640, 400));
                }
            }
            Assert.Equal(originalMode, workspace.Settings.Appearance.ViewMode);
        }

        void AssertWindowControlsAndTitle()
        {
            foreach (var name in new[] { "ReaderMinimizeButton", "ReaderMaximizeButton", "ReaderCloseButton" })
            {
                var button = (Button)view.FindName(name);
                Assert.Equal(Visibility.Visible, button.Visibility);
                Assert.Equal(Visibility.Visible, ((StackPanel)view.FindName("ReaderWindowControls")).Visibility);
                var bounds = button.TransformToAncestor(surface.Parent as Visual ?? view).TransformBounds(new Rect(button.RenderSize));
                var surfaceBounds = surface.TransformToAncestor(surface.Parent as Visual ?? view).TransformBounds(new Rect(surface.RenderSize));
                Assert.True(bounds.Left >= surfaceBounds.Left && bounds.Right <= surfaceBounds.Right + 0.01);
                Assert.True(bounds.Width > 0 && bounds.Height > 0);
                var canvas = Assert.IsType<Canvas>(Assert.IsType<Viewbox>(button.Content).Child);
                Assert.Equal(16, canvas.Width);
                Assert.Equal(16, canvas.Height);
                var glyph = canvas.Children.OfType<System.Windows.Shapes.Path>().First();
                var glyphCenter = glyph.TranslatePoint(new Point(glyph.Data.Bounds.Left + glyph.Data.Bounds.Width / 2,
                    glyph.Data.Bounds.Top + glyph.Data.Bounds.Height / 2), button);
                Assert.InRange(Math.Abs(glyphCenter.Y - button.ActualHeight / 2), 0, 0.01);
            }
            Assert.Equal(Visibility.Visible, title.Visibility);
            var center = title.TranslatePoint(new Point(title.ActualWidth / 2, 0), surface).X;
            Assert.True(Math.Abs(center - surface.ActualWidth / 2) <= 0.01,
                $"Title at {center} (width={title.ActualWidth}, max={title.MaxWidth}), surface {surface.ActualWidth}, controls {left.ActualWidth}, {right.ActualWidth}.");
            var titleBounds = title.TransformToAncestor(surface.Parent as Visual ?? view).TransformBounds(new Rect(title.RenderSize));
            var leftBounds = left.TransformToAncestor(surface.Parent as Visual ?? view).TransformBounds(new Rect(left.RenderSize));
            var rightBounds = right.TransformToAncestor(surface.Parent as Visual ?? view).TransformBounds(new Rect(right.RenderSize));
            Assert.True(titleBounds.Left >= leftBounds.Right - 0.01);
            Assert.True(titleBounds.Right <= rightBounds.Left + 0.01);
        }

        void VerifyMenuAndFullScreenState()
        {
            var fullScreenButton = (Button)view.FindName("ReaderFullScreenButton");
            var icon = (System.Windows.Shapes.Path)view.FindName("ReaderFullScreenIcon");
            var normalGeometry = icon.Data.ToString();
            var menuFactory = typeof(ReaderView).GetMethod("GetReaderMoreMenu",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            ContextMenu BuildMenu() => (ContextMenu)menuFactory.Invoke(view, null)!;
            string[] Headers(ContextMenu menu) => menu.Items.OfType<MenuItem>().Select(item => (string)item.Header).ToArray();
            var menu = BuildMenu(); // Never open the popup or create a desktop Window.
            Assert.Same(preparedMoreButton.ContextMenu, menu);
            Assert.Same(menu, BuildMenu());
            Assert.False(menu.IsOpen);
            Assert.DoesNotContain("跳转阅读进度", Headers(menu));
            Assert.DoesNotContain("恢复正常阅读", Headers(menu));
            Assert.Contains("返回书架", Headers(menu));
            Assert.Contains("操作指南", Headers(menu));
            Assert.Contains("全屏阅读（F11）", Headers(menu));
            var readingDocument = ((FlowDocumentReader)view.FindName("Reader")).Document;
            workspace.IsFullScreen = true;
            Layout(view, new Size(880, 500));
            Assert.Equal("退出全屏（F11）", fullScreenButton.ToolTip);
            Assert.NotEqual(normalGeometry, icon.Data.ToString());
            Assert.Contains("退出全屏（F11）", Headers(BuildMenu()));
            Assert.Same(menu, BuildMenu());
            Assert.DoesNotContain("全屏阅读（F11）", Headers(BuildMenu()));
            workspace.Settings.Shortcuts.FullScreen = "Alt + F9";
            workspace.NotifyOperationHelpChanged();
            Layout(view, new Size(880, 500));
            Assert.Equal("退出全屏（Alt + F9）", fullScreenButton.ToolTip);
            Assert.Contains("退出全屏（Alt + F9）", Headers(BuildMenu()));
            workspace.IsFullScreen = false;
            Layout(view, new Size(640, 400));
            Assert.Equal("全屏阅读（Alt + F9）", fullScreenButton.ToolTip);
            Assert.Equal(normalGeometry, icon.Data.ToString());
            Assert.Same(readingDocument, ((FlowDocumentReader)view.FindName("Reader")).Document);
            Assert.Same(menu, BuildMenu());
            var pageItem = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Page"));
            var scrollItem = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Scroll"));
            Assert.Equal(workspace.Settings.Appearance.ViewMode == ReaderViewMode.Page, pageItem.IsChecked);
            Assert.Equal(workspace.Settings.Appearance.ViewMode == ReaderViewMode.Scroll, scrollItem.IsChecked);
            workspace.Settings.Shortcuts.TransparentTextMode = "Alt + T";
            Assert.Contains("纯文字透明模式（Alt + T）", Headers(BuildMenu()));
            ((Button)view.FindName("AutoReadButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains("暂停自动阅读", Headers(BuildMenu()));
            view.PauseAutoReading();
            Assert.Contains("开始自动阅读", Headers(BuildMenu()));
            AssertWindowControlsAndTitle();
        }
    }

    private static void VerifyDayNightThemes()
    {
        var chapter = new BookChapter("theme", "第267章 接亲（上）", 0,
            Enumerable.Range(0, 80).Select(index => new StyledBlock(StyledBlockKind.Paragraph,
                [new StyledTextSpan($"第{index}段，" + new string('文', 100))])).ToArray());
        var document = new BookDocument("配色测试", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var store = new MemorySettingsStore();
        var settings = new AppSettings();
        settings.Appearance.Theme = "Sepia";
        settings.Appearance.DarkTheme = true;
        var workspace = new WorkspaceViewModel(null!, null!, store, new InMemorySession(document, chapter.Key), null!, settings)
            { CurrentDocument = document, CurrentChapter = chapter, CurrentPage = PageKind.Reader };
        Assert.True(workspace.IsDarkTheme); // Startup must not silently normalize night back to day.
        var view = new ReaderView();
        // Application resource invalidation normally reaches registered Windows. Give this detached
        // tree an explicit resource owner so frozen-brush replacement is observable without a Window.
        view.Resources.MergedDictionaries.Add(Application.Current.Resources);
        view.DataContext = workspace;
        view.SetReadingMode(true);
        var size = new Size(880, 500);
        Layout(view, size);
        view.ToolbarVisible = true;
        Layout(view, size);
        var reader = (FlowDocumentReader)view.FindName("Reader");
        var readingDocument = reader.Document;
        var scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
        scroll.ScrollToVerticalOffset(scroll.ScrollableHeight / 2);
        Layout(view, size);
        var offset = CapturedOffset(view, chapter);
        var icon = (System.Windows.Shapes.Path)view.FindName("ReaderThemeIcon");
        var themeButton = (Button)view.FindName("ReaderThemeButton");
        Assert.Same(workspace.ToggleDarkThemeCommand, themeButton.Command);
        var sun = icon.Data.ToString();
        AssertPalette();

        // Changes to unrelated preferences and shortcut-only resets must retain the selected night palette.
        settings.Appearance.FontSize = 19;
        Await(workspace.ApplySettingsImmediatelyAsync());
        Layout(view, size);
        Assert.True(workspace.IsDarkTheme);
        AssertPalette();
        Await(workspace.RestoreDefaultsAsync(true));
        Layout(view, size);
        Assert.True(workspace.IsDarkTheme);
        AssertPalette();

        foreach (var theme in new[] { "Sepia", "Mist" })
        {
            settings.Appearance.Theme = theme;
            Await(workspace.ApplySettingsImmediatelyAsync());
            Layout(view, size);
            Assert.True(workspace.IsDarkTheme); // Selecting another base theme preserves the mode.
            AssertPalette();
            var before = CapturedOffset(view, chapter);
            Await(workspace.ToggleDarkThemeCommand.ExecuteAsync(null));
            Layout(view, size);
            Assert.Equal(theme, settings.Appearance.Theme);
            Assert.False(workspace.IsDarkTheme);
            Assert.NotEqual(sun, icon.Data.ToString());
            Assert.Equal("切换为黑夜模式（F10）", themeButton.ToolTip);
            AssertPalette();
            Assert.InRange(Math.Abs(CapturedOffset(view, chapter) - before), 0, 60);
            Await(workspace.ToggleDarkThemeCommand.ExecuteAsync(null));
            Layout(view, size);
            Assert.Equal(theme, settings.Appearance.Theme);
            Assert.True(workspace.IsDarkTheme);
            Assert.Equal(sun, icon.Data.ToString());
            Assert.Equal("切换为白天模式（F10）", themeButton.ToolTip);
            AssertPalette();
            Assert.InRange(Math.Abs(CapturedOffset(view, chapter) - before), 0, 60);
            var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(store.SavedJson!)!;
            var restarted = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(),
                new InMemorySession(document, chapter.Key), null!, restored);
            Assert.True(restarted.IsDarkTheme);
            Assert.Equal(theme, restored.Appearance.Theme);
            Assert.Equal(settings.Appearance.Background, restored.Appearance.Background);
        }
        Assert.Same(readingDocument, reader.Document); // Mode changes restyle, not rebuild/reset the chapter.
        Assert.True(CapturedOffset(view, chapter) > chapter.PlainText.Length / 4);
        Assert.True(offset > chapter.PlainText.Length / 4);
        settings.Shortcuts.ToggleTheme = "Alt + F9";
        workspace.NotifyOperationHelpChanged();
        Layout(view, size);
        Assert.Equal("切换为白天模式（Alt + F9）", themeButton.ToolTip);
        var settingsView = new SettingsView { DataContext = workspace };
        Layout(settingsView, new Size(880, 500));
        Assert.True(((CheckBox)settingsView.FindName("DarkThemeOption")).IsChecked);
        Assert.Contains("月亮按钮", workspace.OperationGuideText);
        Assert.Contains("Alt + F9", workspace.OperationGuideText);
        var settingsScroll = (ScrollViewer)settingsView.FindName("SettingsScroll");
        AssertColor(ReaderThemePalette.For(settings.Appearance).Surface, settingsScroll.Background);
        Await(workspace.RestoreDefaultsAsync(false));
        Layout(view, size);
        Assert.False(workspace.IsDarkTheme);
        Assert.Equal("Mist", settings.Appearance.Theme);
        AssertPalette();

        void AssertPalette()
        {
            var palette = ReaderThemePalette.For(settings.Appearance);
            var surface = (Border)view.FindName("ReaderBackground");
            var sidebar = (Border)view.FindName("SidePanel");
            AssertColor(palette.Background, surface.Background);
            AssertColor(palette.Background, ((Border)view.FindName("ToolbarPanel")).Background);
            AssertColor(palette.Background, ((Border)view.FindName("ReaderFooterPanel")).Background);
            AssertColor(palette.Foreground, reader.Document.Foreground);
            AssertColor(palette.SideBackground, sidebar.Background);
            AssertColor(palette.SearchBackground, ((Border)view.FindName("SideSearchSurface")).Background);
            AssertColor(palette.PrimaryText, icon.Stroke);
            AssertColor(palette.PrimaryText, ((System.Windows.Shapes.Path)view.FindName("ReadingModeIcon")).Stroke);
            AssertColor(settings.Appearance.DarkTheme ? palette.PrimaryText : palette.SecondaryText,
                ((TextBlock)view.FindName("ReaderChapterTitle")).Foreground);
            AssertColor(palette.SecondaryText, (Brush)Application.Current.FindResource("TextSecondaryBrush"));
            AssertColor(palette.NavigationSelection, (Brush)Application.Current.FindResource("NavigationSelectionBrush"));
            var list = (ListBox)view.FindName("ContentsList");
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(chapter);
            AssertColor(palette.SelectionOverlay, ((Border)item.Template.FindName("ItemSurface", item)).Background);
            AssertColor(palette.PrimaryText, FindAll<TextBlock>(item).Single(text => text.Text == chapter.Title).Foreground);
            var tab = FindAll<ToggleButton>(view).Single(button => Equals(button.Tag, "Contents"));
            AssertColor(palette.NavigationSelection, ((Border)tab.Template.FindName("TabSurface", tab)).Background);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(880, 500, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(view); // Render only the detached tree, without showing a Window.
            AssertPixel(surface.TranslatePoint(new Point(surface.ActualWidth - 3, surface.ActualHeight / 2), view), palette.Background);
            AssertPixel(sidebar.TranslatePoint(new Point(3, 160), view), palette.SideBackground);
            void AssertPixel(Point point, string hex)
            {
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect((int)point.X, (int)point.Y, 1, 1), pixel, 4, 0);
                var expected = (Color)ColorConverter.ConvertFromString(hex)!;
                Assert.Equal(new[] { expected.B, expected.G, expected.R, expected.A }, pixel);
            }
        }
        void AssertColor(string expected, Brush actual,
            [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(actual))] string? target = null)
        {
            var color = Assert.IsType<SolidColorBrush>(actual).Color;
            Assert.True(color == (Color)ColorConverter.ConvertFromString(expected)!,
                $"{settings.Appearance.Theme}/{settings.Appearance.DarkTheme}: {target} expected {expected}, got {color}");
        }
    }

    private static void VerifyReaderScrollbarAndTray()
    {
        var chapter = new BookChapter("scroll-style", "滚动条测试", 0,
            Enumerable.Range(0, 100).Select(index => new StyledBlock(StyledBlockKind.Paragraph,
                [new StyledTextSpan($"第{index}段 " + new string('文', 100))])).ToArray());
        var document = new BookDocument("测试", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var workspace = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(), new InMemorySession(document, chapter.Key), null!, new AppSettings())
            { CurrentChapter = chapter, CurrentDocument = document, CurrentPage = PageKind.Reader };
        var view = new ReaderView { DataContext = workspace };
        view.SetReadingMode(true);
        var size = new Size(640, 400);
        Layout(view, size);
        var reader = (FlowDocumentReader)view.FindName("Reader");
        VerifyBar();
        VerifyContentOnlyReader();
        for (var index = 0; index < 2; index++)
        {
            Await(workspace.ToggleReadingViewModeCommand.ExecuteAsync(null));
            Layout(view, size);
            VerifyContentOnlyReader();
            Await(workspace.ToggleReadingViewModeCommand.ExecuteAsync(null));
            Layout(view, size);
            VerifyContentOnlyReader();
            VerifyBar(); // Recreated internal templates must still use the directory scrollbar.
        }
        using (view.PreservePosition())
        {
            view.SetTransparentTextMode(true);
            Layout(view, size);
        }
        Layout(view, size);
        var scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
        Assert.Equal(ScrollBarVisibility.Hidden, scroll.VerticalScrollBarVisibility);
        Assert.All(FindAll<ScrollBar>(scroll), bar => Assert.Equal(Visibility.Collapsed, bar.Visibility));
        VerifyContentOnlyReader();
        using (view.PreservePosition()) view.SetTransparentTextMode(false);
        Layout(view, size);
        VerifyBar();
        VerifyContentOnlyReader();

        var calls = new int[7];
        Func<Task> show = () => { calls[0]++; return Task.CompletedTask; };
        Action disable = () => calls[1]++;
        Func<Task> guide = () => { calls[2]++; return Task.CompletedTask; };
        Action exit = () => calls[3]++;
        var factory = typeof(TrayService).GetMethod("CreateMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        Func<Task> matchFont = () => { calls[4]++; return Task.CompletedTask; };
        Func<Task> restore = () => { calls[5]++; return Task.CompletedTask; };
        Action pause = () => calls[6]++;
        using var menu = (System.Windows.Forms.ContextMenuStrip)factory.Invoke(null, [show, disable, guide, exit, matchFont, restore, pause])!;
        var items = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().ToArray();
        Assert.Equal(new[] { "显示 Yreader Match", "恢复正常阅读", "关闭点击穿透", "暂停自动阅读", "截图匹配排版", "操作指南", "退出" }, items.Select(item => item.Text));
        var tray = Assert.IsType<TrayMenu>(menu);
        tray.ApplyState(ReaderThemePalette.For(workspace.Settings.Appearance), false, false);
        Assert.False(items[2].Enabled);
        Assert.False(items[3].Enabled);
        items[2].PerformClick();
        items[3].PerformClick();
        Assert.All(calls, count => Assert.Equal(0, count));
        tray.ApplyState(ReaderThemePalette.For(workspace.Settings.Appearance), true, true);
        Assert.All(items, item => Assert.True(item.Enabled));
        foreach (var item in items) item.PerformClick(); // Detached menu only; callbacks just count.
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 1 }, calls);
        Assert.False(menu.Visible);
        Assert.Contains("托盘“暂停自动阅读”", workspace.OperationGuideText);
        Assert.Contains("按原图", workspace.OperationGuideText);
        Assert.Contains("托盘图标 → 恢复正常阅读", workspace.OperationGuideText);

        void VerifyContentOnlyReader()
        {
            // Native navigation/mode/zoom controls must not exist, even if they are currently hidden.
            Assert.DoesNotContain(FindAll<ButtonBase>(reader), button => !InsideScrollBar(button));
            Assert.Empty(FindAll<Slider>(reader));
            Assert.Empty(FindAll<ToolBar>(reader));
            var host = Assert.IsAssignableFrom<Decorator>(reader.Template.FindName("PART_ContentHost", reader));
            Assert.NotNull(host.Child);
            Assert.InRange(Math.Abs(host.ActualHeight - reader.ActualHeight), 0, 0.01);
            Assert.InRange(Math.Abs(host.ActualWidth - reader.ActualWidth), 0, 0.01);
            Assert.Equal(new Thickness(0), reader.Margin);
            bool InsideScrollBar(DependencyObject child)
            {
                for (var parent = VisualTreeHelper.GetParent(child); parent is not null && parent != reader;
                     parent = VisualTreeHelper.GetParent(parent))
                    if (parent is ScrollBar) return true; // Track paging buttons belong to the intended subtle scrollbar.
                return false;
            }
        }

        void VerifyBar()
        {
            var viewer = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
            Assert.Same(view.FindResource("ContentsScrollViewer"), viewer.Style);
            Assert.Equal(ScrollBarVisibility.Auto, viewer.VerticalScrollBarVisibility);
            var bar = FindAll<ScrollBar>(viewer).Single(item => item.Orientation == Orientation.Vertical);
            Assert.Equal(Visibility.Visible, bar.Visibility);
            Assert.Same(view.FindResource("SideScrollBar"), bar.Style);
            var track = Assert.IsType<Yreader.App.Controls.MinimumThumbTrack>(bar.Template.FindName("PART_Track", bar));
            var thumb = track.Thumb;
            var border = (Border)thumb.Template.FindName("ScrollThumb", thumb);
            Assert.Equal(4, border.Width);
            Assert.True(thumb.ActualWidth > border.ActualWidth, $"Thumb hit width {thumb.ActualWidth}, visible width {border.ActualWidth}");
            var expected = Math.Max(20, track.ActualHeight * viewer.ViewportHeight / viewer.ExtentHeight);
            Assert.InRange(Math.Abs(thumb.ActualHeight - expected), 0, 0.01);
            var surface = (Border)view.FindName("ReaderBackground");
            var bounds = bar.TransformToAncestor(surface).TransformBounds(new Rect(bar.RenderSize));
            Assert.True(bounds.Top >= 0 && bounds.Bottom <= surface.ActualHeight + 0.01,
                $"Reader bar bounds {bounds}, reader surface height {surface.ActualHeight}; " +
                string.Join("; ", FindAll<FrameworkElement>(surface).Where(element => element is ScrollViewer or FlowDocumentScrollViewer or FlowDocumentReader)
                    .Select(element => $"{element.GetType().Name} {element.Name}: actual={element.RenderSize}, desired={element.DesiredSize}, min={element.MinHeight}, margin={element.Margin}")));
            viewer.ScrollToTop();
            Layout(view, size);
            var travel = track.ActualHeight - thumb.ActualHeight;
            thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            thumb.RaiseEvent(new DragDeltaEventArgs(0, travel / 2) { RoutedEvent = Thumb.DragDeltaEvent });
            thumb.RaiseEvent(new DragCompletedEventArgs(0, travel / 2, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Layout(view, size);
            Assert.InRange(Math.Abs(viewer.VerticalOffset - viewer.ScrollableHeight / 2), 0, 1);
        }
    }

    private static Yreader.App.MainWindow CreateHiddenHost(WorkspaceViewModel workspace, bool withModes = false)
    {
        // Use only a never-shown fixture HWND. Detach app startup so this cannot register
        // hotkeys, show a tray icon, change user focus, or touch the user's reader instance.
        var host = new Yreader.App.MainWindow(workspace) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 80 };
        var hostType = typeof(Yreader.App.MainWindow);
        var sourceInitialized = hostType.GetMethod("OnSourceInitialized", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)!;
        host.SourceInitialized -= (EventHandler)sourceInitialized.CreateDelegate(typeof(EventHandler), host);
        if (withModes)
            hostType.GetField("_modes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(host, new WindowModeController(host, workspace, new MonitorService(host), null!));
        var handle = new System.Windows.Interop.WindowInteropHelper(host).EnsureHandle();
        var hookMethod = hostType.GetMethod("WindowMessageHook", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        System.Windows.Interop.HwndSource.FromHwnd(handle).AddHook(
            (System.Windows.Interop.HwndSourceHook)hookMethod.CreateDelegate(typeof(System.Windows.Interop.HwndSourceHook), host));
        host.Visibility = Visibility.Hidden; // Participate in layout while keeping the native window hidden.
        System.Windows.Interop.HwndSource.FromHwnd(handle).RootVisual = host;
        return host;
    }

    private static void CloseHiddenHost(Yreader.App.MainWindow host)
    {
        var type = typeof(Yreader.App.MainWindow);
        var method = type.GetMethod("OnClosed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)!;
        host.Closed -= (EventHandler)method.CreateDelegate(typeof(EventHandler), host);
        type.GetField("_allowClose", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(host, true);
        host.Close();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetClassLongW")]
    private static extern uint GetClassLong(IntPtr handle, int index);

    private static void VerifyTrayFrame()
    {
        static Task Ready() => Task.CompletedTask;
        using var tray = new TrayMenu(Ready, () => { }, Ready, () => { }, Ready, Ready, () => { });
        tray.SetLogo(System.Drawing.SystemIcons.Application);
        var palette = ReaderThemePalette.For(new AppSettings().Appearance);
        tray.ApplyState(palette, false, false);
        tray.PerformLayout();
        var renderer = tray.Renderer;
        var bounds = tray.Bounds;
        const int classStyle = -26;
        const uint dropShadow = 0x00020000;
        Assert.Equal(0u, GetClassLong(tray.Handle, classStyle) & dropShadow);
        Assert.False(tray.DropShadowEnabled, "Only the border inside the menu should be drawn.");
        tray.ApplyState(palette, true, true);
        Assert.Same(renderer, tray.Renderer);
        Assert.Equal(bounds, tray.Bounds);
    }

    private static void VerifySearchSubmission()
    {
        var root = Path.Combine(Path.GetTempPath(), $"yreader-search-{Guid.NewGuid():N}");
        var paths = new DataPathProvider(root, root);
        paths.EnsureWritable();
        Await(new SqliteReadingRepository(paths).InitializeAsync());
        var index = new SqliteTextIndexService(paths);
        var chapter = new BookChapter("mountain", "第一章　山路", 0,
            [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan("山间有条小路，沿着溪水走下去就能到车站。")])]);
        var document = new BookDocument("山间来信", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var book = new BookRecord(Guid.NewGuid(), "fixture.txt", document.Title, BookFormat.Txt, 42,
            DateTimeOffset.UtcNow, null, DateTimeOffset.UtcNow, null, ReadingStatus.Reading, 0, true);
        Await(index.IndexAsync(book.Id, document));
        var workspace = new WorkspaceViewModel(null!, index, new MemorySettingsStore(),
            new InMemorySession(document, chapter.Key), null!, new AppSettings())
            { CurrentBook = book, CurrentDocument = document, CurrentChapter = chapter, CurrentPage = PageKind.Reader };
        var view = new ReaderView { DataContext = workspace };
        var size = new Size(970, 550);
        view.SetReadingMode(true);
        Layout(view, size);
        var button = (Button)view.FindName("SideSearchButton");
        var input = (TextBox)view.FindName("SideSearchInput");
        var panel = (Grid)view.FindName("SearchPanel");
        void ClickSearch()
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Await(workspace.SearchCommand.ExecutionTask ?? Task.CompletedTask);
            Layout(view, size);
            Assert.True(view.SidePanelVisible, "Clicking the active search tab must keep the sidebar open.");
            Assert.Equal(Visibility.Visible, panel.Visibility);
        }
        ClickSearch();
        var placeholder = Assert.Single(FindAll<TextBlock>(panel), text => text.Text == "搜索正文");
        Assert.Equal(Visibility.Visible, placeholder.Visibility);

        // During IME composition the editor already displays pinyin while WPF defers
        // updating the source. Reproduce that split without changing the system IME.
        var normalBinding = input.GetBindingExpression(TextBox.TextProperty)!.ParentBinding;
        input.SetBinding(TextBox.TextProperty, new System.Windows.Data.Binding(nameof(workspace.SearchQuery))
            { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.Explicit });
        input.SetCurrentValue(TextBox.TextProperty, "an'na");
        Layout(view, size);
        Assert.Empty(workspace.SearchQuery);
        Assert.Equal("an'na", input.Text);
        CaptureLayout(view, "search-composition", 2, new Size(((ColumnDefinition)view.FindName("SideColumn")).ActualWidth, 164));
        Assert.Equal(Visibility.Collapsed, placeholder.Visibility);
        input.SetCurrentValue(TextBox.TextProperty, string.Empty);
        Layout(view, size);
        Assert.Equal(Visibility.Visible, placeholder.Visibility);

        input.SetBinding(TextBox.TextProperty, normalBinding);
        input.SetCurrentValue(TextBox.TextProperty, "去");
        ClickSearch();
        Assert.Equal(Visibility.Collapsed, placeholder.Visibility);
        var result = Assert.Single(workspace.SearchResults);
        Assert.Contains("去", result.Context);
        var open = Assert.Single(FindAll<Button>(panel), item => Equals(item.CommandParameter, result));
        Assert.Same(workspace.OpenSearchResultCommand, open.Command);
        Await(workspace.OpenSearchResultCommand.ExecuteAsync(result));
        Assert.Equal(chapter.PlainText.IndexOf('去'), workspace.CurrentLocator!.CharacterOffset);
        var clear = Assert.Single(FindAll<Button>(panel), item => Equals(item.ToolTip, "清除搜索"));
        var cross = Assert.IsType<System.Windows.Shapes.Path>(clear.Content);
        var center = cross.TranslatePoint(new Point(cross.ActualWidth / 2, cross.ActualHeight / 2), clear);
        Assert.InRange(Math.Abs(clear.ActualHeight / 2 - center.Y), 0, .5);
        Assert.InRange(Math.Abs(clear.ActualWidth / 2 - center.X), 0, .5);
        CaptureLayout(view, "search-sidebar", 2, new Size(((ColumnDefinition)view.FindName("SideColumn")).ActualWidth, 286));
        var header = Assert.Single(FindAll<ToggleButton>(panel), item => item.DataContext is System.Windows.Data.CollectionViewGroup);
        var excerpts = Assert.Single(FindAll<ItemsPresenter>(header.Parent));
        header.IsChecked = false;
        Layout(view, size);
        Assert.Equal(Visibility.Collapsed, excerpts.Visibility);
        header.IsChecked = true;
        Layout(view, size);
        Assert.Equal(Visibility.Visible, excerpts.Visibility);
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(view, size);
        Assert.Empty(input.Text);
        Assert.Equal(Visibility.Visible, placeholder.Visibility);
        Assert.Empty(workspace.SearchResults);
        Assert.Equal(Visibility.Collapsed, clear.Visibility);
        ClickSearch();
        input.SetCurrentValue(TextBox.TextProperty, "小路");
        using (var source = new System.Windows.Interop.HwndSource(
            new System.Windows.Interop.HwndSourceParameters("search-key-test") { WindowStyle = 0, Width = 1, Height = 1 }))
        {
            var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source,
                0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent };
            input.RaiseEvent(key);
            Assert.True(key.Handled);
            Await(workspace.SearchCommand.ExecutionTask!);
            Assert.Equal(chapter.PlainText.IndexOf("小路", StringComparison.Ordinal), Assert.Single(workspace.SearchResults).CharacterOffset);
        }
        var inline = Assert.Single(FindAll<Button>(panel), item => Equals(item.ToolTip, "搜索"));
        Assert.Same(workspace.SearchCommand, inline.Command);
        input.SetCurrentValue(TextBox.TextProperty, "车站");
        inline.Command.Execute(null);
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Await(workspace.SearchCommand.ExecutionTask!);
        Assert.Empty(workspace.SearchResults);
        input.SetCurrentValue(TextBox.TextProperty, "不存在的关键词");
        ClickSearch();
        Assert.Empty(workspace.SearchResults);
        Assert.Contains(FindAll<TextBlock>(panel), item => item.Text.Contains("未找到") && item.Visibility == Visibility.Visible);
    }

    private static void VerifyFullScreenViewport()
    {
        var chapter = new BookChapter("one", "第一章　山路", 0,
            Enumerable.Range(0, 32).Select(i => new StyledBlock(StyledBlockKind.Paragraph,
                [new StyledTextSpan($"第{i + 1}段　清晨的山谷里还有薄雾。我们沿着溪水走下去，远处传来了列车的汽笛声。河对岸，站台上的灯刚刚熄灭。")])).ToArray());
        var book = new BookDocument("山间来信", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var settings = new AppSettings();
        settings.Appearance.ViewMode = ReaderViewMode.Page;
        var workspace = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(),
            new InMemorySession(book, chapter.Key), null!, settings)
            { CurrentDocument = book, CurrentChapter = chapter, CurrentPage = PageKind.Reader };
        var view = new ReaderView { DataContext = workspace };
        var size = new Size(1440, 900);
        view.SetReadingMode(true);
        Layout(view, size);
        view.SetSidePanelVisible(false);
        var reader = (FlowDocumentReader)view.FindName("Reader");
        var normalHeight = reader.ActualHeight;
        workspace.IsFullScreen = true;
        foreach (var visible in new[] { false, true })
        {
            view.ToolbarVisible = visible;
            Layout(view, size);
            Assert.Equal(size.Height, reader.ActualHeight);
            Assert.Equal(size.Width, reader.ActualWidth);
            if (!visible) CaptureLayout(view, "reader-fullscreen");
            else Assert.Equal(48, ((Border)view.FindName("ReaderFooterPanel")).ActualHeight);
        }
        workspace.IsFullScreen = false;
        Layout(view, size);
        Assert.Equal(normalHeight, reader.ActualHeight);
    }

    private static void VerifyFullScreenWindow()
    {
        var chapter = new BookChapter("one", "正文", 0,
            [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan("全屏测试")])]);
        var document = new BookDocument("测试", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var workspace = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(),
            new InMemorySession(document, chapter.Key), null!, new AppSettings())
            { CurrentPage = PageKind.Reader, CurrentDocument = document, CurrentChapter = chapter };
        var host = CreateHiddenHost(workspace);
        try
        {
            host.SetChromeVisible(false);
            Layout(host, new Size(host.Width, host.Height));
            var handle = new System.Windows.Interop.WindowInteropHelper(host).Handle;
            var screen = System.Windows.Forms.Screen.FromHandle(handle);
            var modes = new WindowModeController(host, workspace, new MonitorService(host), null!);
            var previousTopmost = host.Topmost;
            var previousPanel = host.ReaderSidePanelVisible;
            var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(host);
            Assert.True(GetWindowRect(handle, out var previousBounds));
            var previousCorners = chrome.CornerRadius;
            var previousResizeBorder = chrome.ResizeBorderThickness;
            modes.ToggleFullScreen();
            Assert.True(workspace.IsFullScreen);
            Assert.True(GetWindowRect(handle, out var bounds));
            Assert.Equal(screen.Bounds, System.Drawing.Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
            Assert.Equal(new CornerRadius(0), chrome.CornerRadius);
            Assert.Equal(new Thickness(0), chrome.ResizeBorderThickness);
            modes.ToggleFullScreen();
            Assert.False(workspace.IsFullScreen);
            Assert.Equal(previousCorners, chrome.CornerRadius);
            Assert.Equal(previousResizeBorder, chrome.ResizeBorderThickness);
            Assert.True(GetWindowRect(handle, out var restoredBounds));
            Assert.Equal(previousBounds, restoredBounds);
            Assert.Equal(previousTopmost, host.Topmost);
            Assert.Equal(previousPanel, host.ReaderSidePanelVisible);
        }
        finally { CloseHiddenHost(host); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out NativeBounds bounds);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeBounds { public int Left, Top, Right, Bottom; }

    private static void CaptureLayout(FrameworkElement frame, string name, int scale = 1, Size? size = null)
    {
        if (Environment.GetEnvironmentVariable("YREADER_QA_OUTPUT") is not { Length: > 0 } output) return;
        var area = size ?? frame.RenderSize;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(area.Width * scale),
            (int)(area.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, name + ".png"));
        encoder.Save(file);
    }

    private static void VerifySearchResults()
    {
        var chapter = new BookChapter("start", "第一章", 0,
            [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan("穿过山谷。")])]);
        var book = new BookDocument("测试", BookFormat.Txt, [chapter], 5);
        var workspace = new WorkspaceViewModel(null!, null!, new MemorySettingsStore(),
            new InMemorySession(book, chapter.Key), null!, new AppSettings())
            { CurrentDocument = book, CurrentChapter = chapter, CurrentPage = PageKind.Reader, SearchQuery = "山谷" };
        var view = new ReaderView { DataContext = workspace };
        view.SetReadingMode(true);
        view.ToggleAuxiliaryPanel("Search");
        var panel = (Grid)view.FindName("SearchPanel");
        foreach (var context in new[] { "穿过山谷。", "山谷的另一端。" })
        {
            workspace.SearchResults.Clear();
            workspace.SearchResults.Add(new SearchResult(Guid.Empty, chapter.Key, chapter.Title, 0, context, .2));
            Layout(view, new Size(640, 400));
            // A WPF TextBlock with formatted runs may leave its plain Text property empty.
            // Compare the content the user sees, including both sides of the highlighted match.
            var result = Assert.Single(FindAll<TextBlock>(panel), block =>
                string.Concat(block.Inlines.OfType<Run>().Select(run => run.Text)) == context);
            Assert.True(result.ActualHeight > 0 && result.ActualWidth > 0);
            Assert.Contains(result.Inlines.OfType<Run>(), run => run.Text == "山谷" && run.FontWeight == FontWeights.SemiBold);
        }
        FindAll<Button>(panel).Single(button => Equals(button.ToolTip, "清除搜索"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(workspace.SearchQuery);
        Assert.Empty(workspace.SearchResults);
    }

    private static void VerifySectionLinks(UserControl page, string section, string linksName, string scrollName)
    {
        var scroll = (ScrollViewer)page.FindName(scrollName);
        var buttons = ((Panel)page.FindName(linksName)).Children.OfType<Button>().ToArray();
        foreach (var width in new[] { 640, 420 })
        {
            var size = new Size(width, 358);
            Layout(page, size);
            // The visible captions shorten at narrow widths. The accessible names stay the same.
            var link = buttons.Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == section);
            var heading = FindAll<TextBlock>(scroll).Single(text => text.Text == section);
            Assert.True(heading.TranslatePoint(default, scroll).Y > scroll.ViewportHeight);
            link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(page, size);
            Assert.True(scroll.VerticalOffset > 0);
            Assert.InRange(heading.TranslatePoint(default, scroll).Y, -1, 40);
            buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(page, size);
            Assert.InRange(scroll.VerticalOffset, 0, 1);
        }
    }

    private static void VerifyShelfFilters(LibraryView shelf, BookRecord first)
    {
        var size = new Size(420, 358);
        Layout(shelf, size);
        var list = (ListBox)shelf.FindName("BookList");
        var search = (TextBox)shelf.FindName("TitleSearch");
        var filter = Find<ComboBox>(shelf)!;
        var clear = (Button)shelf.FindName("ClearTitle");
        filter.SetCurrentValue(Selector.SelectedValueProperty, "TXT");
        search.SetCurrentValue(TextBox.TextProperty, first.Title);
        Layout(shelf, size);
        Assert.Same(first, Assert.Single(list.Items.Cast<BookRecord>()));
        Assert.Equal(Visibility.Visible, clear.Visibility);
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(shelf, size);
        Assert.Empty(search.Text);
        Assert.Equal("TXT", filter.SelectedValue);
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(Visibility.Collapsed, clear.Visibility);

        search.SetCurrentValue(TextBox.TextProperty, first.Title);
        filter.SetCurrentValue(Selector.SelectedValueProperty, "EPUB");
        Layout(shelf, size);
        Assert.Empty(list.Items);
        var reset = FindAll<Button>(shelf).Single(button => Equals(button.Content, "清除搜索和筛选"));
        Assert.True(reset.ActualWidth > 0);
        reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(shelf, size);
        Assert.Empty(search.Text);
        Assert.Equal("全部", filter.SelectedValue);
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(Visibility.Visible, list.Visibility);
    }

    private static void VerifyShelfAction(LibraryView shelf, BookRecord book, System.Windows.Input.ICommand expected)
    {
        var list = (ListBox)shelf.FindName("BookList");
        foreach (var width in new[] { 640, 320 })
        {
            Layout(shelf, new Size(width, 358));
            var row = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromItem(book));
            var action = FindAll<Button>(row).Single(button => ReferenceEquals(button.CommandParameter, book));
            Assert.Same(expected, action.Command);
            Assert.True(action.IsEnabled && action.ActualWidth > 0);
            var title = FindAll<TextBlock>(row).Single(text => text.Text == book.Title);
            Assert.True(title.ActualWidth > 0);
            var left = action.TranslatePoint(default, shelf).X;
            Assert.InRange(left, title.TranslatePoint(default, shelf).X + title.ActualWidth, width - action.ActualWidth);
        }
    }

    private static void VerifyShelfPrivacy(WorkspaceViewModel workspace)
    {
        // Reuse the isolated fixture. No Show(), application startup, global keys or tray registration.
        var window = new Yreader.App.MainWindow(workspace);
        var frame = (FrameworkElement)window.Content;
        var size = new Size(1120, 700);
        Layout(frame, size);
        var library = FindAll<LibraryView>(frame).Single();
        var setting = FindAll<SettingsView>(frame).Single();
        var toggle = (CheckBox)setting.FindName("ShowCoversOption");
        var art = (Image)library.FindName("ShelfArt");
        var list = (ListBox)library.FindName("BookList");
        var artOption = workspace.Settings.Appearance.ShowChapterArt;
        var count = workspace.FilteredBooks.Count;
        Assert.True(count >= 2);
        Assert.False(workspace.Settings.ShowBookCovers);
        Assert.Equal(Visibility.Collapsed, art.Visibility);
        Assert.Contains(FindAll<TextBlock>(list), t => t.Text == workspace.FilteredBooks[0].Title);
        Assert.DoesNotContain(FindAll<ShelfCover>(list), c => c.Visibility == Visibility.Visible);
        Capture("shelf-private");

        Await(workspace.NavigateCommand.ExecuteAsync("Settings"));
        Layout(frame, size);
        Assert.False(toggle.IsChecked);
        Capture("settings");
        var click = (System.Windows.Automation.Provider.IToggleProvider)
            new System.Windows.Automation.Peers.CheckBoxAutomationPeer(toggle);
        click.Toggle();
        Layout(frame, size);
        Assert.True(workspace.Settings.ShowBookCovers, "Enabling the cover switch must update the shelf before leaving Settings.");
        Await(workspace.NavigateCommand.ExecuteAsync("Library"));
        Layout(frame, size);
        Capture("shelf-illustrated");
        Assert.True(art.Visibility == Visibility.Visible,
            $"Art hidden at {library.ActualWidth}x{library.ActualHeight}, covers={workspace.ShowBookCovers}, tooltip={((Button)library.FindName("ToggleCovers")).ToolTip}, grid={workspace.LibraryGridView}");
        Assert.Contains(FindAll<ShelfCover>(list), c => c.Visibility == Visibility.Visible && c.ActualWidth > 0);
        Await(workspace.ToggleDarkThemeCommand.ExecuteAsync(null));
        Layout(frame, size);
        Capture("shelf-night");
        Await(workspace.SetLibraryLayoutCommand.ExecuteAsync("List"));
        Layout(frame, size);
        Assert.False(workspace.LibraryGridView);
        Assert.Contains(FindAll<ShelfCover>(list), c => c.Visibility == Visibility.Visible && c.ActualWidth > 0);
        Await(workspace.SetLibraryLayoutCommand.ExecuteAsync("Grid"));
        Layout(frame, size);
        Assert.True(workspace.LibraryGridView);
        ((Button)library.FindName("ToggleCovers")).Command.Execute(null);
        Layout(frame, size);
        Assert.False(workspace.Settings.ShowBookCovers);
        Assert.False(toggle.IsChecked);
        Assert.Equal(Visibility.Collapsed, art.Visibility);
        Assert.DoesNotContain(FindAll<ShelfCover>(list), c => c.Visibility == Visibility.Visible);
        Assert.Equal(artOption, workspace.Settings.Appearance.ShowChapterArt);
        Assert.Equal(count, workspace.FilteredBooks.Count);
        Capture("shelf-private-night");
        Assert.True(workspace.LibraryGridView); // Privacy temporarily overrides, but preserves, the layout.
        Await(workspace.SelectShelfSectionCommand.ExecuteAsync("最近阅读"));
        Layout(frame, size);
        Assert.Equal(2, workspace.FilteredBooks.Count);
        Assert.DoesNotContain(FindAll<ShelfCover>(list), c => c.Visibility == Visibility.Visible);
        Await(workspace.AddBookmarkCommand.ExecuteAsync(null));
        Await(workspace.SelectShelfSectionCommand.ExecuteAsync("书签"));
        Layout(frame, size);
        var bookmarks = (ListBox)library.FindName("BookmarkList");
        Assert.Single(workspace.ShelfBookmarks);
        Assert.Equal(Visibility.Visible, bookmarks.Visibility);
        Assert.DoesNotContain(FindAll<ShelfCover>(bookmarks), c => c.Visibility == Visibility.Visible);
        Await(workspace.SelectShelfSectionCommand.ExecuteAsync("书架"));
        Layout(frame, size);
        Assert.Equal(count, workspace.FilteredBooks.Count);
        Await(workspace.NavigateCommand.ExecuteAsync("Guide"));
        Layout(frame, size);
        Capture("guide-night");
        Await(workspace.ToggleDarkThemeCommand.ExecuteAsync(null));
        Await(workspace.NavigateCommand.ExecuteAsync("Library"));


        void Capture(string name) => CaptureLayout(frame, name);
    }

    private static void VerifyReadingRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), $"yreader-resume-{Guid.NewGuid():N}");
        var paths = new DataPathProvider(root, root);
        paths.EnsureWritable();
        var repository = new SqliteReadingRepository(paths);
        Await(repository.InitializeAsync());
        var store = new AtomicJsonSettingsStore(paths);
        var parser = new TextBookParser();

        WorkspaceViewModel Start()
        {
            var load = store.LoadAsync();
            Await(load);
            var workspace = new WorkspaceViewModel(repository, new NoOpIndex(), store, new ReaderSession(parser, repository),
                new LibraryImportService(repository, parser), load.GetAwaiter().GetResult());
            Await(workspace.InitializeAsync());
            return workspace;
        }

        static void Exit(Yreader.App.MainWindow host)
        {
            var type = typeof(Yreader.App.MainWindow);
            var method = type.GetMethod("OnClosed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)!;
            host.Closed -= (EventHandler)method.CreateDelegate(typeof(EventHandler), host);
            var closed = new TaskCompletionSource();
            host.Closed += (_, _) => closed.TrySetResult();
            host.Close();
            Await(closed.Task.WaitAsync(TimeSpan.FromSeconds(6)));
        }

        var first = Start();
        Assert.Equal(PageKind.Library, first.CurrentPage);
        var path = Path.Combine(root, "山间来信.txt");
        File.WriteAllText(path, "第一章 出发\n清晨出发。\n第二章 归途\n" +
            string.Join("\n", Enumerable.Range(1, 90).Select(i => $"我们沿着山路向前走，远处传来了第{i}声汽笛。")));
        Await(first.ImportPathsAsync([path]));
        var book = Assert.Single(first.Books);
        first.Settings.Appearance.FontSize = 21;
        first.Settings.Appearance.SingleLine = true;
        first.Settings.Appearance.CharacterSpacing = 1;
        first.Settings.Appearance.TextOpacity = .65;
        first.Settings.Appearance.FontFamily = "Microsoft YaHei";
        first.Settings.FirstUse.TransparentModeExplained = true;
        var window = CreateHiddenHost(first);
        Await(first.OpenBookCommand.ExecuteAsync(book));
        var chapter = first.CurrentDocument!.Chapters.Last();
        Await(first.SelectChapterCommand.ExecuteAsync(chapter));
        Layout(window, new Size(window.Width, window.Height));
        Await(window.RequestTransparentTextModeAsync());
        window.Left = 185;
        window.Top = 150;
        window.Width = 410;
        window.Height = 86;
        window.Topmost = true;
        Layout(window, new Size(410, 86));
        var view = (ReaderView)window.FindName("ReaderContent");
        var scroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>((FlowDocumentReader)view.FindName("Reader"))!)!;
        scroll.ScrollToVerticalOffset(scroll.ScrollableHeight / 2);
        Layout(window, new Size(410, 86));
        var offset = view.CurrentCharacterOffset;
        Assert.True(offset > 100);
        Exit(window); // Exit before the normal two-second progress timer can fire.

        var resumed = Start();
        Assert.Equal(PageKind.Reader, resumed.CurrentPage);
        Assert.Equal(book.Id, resumed.CurrentBook!.Id);
        Assert.Equal(chapter.Key, resumed.CurrentChapter!.Key);
        Assert.Equal(offset, resumed.CurrentLocator!.CharacterOffset);
        var strip = CreateHiddenHost(resumed);
        Layout(strip, new Size(strip.Width, strip.Height));
        var stripView = (ReaderView)strip.FindName("ReaderContent");
        Assert.Equal(new Rect(185, 150, 410, 86), new Rect(strip.Left, strip.Top, strip.Width, strip.Height));
        Assert.False(strip.ChromeVisible);
        Assert.False(strip.ReaderSidePanelVisible);
        Assert.False(strip.ReaderToolbarVisible);
        Assert.True(strip.Topmost);
        Assert.Equal(0, ((RowDefinition)stripView.FindName("TopChromeRow")).Height.Value);
        var reader = (FlowDocumentReader)stripView.FindName("Reader");
        Assert.Equal(21, reader.Document.FontSize);
        Assert.Equal(1, resumed.Settings.Appearance.CharacterSpacing);
        Assert.Equal("Microsoft YaHei", resumed.Settings.Appearance.FontFamily);
        Assert.Equal(.65, resumed.Settings.Appearance.TextOpacity);
        var restoredScroll = Find<ScrollViewer>(Find<FlowDocumentScrollViewer>(reader)!)!;
        Assert.True(restoredScroll.VerticalOffset > 0);
        Assert.False(stripView.IsAutoReading);
        Assert.Equal(reader.Document.LineHeight, reader.Height);
        Assert.Equal(offset, stripView.CurrentCharacterOffset);
        Assert.False(strip.IsIntroductionOpen);
        Await(strip.RequestTransparentTextModeAsync());
        strip.Topmost = false;
        strip.SetReaderSidePanelVisible(false);
        strip.Width = 760;
        strip.Height = 440;
        Await(resumed.SetReadingViewModeAsync(ReaderViewMode.Page));
        Layout(strip, new Size(760, 440));
        Exit(strip);

        var normal = Start();
        Assert.Equal(PageKind.Reader, normal.CurrentPage);
        var normalWindow = CreateHiddenHost(normal, withModes: true);
        Layout(normalWindow, new Size(normalWindow.Width, normalWindow.Height));
        var normalView = (ReaderView)normalWindow.FindName("ReaderContent");
        Assert.Equal(new Size(760, 440), new Size(normalWindow.Width, normalWindow.Height));
        Assert.False(normalWindow.ReaderSidePanelVisible);
        Assert.False(normalWindow.Topmost);
        Assert.False(normalWindow.ChromeVisible);
        Assert.Equal(48, ((RowDefinition)normalView.FindName("TopChromeRow")).Height.Value);
        Assert.Equal(FlowDocumentReaderViewingMode.Page, ((FlowDocumentReader)normalView.FindName("Reader")).ViewingMode);
        normalView.ToggleAuxiliaryPanel("Bookmarks");
        ((ColumnDefinition)normalView.FindName("SideColumn")).Width = new GridLength(264);
        Layout(normalWindow, new Size(760, 440));
        normalWindow.ToggleFullScreen();
        Assert.True(normal.IsFullScreen);
        Exit(normalWindow);

        var full = Start();
        var fullWindow = CreateHiddenHost(full, withModes: true);
        Layout(fullWindow, new Size(fullWindow.Width, fullWindow.Height));
        Assert.True(full.IsFullScreen);
        Assert.False(fullWindow.ReaderSidePanelVisible);
        Assert.True(fullWindow.Topmost);
        fullWindow.ToggleFullScreen();
        Layout(fullWindow, new Size(fullWindow.Width, fullWindow.Height));
        Assert.True(fullWindow.ReaderSidePanelVisible);
        Assert.False(fullWindow.Topmost);
        Assert.Equal(new Size(760, 440), new Size(fullWindow.Width, fullWindow.Height));
        var fullView = (ReaderView)fullWindow.FindName("ReaderContent");
        Assert.Equal(264, ((ColumnDefinition)fullView.FindName("SideColumn")).ActualWidth);
        Assert.Equal(Visibility.Visible, ((Grid)fullView.FindName("BookmarksPanel")).Visibility);
        Await(full.NavigateCommand.ExecuteAsync("Settings"));
        Exit(fullWindow);

        foreach (var page in new[] { "Guide", "Library" })
        {
            var shelf = Start();
            Assert.Equal(PageKind.Library, shelf.CurrentPage);
            Assert.Null(shelf.CurrentBook);
            Assert.True(shelf.CanContinueReading);
            var host = CreateHiddenHost(shelf);
            Await(shelf.ContinueReadingCommand.ExecuteAsync(null));
            Await(shelf.NavigateCommand.ExecuteAsync(page));
            Exit(host);
        }

        var last = Start();
        Assert.Equal(PageKind.Library, last.CurrentPage);
        var lastHost = CreateHiddenHost(last);
        Await(last.ContinueReadingCommand.ExecuteAsync(null));
        Layout(lastHost, new Size(lastHost.Width, lastHost.Height));
        Exit(lastHost);
        // A former monitor may no longer exist. Keep the restored window reachable.
        var saved = last.Settings.LastReading!;
        last.Settings.LastReading = saved with { Left = -90000, Top = -90000, Maximized = true };
        Await(store.SaveAsync(last.Settings));
        var maximized = Start();
        var large = CreateHiddenHost(maximized);
        Assert.Equal(WindowState.Maximized, large.WindowState);
        large.ToggleMaximizeWindow();
        Layout(large, new Size(large.Width, large.Height));
        Assert.Equal(WindowState.Normal, large.WindowState);
        Assert.Contains(new MonitorService(large).GetMonitors(), m =>
            new Rect(m.WorkLeft, m.WorkTop, m.WorkWidth, m.WorkHeight).Contains(new Point(large.Left, large.Top)));
        Exit(large);
        var otherPath = Path.Combine(root, "另一本书.txt");
        File.WriteAllText(otherPath, "这是另一本书。");
        Await(last.ImportPathsAsync([otherPath]));
        var other = last.Books.Single(b => b.SourcePath == otherPath);
        Await(repository.UpdateBookOpenedAsync(other.Id, .5, ReadingStatus.Reading));
        var exact = Start();
        Assert.Equal(book.Id, exact.CurrentBook!.Id);
        Await(repository.RelinkBookAsync(book.Id, new ImportCandidate(Path.Combine(root, "missing.txt"),
            book.Title, book.Format, book.FileSize, book.FileModifiedAt, book.Sha256!)));
        var missing = Start();
        Assert.Equal(PageKind.Library, missing.CurrentPage);
        Assert.Null(missing.CurrentBook);
        Assert.Contains("重新定位", missing.StatusMessage);
    }

    private static void VerifyContinueReading()
    {
        // Isolated database, real importer/parser/session, detached GuideView. No user library or desktop window.
        var root = Path.Combine(Path.GetTempPath(), $"yreader-continue-{Guid.NewGuid():N}");
        var paths = new DataPathProvider(root, root);
        paths.EnsureWritable();
        var repository = new SqliteReadingRepository(paths);
        Await(repository.InitializeAsync());
        var parser = new TextBookParser();
        var importer = new LibraryImportService(repository, parser);
        var session = new ReaderSession(parser, repository);
        var store = new MemorySettingsStore();
        var workspace = new WorkspaceViewModel(repository, new NoOpIndex(), store, session, importer, new AppSettings());
        var guide = new GuideView { DataContext = workspace };
        var size = new Size(640, 400);
        Await(workspace.InitializeAsync());
        var shelf = new LibraryView { DataContext = workspace };
        Layout(shelf, size);
        Assert.Equal(Visibility.Collapsed, ((ListBox)shelf.FindName("BookList")).Visibility);
        var import = FindAll<Button>(shelf).Single(b => Equals(b.Content, "导入第一本书"));
        Assert.Same(workspace.ImportBooksCommand, import.Command);
        Assert.True(import.ActualWidth > 0);
        VerifySectionLinks(guide, "隐藏与安全恢复", "GuideLinks", "GuideScroll");
        VerifySectionLinks(new SettingsView { DataContext = workspace }, "快捷键", "SettingsLinks", "SettingsScroll");
        Layout(guide, size);
        var continueButton = FindAll<Button>(guide).Single(button => Equals(button.Content, "继续阅读"));
        Assert.False(workspace.CanContinueReading);
        Assert.False(workspace.ContinueReadingCommand.CanExecute(null));
        Assert.Equal(Visibility.Collapsed, continueButton.Visibility);

        string Fixture(string original, string title)
        {
            var path = Path.Combine(root, title + ".txt");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", original), path);
            return path;
        }
        var firstPath = Fixture("continue-first.txt", "夜航札记");
        var lastPath = Fixture("continue-last.txt", "山间来信");
        var unreadPath = Fixture("continue-unread.txt", "北方小镇");
        Await(workspace.ImportPathsAsync([firstPath, lastPath]));
        Assert.True(workspace.HasBooks);
        Assert.False(workspace.CanContinueReading); // Importing alone must not reveal the button.
        Await(workspace.ContinueReadingCommand.ExecuteAsync(null));
        Assert.Null(workspace.CurrentBook);
        var first = workspace.Books.Single(book => book.SourcePath == firstPath);
        var last = workspace.Books.Single(book => book.SourcePath == lastPath);
        VerifyShelfFilters(shelf, first);
        VerifyShelfAction(shelf, first, workspace.OpenBookCommand);
        Await(workspace.OpenBookCommand.ExecuteAsync(first));
        Layout(guide, size);
        Assert.True(workspace.CanContinueReading);
        Assert.True(workspace.ContinueReadingCommand.CanExecute(null));
        Assert.Equal(Visibility.Visible, continueButton.Visibility);
        Await(workspace.OpenBookCommand.ExecuteAsync(last));
        var chapter = workspace.CurrentDocument!.Chapters.Last();
        Await(session.MoveToAsync(chapter.Key, 8));
        Await(workspace.NavigateCommand.ExecuteAsync("Library"));
        Await(workspace.ImportPathsAsync([unreadPath]));

        VerifyShelfPrivacy(workspace);

        // Make the order deterministic, even on a filesystem/clock with coarse timestamp resolution.
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={paths.DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Books SET LastOpenedAt = 1 WHERE Id = $id";
            command.Parameters.AddWithValue("$id", first.Id.ToString("D"));
            command.ExecuteNonQuery();
        }
        var restart = new WorkspaceViewModel(repository, new NoOpIndex(), store,
            new ReaderSession(parser, repository), importer, new AppSettings());
        Await(restart.InitializeAsync());
        Assert.Equal(last.Id, restart.RecentBooks.First().Id);
        Await(restart.ContinueReadingCommand.ExecuteAsync(null));
        Assert.Equal(last.Id, restart.CurrentBook!.Id);
        Assert.Equal(PageKind.Reader, restart.CurrentPage);
        Assert.Equal(chapter.Key, restart.CurrentLocator!.ChapterKey);
        Assert.Equal(8, restart.CurrentLocator.CharacterOffset);
        Await(restart.NavigateCommand.ExecuteAsync("Library"));
        var locator = restart.CurrentLocator;
        Await(restart.ContinueReadingCommand.ExecuteAsync(null));
        Assert.Equal(locator, restart.CurrentLocator); // Re-entering in the same session does not re-open/reset the chapter.

        // A missing last-read source must report relinking, not silently open an unread or different book.
        Await(repository.RelinkBookAsync(last.Id, new ImportCandidate(Path.Combine(root, "missing.txt"), last.Title,
            last.Format, last.FileSize, last.FileModifiedAt, last.Sha256 ?? "LAST")));
        var missing = new WorkspaceViewModel(repository, new NoOpIndex(), store,
            new ReaderSession(parser, repository), importer, new AppSettings());
        Await(missing.InitializeAsync());
        shelf.DataContext = missing;
        var unavailable = missing.Books.Single(book => book.Id == last.Id);
        Assert.False(unavailable.SourceAvailable);
        VerifyShelfAction(shelf, unavailable, missing.RelinkBookCommand);
        Assert.True(missing.CanContinueReading);
        Await(missing.ContinueReadingCommand.ExecuteAsync(null));
        Assert.Null(missing.CurrentBook);
        Assert.Contains("重新定位", missing.StatusMessage);
    }

    private static void Await(Task task)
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

    private sealed class NoOpIndex : ITextIndexService
    {
        public Task IndexAsync(Guid bookId, BookDocument document, IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SearchResult>> SearchAsync(Guid bookId, string query, int limit = 100, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<SearchResult>>([]);
        public Task ClearAsync(Guid bookId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static void Layout(FrameworkElement root, Size size)
    {
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var frame = new DispatcherFrame();
        root.Dispatcher.BeginInvoke(() => frame.Continue = false, DispatcherPriority.ApplicationIdle);
        Dispatcher.PushFrame(frame);
        root.UpdateLayout();
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) return match;
            if (Find<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }

    private sealed class InMemorySession(BookDocument document, string chapterKey) : IReaderSession
    {
        public BookRecord? CurrentBook => null;
        public BookDocument? CurrentDocument => document;
        public ReadingLocator? CurrentLocator { get; private set; } =
            ReadingPositionResolver.Create(document, Guid.Empty, chapterKey, 0);

        public Task OpenAsync(BookRecord book, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task MoveToAsync(string key, int characterOffset = 0, CancellationToken cancellationToken = default)
        {
            CurrentLocator = ReadingPositionResolver.Create(document, Guid.Empty, key, characterOffset);
            return Task.CompletedTask;
        }
    }

    private sealed class MemorySettingsStore : ISettingsStore
    {
        public int Saves { get; private set; }
        public bool FailSaves { get; set; }
        public string? SavedJson { get; private set; }
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AppSettings());
        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            if (FailSaves) throw new IOException("测试保存失败");
            Saves++;
            SavedJson = System.Text.Json.JsonSerializer.Serialize(settings);
            return Task.CompletedTask;
        }
    }
}
