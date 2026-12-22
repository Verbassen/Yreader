using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Yreader.App.ViewModels;
using Yreader.Core.Models;
using Yreader.App.Models;
using Yreader.App.Windows;
using Yreader.App.Fonts;

namespace Yreader.App.Views;

public partial class ReaderView : System.Windows.Controls.UserControl
{
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _autoTimer;
    private readonly DispatcherTimer _chromeHideTimer;
    private ScrollViewer? _scrollViewer;
    private DateTime _lastPageAdvance = DateTime.UtcNow;
    private bool _autoReading;
    private bool _transparentTextMode;
    private bool _readingMode;
    private bool _readerChromeVisible;
    private string _activePanel = "Contents";
    private double _sidePanelWidth = 220;
    private int _chromeAnimationVersion;
    private BookChapter? _displayedChapter;
    private int _positionRestoreVersion;
    private int _preservingPosition;
    private ViewportPosition? _pendingPosition;
    private ViewportPosition? _restoredPosition;
    private double _restoredVerticalOffset;
    private int _restoredPageNumber;
    private FlowDocumentReaderViewingMode _restoredMode;
    private Size _restoredViewportSize;
    private ScrollViewer? _observedScrollViewer;
    private bool _turningPage;
    private ContextMenu? _moreMenu;
    private WorkspaceViewModel? _moreMenuWorkspace;
    private DispatcherOperation? _interactionPreparation;
    private bool _toolTipPrepared;
    private DispatcherOperation? _contentsCenterOperation;
    private string? _lastAppearanceKey;
    private readonly ChapterFontPreparation _fontPreparation = new();
    private readonly ChapterFontCoverage _fontCoverage = new();
    private DispatcherOperation? _fontCheckOperation;
    private DispatcherOperation? _fontPrefetchOperation;
    private int _chapterIndex = -1;

    private readonly DispatcherTimer _typeTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private bool _loadingChoices;
    private bool _singleLine;
    private IDisposable? _splitterPosition;
    private double _illustrationHeight;
    private bool WideLayout => ActualWidth >= 900 && ActualHeight >= 510
        && DataContext is not WorkspaceViewModel { IsFullScreen: true };
    private bool HoldChrome => WideLayout || TypePopup.IsOpen || _moreMenu?.IsOpen == true;

    private async void TypeButton_OnClick(object sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel workspace || _transparentTextMode) return;
        TypeScroll.MaxHeight = Math.Clamp(ActualHeight - 110, 180, 440);
        TypePopup.PlacementTarget = TypeButton.IsVisible ? TypeButton : ReaderMoreButton;
        _chromeHideTimer.Stop();
        TypePopup.IsOpen = true;
        try
        {
            var fonts = await ReaderFontCatalog.Current.GetChoicesAsync();
            if (!TypePopup.IsOpen || !ReferenceEquals(workspace, DataContext)) return;
            _loadingChoices = true;
            var choices = fonts.Where(f => f.Available).ToList();
            var appearance = workspace.Settings.Appearance;
            var selected = choices.FirstOrDefault(f => f.AssetId == appearance.FontAssetId
                && ReaderFontCatalog.MatchesName(f.Family, appearance.FontFamily));
            selected ??= new(appearance.FontFamily, appearance.FontFamily, appearance.FontFamily, true, appearance.FontAssetId);
            if (!choices.Contains(selected)) choices.Insert(0, selected);
            QuickFont.ItemsSource = choices;
            QuickFont.SelectedItem = selected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            workspace.ReportSettingsProblem("无法读取字体目录：" + ex.Message);
        }
        finally { _loadingChoices = false; }
    }

    private void CloseTypeButton_OnClick(object sender, RoutedEventArgs args) => TypePopup.IsOpen = false;

    private void TypePopup_OnClosed(object? sender, EventArgs args)
    {
        if (_typeTimer.IsEnabled) ApplyTypography();
        if (!HoldChrome) _chromeHideTimer.Start();
    }

    private async void MatchTypeButton_OnClick(object sender, RoutedEventArgs args)
    {
        TypePopup.IsOpen = false;
        if (Window.GetWindow(this) is MainWindow host) await host.RequestFontMatchRegionAsync();
    }

    private void AllSettingsButton_OnClick(object sender, RoutedEventArgs args)
    {
        TypePopup.IsOpen = false;
        if (DataContext is WorkspaceViewModel workspace) workspace.NavigateCommand.Execute("Settings");
    }

    private void QuickFont_OnChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_loadingChoices || !TypePopup.IsOpen || DataContext is not WorkspaceViewModel workspace ||
            QuickFont.SelectedItem is not ReaderFont font) return;
        workspace.Settings.Appearance.FontFamily = font.Family;
        workspace.Settings.Appearance.FontAssetId = font.AssetId;
        QueueTypography();
    }

    private void QuickValue_OnChanged(object sender, RoutedPropertyChangedEventArgs<double> args) => QueueTypography();

    private void ChapterArtButton_OnClick(object sender, RoutedEventArgs args) => QueueTypography();

    private void QueueTypography()
    {
        if (TypePopup?.IsOpen != true) return;
        _typeTimer.Stop();
        _typeTimer.Start();
    }

    private async void ApplyTypography()
    {
        _typeTimer.Stop();
        if (DataContext is WorkspaceViewModel workspace) await workspace.ApplySettingsImmediatelyAsync();
    }

    // The art occupies page padding, never a Run or an extra document block. Offset conversion,
    // selection, bookmarks and search therefore share the original chapter's paragraph indices.
    private void UpdateReadingInsets(FlowDocument document, ReaderAppearanceSettings appearance, BookChapter chapter)
    {
        var width = ReaderBackground.ActualWidth;
        var height = ReaderBackground.ActualHeight;
        var illustrated = !_transparentTextMode && appearance.ShowChapterArt
            && appearance.ViewMode == ReaderViewMode.Scroll && width >= 570 && height >= 405
            && appearance.BackgroundOpacity >= .99 && appearance.Theme != "Sepia"
            && chapter.Blocks.FirstOrDefault()?.Kind is StyledBlockKind.Heading1 or StyledBlockKind.Heading2 or StyledBlockKind.Heading3;
        _illustrationHeight = illustrated ? Math.Round(Math.Min(228, Math.Min(width * .23, height * .34))) : 0;
        ChapterArt.Height = _illustrationHeight;
        ChapterArt.Width = illustrated ? Math.Min(width, _illustrationHeight * 4.35) : 0;
        ChapterArt.Visibility = illustrated ? Visibility.Visible : Visibility.Collapsed;
        ChapterArtOffset.Y = -(_scrollViewer?.VerticalOffset ?? 0);
        var inset = width < 390 ? 18 : width < 700 ? 36 : Math.Max(56, (width - 890) / 2);
        if (appearance.ViewMode == ReaderViewMode.Page) inset = 36;
        document.PagePadding = _transparentTextMode
            ? (_singleLine ? new Thickness(12, 0, 12, 0) : new Thickness(12, 8, 12, 8))
            : new Thickness(inset, illustrated ? _illustrationHeight + 6 : 28, inset, 36);
    }

    public bool IsAutoReading => _autoReading;

    public string GetVisibleFontSample()
    {
        var pointer = CapturePosition()?.Anchor;
        if (pointer is not null)
        {
            var text = new System.Text.StringBuilder();
            var initial = pointer.GetCharacterRect(LogicalDirection.Forward);
            var height = _scrollViewer?.ViewportHeight ?? Reader.ActualHeight;
            for (var line = 0; line < 256 && text.Length < 8192; line++)
            {
                var next = pointer.GetLineStartPosition(1);
                var end = next ?? Reader.Document.ContentEnd;
                var remaining = 8192 - text.Length;
                if (pointer.GetOffsetToPosition(end) > remaining)
                {
                    text.Append(new TextRange(pointer, pointer.GetPositionAtOffset(remaining)!).Text);
                    break;
                }
                text.Append(new TextRange(pointer, end).Text);
                if (next is null) break;
                var rectangle = next.GetCharacterRect(LogicalDirection.Forward);
                if (rectangle.IsEmpty || rectangle.Y - initial.Y >= height) break;
                pointer = next;
            }
            if (text.Length > 0) return text.ToString(0, Math.Min(8192, text.Length));
        }
        return _displayedChapter?.Blocks.FirstOrDefault()?.Spans.FirstOrDefault()?.Text is { } first
            ? first[..Math.Min(160, first.Length)] : string.Empty;
    }

    public ReaderView()
    {
        InitializeComponent();
        _typeTimer.Tick += (_, _) => ApplyTypography();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += (_, _) =>
        {
            _fontPreparation.Dispose(); _fontCoverage.Dispose();
            _fontCheckOperation?.Abort(); _fontPrefetchOperation?.Abort();
        };
        SizeChanged += (_, _) =>
        {
            // Leave room for the page controls when the window narrows, without
            // overwriting the splitter width chosen for a larger window.
            SideColumn.MaxWidth = Math.Clamp(ActualWidth - 280, 140, 480);
            // A short window still needs a usable directory thumb between the two toolbars.
            var compactRail = ActualHeight < 204;
            SideTabsRow.Height = new GridLength(compactRail ? 38 : 54);
            SideFooterRow.Height = new GridLength(compactRail ? 0 : 48);
            SideFooter.Visibility = compactRail ? Visibility.Collapsed : Visibility.Visible;
            UpdateColumnLayout();
            UpdateResponsiveControls();
            ScheduleContentsCentering();
        };
        ReaderBackground.SizeChanged += (_, _) =>
        {
            UpdateResponsiveControls();
            if (Reader.Document is { } document && _displayedChapter is { } chapter && DataContext is WorkspaceViewModel workspace)
            {
                UpdateReadingInsets(document, workspace.Settings.Appearance, chapter);
                UpdateColumnLayout();
            }
        };
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _saveTimer.Tick += SaveTimerOnTick;
        // In one-line mode the active text strip is much shorter than the input surface.
        ReaderBackground.PreviewMouseWheel += ReaderOnPreviewMouseWheel;
        DependencyPropertyDescriptor.FromProperty(FlowDocumentReader.PageNumberProperty, typeof(FlowDocumentReader))
            .AddValueChanged(Reader, (_, _) =>
            {
                RestartProgressSave();
                if (Reader.PageCount > 0 && Reader.PageNumber >= Math.Max(1, Reader.PageCount - 1)) ScheduleNextChapterFontPreparation();
            });
        _autoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _autoTimer.Tick += AutoTimerOnTick;
        _chromeHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        _chromeHideTimer.Tick += (_, _) =>
        {
            _chromeHideTimer.Stop();
            if (HoldChrome) return;
            SetReaderChromeVisible(false);
        };
        ToolbarPanel.RenderTransform = new TranslateTransform(0, -5);
        ReaderFooterPanel.RenderTransform = new TranslateTransform(0, 5);
    }

    public bool ToolbarVisible
    {
        get => ToolbarPanel.Visibility == Visibility.Visible;
        set => SetReaderChromeVisible(value, animate: false);
    }

    private void UpdateResponsiveControls()
    {
        var width = ReaderBackground.ActualWidth;
        if (_readingMode && WideLayout && !_transparentTextMode && !_readerChromeVisible)
            SetReaderChromeVisible(true, animate: false);
        ExtendedReaderControls.Visibility = width < 510 ? Visibility.Collapsed : Visibility.Visible;
        MatchTypeButton.Visibility = width < 640 ? Visibility.Collapsed : Visibility.Visible;
        LibraryLabel.Visibility = width < 380 ? Visibility.Collapsed : Visibility.Visible;
        WindowSeparator.Visibility = width < 500 ? Visibility.Collapsed : Visibility.Visible;
        ReaderProgressPanel.Visibility = width < 360 ? Visibility.Collapsed : Visibility.Visible;
        UndoNavigationButton.Visibility = RedoNavigationButton.Visibility =
            width < 260 || WideLayout ? Visibility.Collapsed : Visibility.Visible;
        PreviousChapterButton.Visibility = NextChapterButton.Visibility =
            width < 190 ? Visibility.Collapsed : Visibility.Visible;
        ReaderWindowControls.Visibility = width < 280 ? Visibility.Collapsed : Visibility.Visible;
        ReaderBookmarkButton.Visibility = width < 380 ? Visibility.Collapsed : Visibility.Visible;
        ReaderLibraryButton.Visibility = width < 220 ? Visibility.Collapsed : Visibility.Visible;
        ReadingModeButton.Visibility = width < 220 ? Visibility.Collapsed : Visibility.Visible;

        ReaderToolbarLeftControls.Measure(new Size(double.PositiveInfinity, 32));
        ReaderToolbarRightControls.Measure(new Size(double.PositiveInfinity, 32));
        var sideWidth = Math.Ceiling(Math.Max(ReaderToolbarLeftControls.DesiredSize.Width, ReaderToolbarRightControls.DesiredSize.Width))
            + (width < 360 ? 0 : 4);
        // Equal guards center the title over the entire reading surface, not the unequal space between icons.
        ReaderToolbarLeftColumn.Width = new GridLength(sideWidth);
        ReaderToolbarRightColumn.Width = new GridLength(sideWidth);
        var titleWidth = Math.Max(0, width - ToolbarPanel.Padding.Left - ToolbarPanel.Padding.Right - 2 * sideWidth);
        ReaderChapterTitle.MaxWidth = Math.Min(250, titleWidth);
        ReaderChapterTitle.Visibility = titleWidth < 16 ? Visibility.Collapsed : Visibility.Visible;
    }

    public bool SidePanelVisible => SidePanel.Visibility == Visibility.Visible;

    public int? CurrentCharacterOffset
    {
        get
        {
            if (_displayedChapter is not { } chapter || CapturePosition() is not { } position) return null;
            return position.Anchor is { } anchor
                ? ReaderTextPosition.ToOffset(position.Document, chapter, anchor)
                : (int)Math.Round(chapter.PlainText.Length * Math.Clamp(position.Ratio, 0, 1));
        }
    }

    public void UpdateMaximizeVisual(bool maximized)
    {
        ReaderMaximizeIcon.Data = Geometry.Parse(maximized
            ? "M5,3 L13,3 L13,11 M3,5 L11,5 L11,13 L3,13 Z"
            : "M3,3 L13,3 L13,13 L3,13 Z");
        ReaderMaximizeButton.ToolTip = maximized ? "还原" : "最大化";
        ReaderMaximizeTitleBar.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
    }

    internal double SidePanelWidth => SidePanelVisible && SideColumn.ActualWidth > 0
        ? SideColumn.ActualWidth : _sidePanelWidth;
    internal bool ShowingBookmarks => _activePanel == "Bookmarks";

    internal int? CaptureExitOffset()
    {
        _saveTimer.Stop();
        if (Reader.Document is not { } document || _displayedChapter is not { } chapter) return null;
        if (_pendingPosition is { Anchor: { } anchor } pending && ReferenceEquals(pending.Document, document))
            return ReaderTextPosition.ToOffset(document, chapter, anchor);
        // Never overwrite a valid database locator with an unmeasured, empty viewport.
        return Reader.IsArrangeValid && Reader.ActualHeight > 0 && Reader.ActualWidth > 0
            ? CurrentCharacterOffset : null;
    }

    public void SetReadingMode(bool enabled, ReadingSessionState? restored = null)
    {
        _readingMode = enabled;
        if (!enabled) { TypePopup.IsOpen = false; PauseAutoReading(); }
        if (enabled)
        {
            ScheduleInteractionPreparation();
            ScheduleContentsCentering();
            if (!_transparentTextMode)
            {
                SetChromeLayoutReserved(true);
            }
            SetReaderChromeVisible(WideLayout, animate: false);
            if (restored is not null)
            {
                _sidePanelWidth = Math.Clamp(restored.SidePanelWidth, 140, 480);
                if (restored.BookmarksVisible) ToggleAuxiliaryPanel("Bookmarks");
                SetSidePanelVisible(restored.SidePanelVisible);
            }
            else if (!SidePanelVisible)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    // In a very small window, make the full text width available on entry.
                    if (_readingMode && !_transparentTextMode && ActualWidth >= 480 && DataContext is not WorkspaceViewModel { IsFullScreen: true })
                    {
                        if (WideLayout && _sidePanelWidth == 220) _sidePanelWidth = 252;
                        SetSidePanelVisible(true);
                    }
                }, DispatcherPriority.Loaded);
            }
        }
    }

    public event EventHandler<bool>? SidePanelVisibilityChanged;

    public bool ReaderSurfaceBoundsOnScreen(out Rect bounds)
    {
        bounds = Rect.Empty;
        if (ReaderBackground.ActualWidth <= 0 || ReaderBackground.ActualHeight <= 0
            || !ReaderSurfaceOriginOnScreen(out var origin))
        {
            return false;
        }
        bounds = new Rect(origin, new Size(ReaderBackground.ActualWidth, ReaderBackground.ActualHeight));
        return true;
    }

    public bool ReaderSurfaceOriginOnScreen(out Point origin)
    {
        origin = default;
        if (!ReaderBackground.IsLoaded || PresentationSource.FromVisual(ReaderBackground)?.CompositionTarget is not { } target) return false;
        var screenPoint = ReaderBackground.PointToScreen(new Point(0, 0));
        origin = target.TransformFromDevice.Transform(screenPoint);
        return double.IsFinite(origin.X) && double.IsFinite(origin.Y);
    }

    public void SetSidePanelVisible(bool visible)
    {
        if (visible) ScheduleContentsCentering();
        TopSidebarToggleButton.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        if (SidePanelVisible == visible)
        {
            return;
        }

        // Reflow changes line breaks, and a raw pixel offset no longer represents the same text.
        using var position = _preservingPosition == 0 && _pendingPosition is null && Reader.IsArrangeValid
            && _displayedChapter is not null ? PreservePosition() : null;
        if (!visible && SideColumn.ActualWidth > 0 && SideColumn.ActualWidth < SideColumn.MaxWidth)
        {
            _sidePanelWidth = Math.Clamp(SideColumn.ActualWidth, 140, 480);
        }

        ReaderMasthead.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SidePanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SidePanelSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SideColumn.Width = visible ? new GridLength(_sidePanelWidth) : new GridLength(0);
        // The splitter overlaps the panel edge instead of owning a visible column,
        // avoiding a one-pixel seam between the drawer and the reading surface.
        SplitterColumn.Width = new GridLength(0);
        SidePanelVisibilityChanged?.Invoke(this, visible);
        Dispatcher.BeginInvoke(UpdateColumnLayout, DispatcherPriority.Loaded);
    }

    private void SidePanelSplitter_OnDragStarted(object sender, DragStartedEventArgs args)
    {
        _sidePanelWidth = SideColumn.ActualWidth;
        _splitterPosition ??= PreservePosition();
    }

    private void SidePanelSplitter_OnDragCompleted(object sender, DragCompletedEventArgs args)
    {
        _splitterPosition?.Dispose();
        _splitterPosition = null;
    }

    private void SidePanelSplitter_OnDragDelta(object sender, DragDeltaEventArgs args)
    {
        _sidePanelWidth = Math.Clamp(_sidePanelWidth + args.HorizontalChange, 140, SideColumn.MaxWidth);
        SideColumn.Width = new GridLength(_sidePanelWidth);
    }

    public void ToggleAuxiliaryPanel(string panel)
    {
        if (SidePanelVisible && string.Equals(_activePanel, panel, StringComparison.OrdinalIgnoreCase))
        {
            if (panel == "Search")
            {
                SubmitSearch();
                SideSearchInput.Focus();
            }
            else SetSidePanelVisible(false);
            return;
        }

        _activePanel = panel;
        ContentsPanel.Visibility = panel == "Contents" ? Visibility.Visible : Visibility.Collapsed;
        SearchPanel.Visibility = panel == "Search" ? Visibility.Visible : Visibility.Collapsed;
        BookmarksPanel.Visibility = panel == "Bookmarks" ? Visibility.Visible : Visibility.Collapsed;
        ContentsTabButton.IsChecked = panel == "Contents";
        BookmarksTabButton.IsChecked = panel == "Bookmarks";
        if (panel == "Search") SideSearchButton.SetResourceReference(BackgroundProperty, "TintBrush");
        else SideSearchButton.ClearValue(BackgroundProperty);
        SetSidePanelVisible(true);
        if (panel == "Contents") ScheduleContentsCentering();
        if (panel == "Search")
        {
            Dispatcher.BeginInvoke(() => SideSearchInput.Focus(), DispatcherPriority.Input);
        }
    }

    public void RefreshAppearance()
    {
        if (DataContext is WorkspaceViewModel viewModel)
        {
            RebuildDocument(viewModel);
        }
    }

    public IDisposable PreservePosition()
    {
        if (_preservingPosition++ == 0)
        {
            _pendingPosition ??= CapturePosition();
            _saveTimer.Stop();
        }
        return new PositionScope(this);
    }

    private sealed class PositionScope(ReaderView owner) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (--owner._preservingPosition == 0 && owner._pendingPosition is { } position)
            {
                owner.SchedulePositionRestore(position);
            }
        }
    }

    private sealed record ViewportPosition(FlowDocument Document, TextPointer? Anchor, double LineOffset, double Ratio);

    private void ObserveScrollViewer()
    {
        _scrollViewer = FindVisualChild<ScrollViewer>(Reader);
        ConfigureReaderScrollViewer();
        if (_illustrationHeight > 0) ChapterArtOffset.Y = -(_scrollViewer?.VerticalOffset ?? 0);
        if (ReferenceEquals(_scrollViewer, _observedScrollViewer)) return;
        if (_observedScrollViewer is not null) _observedScrollViewer.ScrollChanged -= ReaderScrollChanged;
        _observedScrollViewer = _scrollViewer;
        if (_observedScrollViewer is not null) _observedScrollViewer.ScrollChanged += ReaderScrollChanged;
    }

    private void ReaderScrollChanged(object sender, ScrollChangedEventArgs args)
    {
        if (_illustrationHeight > 0) ChapterArtOffset.Y = -args.VerticalOffset;
        if (args.VerticalChange != 0 && _pendingPosition is null && _preservingPosition == 0)
            _restoredPosition = null;
        if (args.VerticalChange != 0) RestartProgressSave();
        if (_scrollViewer is { ScrollableHeight: > 0 } scroll && scroll.VerticalOffset / scroll.ScrollableHeight >= .8)
            ScheduleNextChapterFontPreparation();
    }

    private void ScheduleNextChapterFontPreparation()
    {
        if (_fontPrefetchOperation?.Status == DispatcherOperationStatus.Pending) return;
        _fontPrefetchOperation = Dispatcher.BeginInvoke(() =>
        {
            if (DataContext is not WorkspaceViewModel { CurrentDocument: { } document } workspace) return;
            if (_chapterIndex >= 0 && _chapterIndex + 1 < document.Chapters.Count)
                _fontPreparation.Schedule(document.Chapters[_chapterIndex + 1], workspace.ReadingFontStyle);
        }, DispatcherPriority.ContextIdle);
    }

    private void ScheduleCurrentChapterFontCheck(WorkspaceViewModel workspace, BookChapter chapter)
    {
        _fontCheckOperation?.Abort();
        var style = workspace.ReadingFontStyle;
        _fontCheckOperation = Dispatcher.BeginInvoke(async () =>
        {
            var covered = await _fontCoverage.CheckAsync(chapter, style);
            if (covered == false && ReferenceEquals(workspace.CurrentChapter, chapter) && workspace.ReadingFontStyle == style)
                workspace.StatusMessage = _fontCoverage.LastReport is { } report
                    ? "本章字体检查：" + report.Summary + " 缺字：" + string.Join("、", report.Characters.Take(12).Select(c => c.Text))
                    : "本章部分文字使用备用字体。";
        }, DispatcherPriority.ContextIdle);
    }

    private void RestartProgressSave()
    {
        if (_pendingPosition is null && _preservingPosition == 0)
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }
    }

    private ViewportPosition? CapturePosition()
    {
        if (Reader.Document is not { } document) return null;
        if (Reader.ViewingMode == FlowDocumentReaderViewingMode.Page)
        {
            if (_restoredPosition is { Anchor: not null } restored && ReferenceEquals(restored.Document, document)
                && _restoredMode == Reader.ViewingMode && _restoredPageNumber == Reader.PageNumber
                && _restoredViewportSize == Reader.RenderSize) return restored;
            var paginator = (DynamicDocumentPaginator)((IDocumentPaginatorSource)document).DocumentPaginator;
            var page = paginator.GetPage(Math.Max(0, Reader.PageNumber - 1));
            var pointer = page == DocumentPage.Missing ? null : paginator.GetPagePosition(page) as TextPointer;
            return new(document, pointer, 0, 0);
        }

        ObserveScrollViewer();
        if (_scrollViewer is null) return new(document, null, 0, 0);
        // After a reflow the same character may sit inside a different line. Repeatedly
        // replacing it with that line's start causes drift even if the user never scrolls.
        if (_restoredPosition is { Anchor: not null } stable && ReferenceEquals(stable.Document, document)
            && _restoredMode == Reader.ViewingMode && Math.Abs(_scrollViewer.VerticalOffset - _restoredVerticalOffset) < .01
            && _restoredViewportSize == new Size(_scrollViewer.ViewportWidth, _scrollViewer.ViewportHeight))
            return stable;
        var ratio = _scrollViewer.ScrollableHeight > 0
            ? _scrollViewer.VerticalOffset / _scrollViewer.ScrollableHeight : 0;
        var start = document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        var startRect = start?.GetCharacterRect(LogicalDirection.Forward) ?? Rect.Empty;
        if (start is null || startRect.IsEmpty) return new(document, null, 0, ratio);

        // Subtract the first character's Y so scroll transforms cancel out.
        var targetY = Math.Max(0, _scrollViewer.VerticalOffset - _illustrationHeight);
        var low = 0;
        var high = document.ContentStart.GetOffsetToPosition(document.ContentEnd);
        TextPointer? anchor = start;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var pointer = document.ContentStart.GetPositionAtOffset(middle)?.GetInsertionPosition(LogicalDirection.Forward);
            var rect = pointer?.GetCharacterRect(LogicalDirection.Forward) ?? Rect.Empty;
            if (rect.IsEmpty) break;
            if (rect.Y - startRect.Y <= targetY)
            {
                anchor = pointer;
                low = middle + 1;
            }
            else high = middle - 1;
        }
        anchor = anchor?.GetLineStartPosition(0) ?? anchor;
        var anchorRect = anchor?.GetCharacterRect(LogicalDirection.Forward) ?? Rect.Empty;
        return new(document, anchor, anchorRect.IsEmpty ? 0 : targetY - (anchorRect.Y - startRect.Y), ratio);
    }

    private void SchedulePositionRestore(ViewportPosition position)
    {
        _pendingPosition = position;
        var version = ++_positionRestoreVersion;
        Dispatcher.BeginInvoke(() =>
        {
            if (version != _positionRestoreVersion || !ReferenceEquals(Reader.Document, position.Document)) return;
            Window.GetWindow(this)?.UpdateLayout();
            UpdateColumnLayout();
            Reader.UpdateLayout();
            ObserveScrollViewer();
            if (Reader.ViewingMode == FlowDocumentReaderViewingMode.Page && position.Anchor is { } pageAnchor)
            {
                var paginator = (DynamicDocumentPaginator)((IDocumentPaginatorSource)position.Document).DocumentPaginator;
                // FlowDocumentReader does not bind GoToPage. Route directly to its actual paged viewer.
                FindVisualChild<FlowDocumentPageViewer>(Reader)?.GoToPage(paginator.GetPageNumber(pageAnchor) + 1);
            }
            else if (_scrollViewer is not null)
            {
                var startRect = position.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward)
                    ?.GetCharacterRect(LogicalDirection.Forward) ?? Rect.Empty;
                var anchorRect = position.Anchor?.GetCharacterRect(LogicalDirection.Forward) ?? Rect.Empty;
                var offset = !startRect.IsEmpty && !anchorRect.IsEmpty
                    ? anchorRect.Y - startRect.Y + position.LineOffset
                    : _scrollViewer.ScrollableHeight * position.Ratio;
                if (offset > 0 && !startRect.IsEmpty && !anchorRect.IsEmpty) offset += _illustrationHeight;
                if (_singleLine) offset = Math.Round(offset / Reader.Height) * Reader.Height;
                _scrollViewer.ScrollToVerticalOffset(Math.Clamp(offset, 0, _scrollViewer.ScrollableHeight));
            }
            // ScrollToVerticalOffset is processed on the next layout pass.
            Dispatcher.BeginInvoke(() =>
            {
                if (version != _positionRestoreVersion) return;
                _restoredPosition = position;
                _restoredMode = Reader.ViewingMode;
                _restoredVerticalOffset = _scrollViewer?.VerticalOffset ?? 0;
                _restoredPageNumber = Reader.PageNumber;
                _restoredViewportSize = Reader.ViewingMode == FlowDocumentReaderViewingMode.Page ? Reader.RenderSize
                    : new Size(_scrollViewer?.ViewportWidth ?? 0, _scrollViewer?.ViewportHeight ?? 0);
                _pendingPosition = null;
                _saveTimer.Stop();
                _saveTimer.Start();
            }, DispatcherPriority.ContextIdle);
        }, DispatcherPriority.Loaded);
    }

    public void SetTransparentTextMode(bool enabled)
    {
        TypePopup.IsOpen = false;
        _transparentTextMode = enabled;
        SetChromeLayoutReserved(!enabled);
        if (enabled)
        {
            SetReaderChromeVisible(false, animate: false);
        }
        // The content-only template has no native strip; retain the full viewport without negative margins.
        Reader.Margin = new Thickness(0);
        ObserveScrollViewer();
        RefreshAppearance();
        if (!enabled) { SetReaderChromeVisible(WideLayout, animate: false); ScheduleInteractionPreparation(); }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (_moreMenu is not null) _moreMenu.IsOpen = false;
        _moreMenu = null;
        _moreMenuWorkspace = null;
        ReaderMoreButton.ContextMenu = null;
        if (args.OldValue is WorkspaceViewModel oldViewModel)
        {
            oldViewModel.PropertyChanged -= ViewModelOnPropertyChanged;
            oldViewModel.ReadingPositionRequested -= OnReadingPositionRequested;
        }

        if (args.NewValue is WorkspaceViewModel viewModel)
        {
            viewModel.PropertyChanged += ViewModelOnPropertyChanged;
            viewModel.ReadingPositionRequested += OnReadingPositionRequested;
            RebuildDocument(viewModel);
            ScheduleContentsCentering();
        }
    }

    private void OnReadingPositionRequested(object? sender, ReadingLocator locator)
    {
        if (_displayedChapter is not { } chapter || chapter.Key != locator.ChapterKey
            || Reader.Document is not { } document) return;
        _saveTimer.Stop();
        SchedulePositionRestore(new(document,
            ReaderTextPosition.AtOffset(document, chapter, locator.CharacterOffset), 0, 0));
    }

    private void ViewModelOnPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is WorkspaceViewModel navigation && args.PropertyName == nameof(WorkspaceViewModel.CurrentPage)
            && navigation.CurrentPage != PageKind.Reader) PauseAutoReading();
        if (sender is WorkspaceViewModel viewModel && args.PropertyName is nameof(WorkspaceViewModel.CurrentChapter) or nameof(WorkspaceViewModel.Settings))
        {
            Dispatcher.Invoke(() => RebuildDocument(viewModel));
        }
        if (sender is WorkspaceViewModel workspace &&
            (args.PropertyName is nameof(WorkspaceViewModel.CurrentChapter) or nameof(WorkspaceViewModel.CurrentDocument)
                || args.PropertyName == nameof(WorkspaceViewModel.CurrentPage) && workspace.CurrentPage == PageKind.Reader))
            ScheduleContentsCentering();
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        ObserveScrollViewer();
        SuppressReaderFocusVisuals();
        ScheduleInteractionPreparation();
    }

    private void ScheduleInteractionPreparation()
    {
        if (_interactionPreparation?.Status == DispatcherOperationStatus.Pending) return;
        // Run after the first layout and pending input. Never open a native popup to warm it.
        _interactionPreparation = Dispatcher.BeginInvoke(() =>
        {
            if (!_readingMode || _transparentTextMode || DataContext is not WorkspaceViewModel) return;
            if (GetReaderMoreMenu() is { } menu)
            {
                menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                menu.Arrange(new Rect(menu.DesiredSize));
            }
            if (!_toolTipPrepared)
            {
                var tip = new ToolTip { Content = ReadingModeButton.ToolTip };
                tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                tip.Arrange(new Rect(tip.DesiredSize));
                _toolTipPrepared = true;
            }
        }, DispatcherPriority.ContextIdle);
    }

    private void RebuildDocument(WorkspaceViewModel viewModel)
    {
        var chapter = viewModel.CurrentChapter;
        if (chapter is null)
        {
            ChapterArt.Visibility = Visibility.Collapsed;
            _illustrationHeight = 0;
            CharacterSpacingLayout.Configure(Reader, Brushes.Black, 18, 0);
            _displayedChapter = null;
            _pendingPosition = null;
            _restoredPosition = null;
            ++_positionRestoreVersion;
            Reader.Document = new FlowDocument(new Paragraph(new Run("请选择一本书开始阅读。")));
            return;
        }

        var appearance = viewModel.Settings.Appearance;
        var appearanceKey = $"{appearance.FontFamily}|{appearance.FontAssetId}|{appearance.FontSize}|{appearance.FontWeight}|{appearance.TransparentHeadingSameSizeAsBody}|{appearance.Foreground}|{appearance.Background}|{appearance.TextOpacity}|{appearance.BackgroundOpacity}|{appearance.LineHeight}|{appearance.CharacterSpacing}|{appearance.ParagraphSpacing}|{appearance.FirstLineIndent}|{appearance.ViewMode}|{_transparentTextMode}|{appearance.WordWrap}|{appearance.PreventPunctuationWrap}|{appearance.SingleLine}|{appearance.CompressBlankLines}|{appearance.Theme}|{appearance.DarkTheme}|{appearance.ShowChapterArt}";
        if (ReferenceEquals(chapter, _displayedChapter) && _lastAppearanceKey == appearanceKey) return;
        _lastAppearanceKey = appearanceKey;
        ReadingModeIcon.Data = (Geometry)FindResource(appearance.ViewMode == ReaderViewMode.Page
            ? "PageReadingIconGeometry" : "ScrollReadingIconGeometry");
        var foreground = ParseBrush(appearance.Foreground, Brushes.Black);
        var background = ParseBrush(appearance.Background, Brushes.White);
        foreground.Opacity = Math.Clamp(appearance.TextOpacity, 0.1, 1);
        background.Opacity = Math.Max(1d / 255, Math.Clamp(appearance.BackgroundOpacity, 0, 1));
        if (_transparentTextMode)
        {
            // Native hit coverage lives in MainWindow.WindowFrame, not in every nested panel.
            background = new SolidColorBrush(Colors.Transparent);
        }
        ReaderBackground.Background = background;
        ReaderLayout.Background = background.Clone();
        ToolbarPanel.Background = background.Clone();
        ReaderFooterPanel.Background = background.Clone();
        var palette = ReaderThemePalette.For(appearance);
        var sideBackground = ParseBrush(palette.SideBackground, Brushes.Gainsboro);
        sideBackground.Opacity = background.Opacity;
        SidePanel.Background = sideBackground;
        var searchBackground = ParseBrush(palette.SearchBackground, Brushes.White);
        searchBackground.Opacity = background.Opacity;
        SideSearchSurface.Background = searchBackground;
        Reader.Background = Brushes.Transparent;

        var sameChapter = ReferenceEquals(chapter, _displayedChapter) && Reader.Document is not null;
        var position = sameChapter ? _pendingPosition ?? CapturePosition() : null;
        var document = sameChapter ? Reader.Document! : new FlowDocument();
        document.FontFamily = ReaderFontCatalog.Current.ResolveForReading(appearance);
        ScheduleCurrentChapterFontCheck(viewModel, chapter);
        document.FontSize = appearance.FontSize;
        document.FontWeight = FontWeight.FromOpenTypeWeight(appearance.FontWeight);
        document.Foreground = foreground;
        var spacing = appearance.CharacterSpacing;
        var cellInk = CharacterSpacingLayout.Configure(Reader, foreground, appearance.FontSize, spacing);
        document.Background = Brushes.Transparent;
        _singleLine = _transparentTextMode && appearance.SingleLine;
        UpdateReadingInsets(document, appearance, chapter);
        document.ColumnGap = 42;
        document.LineHeight = _singleLine ? Math.Ceiling(appearance.FontSize * Math.Max(1.4, appearance.LineHeight))
            : appearance.FontSize * appearance.LineHeight;
        Reader.Height = _singleLine ? document.LineHeight : double.NaN;
        Reader.VerticalAlignment = _singleLine ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        document.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        document.TextAlignment = TextAlignment.Left;
        var existingParagraphs = document.Blocks.OfType<Paragraph>().ToArray();
        var blockIndex = 0;
        foreach (var block in chapter.Blocks)
        {
            var paragraph = sameChapter ? existingParagraphs[blockIndex] : new Paragraph();
            blockIndex++;
            paragraph.Margin = new Thickness(0, 0, 0, appearance.ParagraphSpacing);
            paragraph.TextIndent = block.Kind == StyledBlockKind.Paragraph ? appearance.FontSize * appearance.FirstLineIndent : 0;
            paragraph.FontWeight = document.FontWeight;
            paragraph.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            paragraph.TextAlignment = block.Alignment switch
                {
                    "Center" => TextAlignment.Center,
                    "Right" => TextAlignment.Right,
                    _ => TextAlignment.Left
                };
            paragraph.FontSize = _transparentTextMode && appearance.TransparentHeadingSameSizeAsBody ? appearance.FontSize : block.Kind switch
            {
                StyledBlockKind.Heading1 => appearance.FontSize * 1.55,
                StyledBlockKind.Heading2 => appearance.FontSize * 1.32,
                StyledBlockKind.Heading3 => appearance.FontSize * 1.16,
                _ => appearance.FontSize
            };
            if (block.Kind is StyledBlockKind.Heading1 or StyledBlockKind.Heading2 or StyledBlockKind.Heading3)
            {
                paragraph.FontWeight = FontWeight.FromOpenTypeWeight(Math.Max(600, appearance.FontWeight));
                paragraph.LineStackingStrategy = LineStackingStrategy.MaxHeight;
                paragraph.TextIndent = 0;
                paragraph.Margin = new Thickness(0, 10, 0, 16);
            }
            else if (block.Kind == StyledBlockKind.ListItem)
            {
                if (!sameChapter) paragraph.Inlines.Add(new Run("• ") { FontWeight = FontWeights.Bold });
                paragraph.TextIndent = 0;
                paragraph.Margin = new Thickness(18, 0, 0, appearance.ParagraphSpacing / 2);
            }

            if (blockIndex == 1 && !_transparentTextMode && block.Kind is StyledBlockKind.Heading1 or StyledBlockKind.Heading2 or StyledBlockKind.Heading3)
                paragraph.TextAlignment = TextAlignment.Center;
            if (_singleLine)
            {
                paragraph.Margin = new Thickness(0);
                paragraph.FontSize = appearance.FontSize;
                paragraph.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }

            if (!sameChapter)
            {
                foreach (var span in block.Spans)
                {
                    paragraph.Inlines.Add(new Run(span.Text)
                    {
                        FontWeight = span.Bold ? FontWeights.Bold : FontWeights.Normal,
                        FontStyle = span.Italic ? FontStyles.Italic : FontStyles.Normal,
                        TextDecorations = span.Underline ? TextDecorations.Underline : null
                    });
                }
                document.Blocks.Add(paragraph);
            }
            var textRuns = paragraph.Inlines.OfType<Run>().Skip(block.Kind == StyledBlockKind.ListItem ? 1 : 0);
            foreach (var (run, span) in textRuns.Zip(block.Spans))
            {
                run.FontWeight = span.Bold ? FontWeight.FromOpenTypeWeight(Math.Max(700, appearance.FontWeight)) : paragraph.FontWeight;
                if (spacing != 0 && paragraph.FontSize == appearance.FontSize)
                {
                    run.FontSize = appearance.FontSize + spacing;
                    run.Foreground = cellInk;
                }
                else if (run.ReadLocalValue(TextElement.FontSizeProperty) != DependencyProperty.UnsetValue)
                {
                    run.ClearValue(TextElement.FontSizeProperty);
                    run.ClearValue(TextElement.ForegroundProperty);
                }
            }
        }

        if (!sameChapter)
        {
            _saveTimer.Stop();
            _pendingPosition = null;
            _restoredPosition = null;
            ++_positionRestoreVersion;
            _displayedChapter = chapter;
            _chapterIndex = viewModel.CurrentDocument?.Chapters.IndexOf(chapter) ?? -1;
            if (_fontPreparation.Take(chapter, viewModel.ReadingFontStyle) is { SampleCovered: false })
                viewModel.StatusMessage = "当前字体未覆盖本章样本中的部分文字，系统将使用替代字形；可重新匹配字体。";
            Reader.Document = document;
        }
        Reader.ViewingMode = !_singleLine && appearance.ViewMode == ReaderViewMode.Page ? FlowDocumentReaderViewingMode.Page : FlowDocumentReaderViewingMode.Scroll;
        if (sameChapter)
        {
            if (position is not null && _preservingPosition == 0) SchedulePositionRestore(position);
            return;
        }
        Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(Reader.Document, document)) return;
            SuppressReaderFocusVisuals();
            UpdateColumnLayout();
            ObserveScrollViewer();
            if (viewModel.CurrentLocator is { } locator && locator.ChapterKey == chapter.Key)
            {
                var ratio = Math.Clamp((double)locator.CharacterOffset / chapter.PlainText.Length, 0, 1);
                SchedulePositionRestore(new(document, ReaderTextPosition.AtOffset(document, chapter, locator.CharacterOffset), 0,
                    double.IsFinite(ratio) ? ratio : 0));
            }
            Dispatcher.BeginInvoke(ObserveScrollViewer, DispatcherPriority.ContextIdle);
            Dispatcher.BeginInvoke(SuppressReaderFocusVisuals, DispatcherPriority.ContextIdle);
        }, DispatcherPriority.Loaded);
    }

    private async void ReaderProgressSlider_OnPreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if (DataContext is WorkspaceViewModel viewModel)
        {
            await viewModel.JumpToProgressAsync(ReaderProgressSlider.Value);
        }
    }

    private async void ReaderProgressSlider_OnPreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs args)
    {
        if (DataContext is WorkspaceViewModel viewModel)
        {
            await viewModel.JumpToProgressAsync(ReaderProgressSlider.Value);
        }
    }

    private void Root_OnPreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs args)
    {
        if (!_readingMode || _transparentTextMode)
        {
            return;
        }

        var point = args.GetPosition(this);
        var overSidePanel = SidePanelVisible && point.X <= SideColumn.ActualWidth;
        var nearChrome = point.Y <= 54 || point.Y >= ActualHeight - 42
            || ToolbarPanel.IsMouseOver || ReaderFooterPanel.IsMouseOver || overSidePanel;
        if (nearChrome || HoldChrome)
        {
            _chromeHideTimer.Stop();
            SetReaderChromeVisible(true);
        }
        else if (!_chromeHideTimer.IsEnabled)
        {
            _chromeHideTimer.Start();
        }
    }

    private void Root_OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs args)
    {
        if (HoldChrome) return;
        if (!_readingMode)
        {
            return;
        }

        _chromeHideTimer.Stop();
        SetReaderChromeVisible(false);
    }

    private void Root_OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (!IsVisible) TypePopup.IsOpen = false;
        if (!IsVisible && (Window.GetWindow(this) as MainWindow)?.IsFontSampling != true) PauseAutoReading();
        if (_readingMode && IsVisible)
        {
            SetReaderChromeVisible(WideLayout, animate: false);
            ScheduleInteractionPreparation();
        }
    }

    private void SetReaderChromeVisible(bool visible, bool animate = true)
    {
        if (_transparentTextMode && visible)
        {
            return;
        }

        // PreviewMouseMove can fire dozens of times per second. Reusing the current target
        // avoids continuously replacing active animations, which previously caused stutter.
        if (animate && _readerChromeVisible == visible)
        {
            return;
        }

        _readerChromeVisible = visible;

        var version = ++_chromeAnimationVersion;
        animate &= SystemParameters.ClientAreaAnimation;
        var duration = animate ? TimeSpan.FromMilliseconds(145) : TimeSpan.Zero;
        var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var topTransform = (TranslateTransform)ToolbarPanel.RenderTransform;
        var footerTransform = (TranslateTransform)ReaderFooterPanel.RenderTransform;
        if (!animate)
        {
            ToolbarPanel.BeginAnimation(OpacityProperty, null);
            ReaderFooterPanel.BeginAnimation(OpacityProperty, null);
            topTransform.BeginAnimation(TranslateTransform.YProperty, null);
            footerTransform.BeginAnimation(TranslateTransform.YProperty, null);
            ToolbarPanel.Opacity = visible ? 1 : 0;
            ReaderFooterPanel.Opacity = visible ? 1 : 0;
            topTransform.Y = visible ? 0 : -5;
            footerTransform.Y = visible ? 0 : 5;
            // Hidden retains layout/templates and excludes invisible controls from focus and hit testing.
            ToolbarPanel.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
            ReaderFooterPanel.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
            return;
        }

        if (visible)
        {
            ToolbarPanel.Visibility = Visibility.Visible;
            ReaderFooterPanel.Visibility = Visibility.Visible;
            ToolbarPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(ToolbarPanel.Opacity, 1, duration) { EasingFunction = easing });
            ReaderFooterPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(ReaderFooterPanel.Opacity, 1, duration) { EasingFunction = easing });
            topTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(topTransform.Y, 0, duration) { EasingFunction = easing });
            footerTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(footerTransform.Y, 0, duration) { EasingFunction = easing });
            return;
        }

        var opacityAnimation = new DoubleAnimation(ToolbarPanel.Opacity, 0, duration) { EasingFunction = easing };
        opacityAnimation.Completed += (_, _) =>
        {
            if (version == _chromeAnimationVersion)
            {
                ToolbarPanel.Visibility = Visibility.Hidden;
                ReaderFooterPanel.Visibility = Visibility.Hidden;
            }
        };
        ToolbarPanel.BeginAnimation(OpacityProperty, opacityAnimation);
        ReaderFooterPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(ReaderFooterPanel.Opacity, 0, duration) { EasingFunction = easing });
        topTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(topTransform.Y, -5, duration) { EasingFunction = easing });
        footerTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(footerTransform.Y, 5, duration) { EasingFunction = easing });
    }

    private void SetChromeLayoutReserved(bool reserved)
    {
        var height = reserved ? new GridLength(48) : new GridLength(0);
        TopChromeRow.Height = height;
        BottomChromeRow.Height = height;
    }

    private void ToggleSidePanelButton_OnClick(object sender, RoutedEventArgs args) => SetSidePanelVisible(!SidePanelVisible);

    private void SidePanelSearchButton_OnClick(object sender, RoutedEventArgs args) => ToggleAuxiliaryPanel("Search");

    private void SidePanelTabButton_OnClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: string panel })
        {
            _activePanel = string.Empty;
            ToggleAuxiliaryPanel(panel);
        }
    }

    private void SubmitSearch()
    {
        if (DataContext is WorkspaceViewModel viewModel && viewModel.SearchCommand.CanExecute(null))
            viewModel.SearchCommand.Execute(null);
    }

    private void SideSearchInput_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs args)
    {
        if (args.Key != System.Windows.Input.Key.Enter) return;
        args.Handled = true;
        SubmitSearch();
    }

    private void ClearSearchButton_OnClick(object sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceViewModel viewModel)
        {
            viewModel.SearchQuery = string.Empty;
            SideSearchInput.Focus();
        }
    }

    private void ToolbarPanel_OnMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if (args.ClickCount == 2 && Window.GetWindow(this) is MainWindow mainWindow)
        {
            mainWindow.ToggleMaximizeWindow();
        }
        else if (args.ButtonState == System.Windows.Input.MouseButtonState.Pressed && DataContext is not WorkspaceViewModel { IsFullScreen: true })
        {
            Window.GetWindow(this)?.DragMove();
        }
    }

    private void ReaderMinimizeButton_OnClick(object sender, RoutedEventArgs args) =>
        (Window.GetWindow(this) as MainWindow)?.MinimizeWindow();

    private void ReaderMaximizeButton_OnClick(object sender, RoutedEventArgs args) =>
        (Window.GetWindow(this) as MainWindow)?.ToggleMaximizeWindow();

    private void ReaderCloseButton_OnClick(object sender, RoutedEventArgs args) =>
        (Window.GetWindow(this) as MainWindow)?.CloseFromWindowButton();

    private async void PreviousPageButton_OnClick(object sender, RoutedEventArgs args) => await PreviousPageAsync();

    public async Task PreviousPageAsync()
    {
        await TurnPageAsync(forward: false);
    }

    public async Task NextPageAsync()
    {
        await TurnPageAsync(forward: true);
    }

    private async Task TurnPageAsync(bool forward)
    {
        if (_turningPage || _pendingPosition is not null || _preservingPosition != 0) return;
        _turningPage = true;
        try
        {
            if (Reader.ViewingMode == FlowDocumentReaderViewingMode.Page)
            {
                if (forward ? Reader.CanGoToNextPage : Reader.CanGoToPreviousPage)
                {
                    (forward ? NavigationCommands.NextPage : NavigationCommands.PreviousPage).Execute(null, Reader);
                }
                else if (DataContext is WorkspaceViewModel viewModel)
                {
                    await viewModel.TurnChapterPageAsync(forward);
                }
            }
            else
            {
                ObserveScrollViewer();
                if (_scrollViewer is null) return;
                var atBoundary = forward
                    ? _scrollViewer.VerticalOffset >= _scrollViewer.ScrollableHeight - 0.5
                    : _scrollViewer.VerticalOffset <= 0.5;
                if (atBoundary && DataContext is WorkspaceViewModel viewModel)
                {
                    await viewModel.TurnChapterPageAsync(forward);
                }
                else if (_singleLine) _scrollViewer.ScrollToVerticalOffset(
                    _scrollViewer.VerticalOffset + (forward ? Reader.Height : -Reader.Height));
                else if (forward) _scrollViewer.PageDown();
                else _scrollViewer.PageUp();
            }
        }
        finally
        {
            _turningPage = false;
        }
    }

    private async void NextPageButton_OnClick(object sender, RoutedEventArgs args) => await NextPageAsync();

    private async void ReaderOnPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs args)
    {
        if (args.Handled || args.Delta == 0 || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None)
            return;
        // Leave normal scroll gestures alone; only intercept chapter boundaries or paged reading.
        var forward = args.Delta < 0;
        if (_singleLine || Reader.ViewingMode == FlowDocumentReaderViewingMode.Page)
        {
            args.Handled = true;
            await TurnPageAsync(forward);
        }
        else
        {
            ObserveScrollViewer();
            if (_scrollViewer is not null && (forward
                    ? _scrollViewer.VerticalOffset >= _scrollViewer.ScrollableHeight - 0.5
                    : _scrollViewer.VerticalOffset <= 0.5))
            {
                args.Handled = true;
                await TurnPageAsync(forward);
            }
        }
    }

    private void AutoReadButton_OnClick(object sender, RoutedEventArgs args)
    {
        SetAutoReading(!_autoReading);
    }

    public void PauseAutoReading() => SetAutoReading(false);

    private void SetAutoReading(bool enabled)
    {
        _autoReading = enabled;
        AutoReadIcon.Data = Geometry.Parse(_autoReading
            ? "M4,3 L4,13 M12,3 L12,13"
            : "M4,2 L13,8 L4,14 Z");
        AutoReadButton.ToolTip = _autoReading ? "暂停自动阅读" : "自动阅读";
        _lastPageAdvance = DateTime.UtcNow;
        if (_autoReading)
        {
            _autoTimer.Start();
        }
        else
        {
            _autoTimer.Stop();
        }
    }

    private void ReaderMoreButton_OnClick(object sender, RoutedEventArgs args)
    {
        if (Window.GetWindow(this) is not MainWindow || GetReaderMoreMenu() is not { } menu) return;
        _chromeHideTimer.Stop();
        menu.IsOpen = true;
    }

    private ContextMenu? GetReaderMoreMenu()
    {
        if (DataContext is not WorkspaceViewModel workspace) return null;
        if (_moreMenu is null || !ReferenceEquals(_moreMenuWorkspace, workspace))
        {
            _moreMenuWorkspace = workspace;
            _moreMenu = CreateReaderMoreMenu(workspace, Window.GetWindow(this) as MainWindow);
            _moreMenu.Closed += (_, _) => _chromeHideTimer.Start();
            ReaderMoreButton.ContextMenu = _moreMenu;
        }
        RefreshReaderMoreMenu(_moreMenu, workspace);
        return _moreMenu;
    }

    private void RefreshReaderMoreMenu(ContextMenu menu, WorkspaceViewModel workspace)
    {
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            switch (item.Tag)
            {
                case "Chapters": item.Visibility = PreviousChapterButton.Visibility == Visibility.Visible
                    ? Visibility.Collapsed : Visibility.Visible; break;
                case "History": item.Visibility = UndoNavigationButton.Visibility == Visibility.Visible
                    ? Visibility.Collapsed : Visibility.Visible; break;
                case "Page": item.IsChecked = workspace.Settings.Appearance.ViewMode == ReaderViewMode.Page; break;
                case "Scroll": item.IsChecked = workspace.Settings.Appearance.ViewMode == ReaderViewMode.Scroll; break;
                case "Theme": item.Header = workspace.ThemeToolTip; break;
                case "FullScreen": item.Header = workspace.FullScreenToolTip; break;
                case "Bookmark": item.Header = workspace.BookmarkToolTip; break;
                case "AutoRead": item.Header = _autoReading ? "暂停自动阅读" : "开始自动阅读"; break;
                case "Transparent": item.Header = $"纯文字透明模式（{workspace.Settings.Shortcuts.TransparentTextMode}）"; break;
                case "MatchFont": item.Header = $"截图匹配排版（{workspace.MatchFontHotkeyText}）"; break;
            }
        }
    }

    // Build without opening a popup; a null host permits detached menu-layout tests.
    private ContextMenu CreateReaderMoreMenu(WorkspaceViewModel workspace, MainWindow? window)
    {
        var menu = new ContextMenu { PlacementTarget = ReaderMoreButton, Placement = PlacementMode.Bottom };
        MainWindow? Host() => window ?? Window.GetWindow(this) as MainWindow;
        void ActionItem(string text, Action action, string? tag = null)
        {
            var item = new MenuItem { Header = text, Tag = tag };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        void AsyncItem(string text, Func<Task> action, bool? isChecked = null, string? tag = null)
        {
            var item = new MenuItem { Header = text, Tag = tag, IsCheckable = isChecked.HasValue, IsChecked = isChecked == true };
            item.Click += async (_, _) => await action();
            menu.Items.Add(item);
        }
        AsyncItem("返回书架", () => workspace.NavigateCommand.ExecuteAsync("Library"));
        void CollapsedAction(string header, string group, ICommand command, string? enabled = null)
        {
            var item = new MenuItem { Header = header, Command = command, Tag = group };
            if (enabled is not null)
                item.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(enabled) { Source = workspace });
            menu.Items.Add(item);
        }
        CollapsedAction("上一章", "Chapters", workspace.PreviousChapterCommand);
        CollapsedAction("下一章", "Chapters", workspace.NextChapterCommand);
        CollapsedAction("撤回跳转", "History", workspace.UndoNavigationCommand, nameof(workspace.CanUndoNavigation));
        CollapsedAction("重做跳转", "History", workspace.RedoNavigationCommand, nameof(workspace.CanRedoNavigation));
        AsyncItem("分页阅读", () => workspace.SetReadingViewModeAsync(ReaderViewMode.Page), workspace.Settings.Appearance.ViewMode == ReaderViewMode.Page, "Page");
        AsyncItem("滚动阅读", () => workspace.SetReadingViewModeAsync(ReaderViewMode.Scroll), workspace.Settings.Appearance.ViewMode == ReaderViewMode.Scroll, "Scroll");
        ActionItem(workspace.ThemeToolTip, () => workspace.ToggleDarkThemeCommand.Execute(null), "Theme");
        ActionItem(workspace.FullScreenToolTip, () => Host()?.ToggleFullScreen(), "FullScreen");
        AsyncItem(workspace.BookmarkToolTip, () => workspace.AddBookmarkCommand.ExecuteAsync(null), tag: "Bookmark");
        ActionItem(_autoReading ? "暂停自动阅读" : "开始自动阅读", () => SetAutoReading(!_autoReading), "AutoRead");
        menu.Items.Add(new Separator());
        AsyncItem($"纯文字透明模式（{workspace.Settings.Shortcuts.TransparentTextMode}）", () => Host()?.RequestTransparentTextModeAsync() ?? Task.CompletedTask, tag: "Transparent");
        AsyncItem($"截图匹配排版（{workspace.MatchFontHotkeyText}）", () => Host()?.RequestFontMatchRegionAsync() ?? Task.CompletedTask, tag: "MatchFont");
        ActionItem("阅读排版", () => TypeButton_OnClick(this, new RoutedEventArgs()));
        AsyncItem("阅读设置", () => workspace.NavigateCommand.ExecuteAsync("Settings"));
        AsyncItem("操作指南", () => Host()?.OpenOperationGuideAsync() ?? Task.CompletedTask);
        menu.Items.Add(new Separator());
        ActionItem("最小化", () => Host()?.MinimizeWindow());
        ActionItem("最大化／还原", () => Host()?.ToggleMaximizeWindow());
        ActionItem("关闭", () => Host()?.CloseFromWindowButton());
        menu.Opened += (_, _) => { RefreshReaderMoreMenu(menu, workspace); _chromeHideTimer.Stop(); };
        return menu;
    }

    private void CloseSidePanelButton_OnClick(object sender, RoutedEventArgs args) => SetSidePanelVisible(false);

    private void FullScreenButton_OnClick(object sender, RoutedEventArgs args) =>
        (Window.GetWindow(this) as MainWindow)?.ToggleFullScreen();

    private async void SaveTimerOnTick(object? sender, EventArgs args)
    {
        _saveTimer.Stop();
        if (_pendingPosition is not null || _preservingPosition != 0
            || DataContext is not WorkspaceViewModel viewModel || viewModel.CurrentChapter is not { } chapter)
        {
            return;
        }

        if (CurrentCharacterOffset is { } offset) await viewModel.UpdateCurrentOffsetAsync(offset);
    }

    private async void AutoTimerOnTick(object? sender, EventArgs args)
    {
        if ((Window.GetWindow(this) as MainWindow)?.IsFontSampling == true) return;
        if (!_autoReading || _pendingPosition is not null || _preservingPosition != 0
            || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }
        if (viewModel.CurrentPage != PageKind.Reader || Window.GetWindow(this)?.IsVisible == false)
        {
            PauseAutoReading();
            return;
        }

        if (_singleLine)
        {
            if ((DateTime.UtcNow - _lastPageAdvance).TotalSeconds >= viewModel.Settings.AutoRead.PageIntervalSeconds)
            {
                _lastPageAdvance = DateTime.UtcNow;
                await NextPageAsync();
            }
            return;
        }

        if (Reader.ViewingMode == FlowDocumentReaderViewingMode.Page)
        {
            if (DateTime.UtcNow - _lastPageAdvance < TimeSpan.FromSeconds(viewModel.Settings.AutoRead.PageIntervalSeconds))
            {
                return;
            }

            _lastPageAdvance = DateTime.UtcNow;
            if (Reader.CanGoToNextPage)
            {
                NavigationCommands.NextPage.Execute(null, Reader);
            }
            else
            {
                await viewModel.NextChapterCommand.ExecuteAsync(null);
            }
        }
        else
        {
            _scrollViewer ??= FindVisualChild<ScrollViewer>(Reader);
            if (_scrollViewer is null)
            {
                return;
            }

            var delta = viewModel.Settings.AutoRead.ScrollPixelsPerSecond * _autoTimer.Interval.TotalSeconds;
            if (_scrollViewer.VerticalOffset >= _scrollViewer.ScrollableHeight - 1)
            {
                await viewModel.NextChapterCommand.ExecuteAsync(null);
            }
            else
            {
                _scrollViewer.ScrollToVerticalOffset(_scrollViewer.VerticalOffset + delta);
            }
        }
    }

    private static SolidColorBrush ParseBrush(string value, SolidColorBrush fallback)
    {
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
        catch
        {
            return fallback.Clone();
        }
    }

    private void UpdateColumnLayout()
    {
        if (Reader.Document is not FlowDocument document || Reader.ViewingMode != FlowDocumentReaderViewingMode.Page)
        {
            return;
        }

        var width = Math.Max(480, Reader.ActualWidth);
        var contentWidth = Math.Max(360, width - document.PagePadding.Left - document.PagePadding.Right);
        var useTwoColumns = !SidePanelVisible && contentWidth >= 960;
        document.ColumnWidth = useTwoColumns
            ? Math.Max(420, (contentWidth - document.ColumnGap) / 2)
            : contentWidth;
    }

    private void ConfigureReaderScrollViewer()
    {
        if (_scrollViewer is null) return;
        // Template recreation on page/scroll switches must not resurrect the native arrow scrollbar.
        var style = (Style)FindResource("ContentsScrollViewer");
        if (!ReferenceEquals(_scrollViewer.Style, style)) _scrollViewer.Style = style;
        _scrollViewer.VerticalScrollBarVisibility = !_transparentTextMode && Reader.ViewingMode == FlowDocumentReaderViewingMode.Scroll
            ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        _scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
    }

    private void SuppressReaderFocusVisuals()
    {
        Reader.FocusVisualStyle = null;
        foreach (var control in FindVisualChildren<Control>(Reader))
        {
            control.FocusVisualStyle = null;
        }
    }

    private void ContentsList_OnLoaded(object sender, RoutedEventArgs args)
    {
        ScheduleContentsCentering();
    }

    private void ContentsList_OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (DataContext is WorkspaceViewModel { CurrentChapter: { } chapter }
            && ContentsList.Items.Contains(chapter) && !Equals(ContentsList.SelectedItem, chapter))
        {
            // A focus/selection change outside the chapter button must not fake a different reading position.
            // Defer so the button's explicit navigation command can complete first, and read the latest binding.
            Dispatcher.BeginInvoke(() => ContentsList.GetBindingExpression(ListBox.SelectedItemProperty)?.UpdateTarget(),
                DispatcherPriority.DataBind);
        }
    }

    private void ScheduleContentsCentering()
    {
        if (_contentsCenterOperation?.Status == DispatcherOperationStatus.Pending) _contentsCenterOperation.Abort();
        _contentsCenterOperation = Dispatcher.BeginInvoke(CenterCurrentChapterInContents, DispatcherPriority.Loaded);
    }

    private void CenterCurrentChapterInContents()
    {
        if (!_readingMode || !SidePanelVisible || ContentsPanel.Visibility != Visibility.Visible
            || DataContext is not WorkspaceViewModel { CurrentPage: PageKind.Reader, CurrentChapter: { } chapter }
            || !ContentsList.Items.Contains(chapter)) return;

        ContentsList.ApplyTemplate();
        ContentsList.UpdateLayout();
        // Selection is a reflection of the actual reader state, never an implicit navigation write-back.
        ContentsList.SetCurrentValue(ListBox.SelectedItemProperty, chapter);
        if (ContentsList.ItemContainerGenerator.ContainerFromItem(chapter) is not ListBoxItem)
        {
            ContentsList.ScrollIntoView(chapter);
            ContentsList.UpdateLayout();
        }
        if (ContentsList.ItemContainerGenerator.ContainerFromItem(chapter) is not ListBoxItem item
            || FindVisualChild<ScrollViewer>(ContentsList) is not { } scroll
            || FindVisualChild<ScrollContentPresenter>(scroll) is not { ActualHeight: > 0 } viewport) return;

        var center = item.TranslatePoint(new Point(0, item.ActualHeight / 2), viewport).Y;
        scroll.ScrollToVerticalOffset(Math.Clamp(scroll.VerticalOffset + center - viewport.ActualHeight / 2, 0, scroll.ScrollableHeight));
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (var nested in FindVisualChildren<T>(child))
            {
                yield return nested;
            }
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T typed)
            {
                return typed;
            }

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
