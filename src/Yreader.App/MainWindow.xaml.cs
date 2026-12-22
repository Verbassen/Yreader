using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Yreader.App.Models;
using Yreader.App.ViewModels;
using Yreader.App.Windows;
using Yreader.Core.Models;
using Yreader.Core.Services;
using Yreader.App.Fonts;

namespace Yreader.App;

public partial class MainWindow : Window
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmNcMouseMove = 0x00A0;
    private const int WmNcMouseLeave = 0x02A2;
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private GlobalHotkeyService? _hotkeys;
    private WindowModeController? _modes;
    private EdgeHideController? _edgeHide;
    private TrayService? _tray;
    private FontMatchController? _fontMatch;
    private bool _allowClose;
    private bool _transparentTextMode;
    private bool _transparentChromeVisible;
    private bool _transparentToolbarVisible;
    private bool _transparentSidePanelVisible;
    private bool _transparentStatusBarVisible;
    private bool _adjustingTransparentGeometry;
    private Size? _fontMatchReadingSize;
    private Brush? _transparentFrameBackground;
    private Brush? _transparentFrameBorderBrush;
    private Thickness _transparentFrameBorderThickness;
    private CornerRadius _transparentFrameCornerRadius;
    private bool _compatibleMaximized;
    private ResizeMode _compatibleRestoreResizeMode;
    private readonly DispatcherTimer _statusResetTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _transparentDragTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private readonly DispatcherTimer _transparentResizeHintTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private Point _transparentDragStart;
    private bool _transparentDragArmed;
    private readonly TransparentWindowSizePolicy _transparentWindowSizes;
    private int _readerFocusRequestVersion;
    private Thickness _transparentRestoreResizeBorder;
    private Thickness _beforeFullScreenResizeBorder;
    private CornerRadius _beforeFullScreenCorners;
    private bool _transparentNativeMoveSize;
    private bool _trackingNonClientMouse;
    private TaskCompletionSource<bool>? _firstUseCompletion;
    private Action? _rememberFirstUse;
    private bool _transparentRecoveryExplained;

    public bool IsIntroductionOpen => _firstUseCompletion is not null;
    public bool IsFontMatchInteracting => _fontMatch?.IsInteracting == true;
    public bool IsFontSampling => _fontMatch?.IsSampling == true;
    public Task RequestFontMatchAsync() => _fontMatch?.TriggerAsync() ?? Task.CompletedTask;
    public Task RequestFontMatchRegionAsync() => _fontMatch?.TriggerRegionAsync() ?? Task.CompletedTask;
    public string GetVisibleReaderSample() => ReaderContent.GetVisibleFontSample();

    public MainWindow(WorkspaceViewModel workspace)
    {
        Workspace = workspace;
        DataContext = workspace;
        InitializeComponent();
        // Keep the ordinary reading footprint inside the working area on scaled displays.
        Width = Math.Min(Width, Math.Max(320, SystemParameters.WorkArea.Width - 48));
        Height = Math.Min(Height, Math.Max(260, SystemParameters.WorkArea.Height - 48));
        _transparentWindowSizes = new TransparentWindowSizePolicy(Width, Height);
        SizeChanged += (_, _) =>
        {
            UpdateTransparentResizeCornerGeometry();
            if (_transparentTextMode && !_adjustingTransparentGeometry && _fontMatchReadingSize is null
                && WindowState == WindowState.Normal && _modes?.IsFullScreen != true)
            {
                RememberTransparentWindowBounds();
                Workspace.QueueSettingsSave();
            }
        };
        var version = typeof(MainWindow).Assembly.GetName().Version;
        Title = version is null ? "Yreader Match" : $"Yreader Match {version.Major}.{version.Minor}.{version.Build}";
        workspace.PropertyChanged += WorkspaceOnPropertyChanged;
        SourceInitialized += OnSourceInitialized;
        if (workspace.CurrentPage == PageKind.Reader && workspace.Settings.LastReading is { } saved)
        {
            // Select the saved monitor before WPF creates the native window.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = saved.Left;
            Top = saved.Top;
            SourceInitialized += RestoreReadingWindow;
        }
        Closing += OnClosing;
        Closed += OnClosed;
        StateChanged += (_, _) => { ++_readerFocusRequestVersion; UpdateMaximizedVisual(); };
        Activated += (_, _) => RefreshTransparentResizeHint();
        Deactivated += (_, _) =>
        {
            ++_readerFocusRequestVersion;
            SetTransparentResizeHint(false);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _fontMatchReadingSize is { } fixedSize)
            {
                if (_transparentTextMode)
                {
                    Width = fixedSize.Width;
                    Height = fixedSize.Height;
                }
                _fontMatchReadingSize = null;
            }
            if (!IsVisible)
            {
                ++_readerFocusRequestVersion;
                SetTransparentResizeHint(false);
                FeedbackToast.Visibility = Visibility.Collapsed;
                if (!IsFontSampling) ReaderContent.PauseAutoReading();
                CompleteFirstUse(false);
            }
        };
        _statusResetTimer.Tick += (_, _) =>
        {
            _statusResetTimer.Stop();
            FeedbackToast.Visibility = Visibility.Collapsed;
        };
        _transparentDragTimer.Tick += (_, _) =>
        {
            _transparentDragTimer.Stop();
            _transparentDragArmed = _transparentTextMode
                && Workspace.Settings.TransparentTextDragEnabled
                && Mouse.LeftButton == MouseButtonState.Pressed;
        };
        _transparentResizeHintTimer.Tick += (_, _) => RefreshTransparentResizeHint();
    }

    public WorkspaceViewModel Workspace { get; }

    public bool ChromeVisible => HeaderPanel.Visibility == Visibility.Visible;

    public bool ReaderToolbarVisible => ReaderContent.ToolbarVisible;

    public WindowModeController? Modes => _modes;

    public void SetChromeVisible(bool visible)
    {
        HeaderPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        HeaderRow.Height = visible ? new GridLength(52) : new GridLength(0);
        WindowFrame.CornerRadius = _compatibleMaximized || Workspace.IsFullScreen ? new CornerRadius(0) : new CornerRadius(12);
    }

    public void SetReaderToolbarVisible(bool visible) => ReaderContent.ToolbarVisible = visible;

    public bool ReaderSidePanelVisible => ReaderContent.SidePanelVisible;

    public void SetReaderSidePanelVisible(bool visible, bool resizeWindow = true)
    {
        var previousSuppression = _adjustingTransparentGeometry;
        if (!resizeWindow)
        {
            _adjustingTransparentGeometry = true;
        }

        try
        {
            ReaderContent.SetSidePanelVisible(visible);
        }
        finally
        {
            _adjustingTransparentGeometry = previousSuppression;
        }
    }

    public bool StatusBarVisible => false;

    public void SetStatusBarVisible(bool visible)
    {
        StatusPanel.Visibility = Visibility.Collapsed;
        StatusRow.Height = new GridLength(0);
    }

    public void SetFullScreenVisual(bool enabled)
    {
        if (Workspace.IsFullScreen == enabled) return;
        Workspace.IsFullScreen = enabled;
        var chrome = WindowChrome.GetWindowChrome(this);
        if (enabled)
        {
            _beforeFullScreenCorners = chrome.CornerRadius;
            _beforeFullScreenResizeBorder = chrome.ResizeBorderThickness;
        }
        chrome.CornerRadius = enabled ? new CornerRadius(0) : _beforeFullScreenCorners;
        chrome.ResizeBorderThickness = enabled ? new Thickness(0) : _beforeFullScreenResizeBorder;
        SetTransparentResizeHint(false);
        TransparentResizeAdorner.Visibility = _transparentTextMode && !enabled
            ? Visibility.Visible : Visibility.Collapsed;
        WindowFrame.BorderThickness = new Thickness(0);
        WindowFrame.CornerRadius = enabled || _compatibleMaximized ? new CornerRadius(0) : new CornerRadius(12);
    }

    public void RefreshReaderAppearance() => ReaderContent.RefreshAppearance();

    public void HideTransientWindowFeedback() => SetTransparentResizeHint(false);

    public IDisposable PreserveReaderPosition() => ReaderContent.PreservePosition();

    public IDisposable PreserveFontMatchLayout()
    {
        var size = _transparentTextMode ? _fontMatchReadingSize ?? new Size(Width, Height) : (Size?)null;
        var previous = _adjustingTransparentGeometry;
        _adjustingTransparentGeometry = true;
        return new FontMatchLayoutScope(this, ReaderContent.PreservePosition(), size, previous);
    }

    private sealed class FontMatchLayoutScope(MainWindow window, IDisposable position, Size? size, bool previous) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                if (size is { } fixedSize && window._transparentTextMode)
                {
                    window.Width = fixedSize.Width;
                    window.Height = fixedSize.Height;
                }
                position.Dispose();
            }
            finally { window._adjustingTransparentGeometry = previous; }
        }
    }

    public void ShowStatusToast(string message)
    {
        if (_transparentTextMode || !IsVisible || _modes?.IsBossHidden == true || string.IsNullOrWhiteSpace(message) || message == "就绪")
        {
            return;
        }

        FeedbackToastText.Text = message;
        FeedbackToast.Visibility = Visibility.Visible;
        _statusResetTimer.Stop();
        _statusResetTimer.Start();
    }

    public void RequestClose()
    {
        Close();
    }

    public void ToggleFullScreen() => _modes?.ToggleFullScreen();

    public void MinimizeWindow() => WindowState = WindowState.Minimized;

    public void ToggleMaximizeWindow()
    {
        if (Workspace.IsFullScreen) ToggleFullScreen();
        else ToggleCompatibleMaximize();
    }

    public async void CloseFromWindowButton()
    {
        if (Workspace.Settings.MinimizeOnCloseButton)
        {
            if (!_transparentTextMode && !Workspace.Settings.FirstUse.TrayCloseExplained
                && !await ShowFirstUseAsync("关闭后如何找回", "关闭按钮默认隐藏到任务栏托盘，软件仍在运行。\n\n双击 Yreader 托盘图标或右键选择“显示 Yreader”即可找回；彻底退出请右键选择“退出”。\n\n也可在设置 → 窗口行为中改成关闭即退出。", "隐藏到托盘",
                    () => Workspace.Settings.FirstUse.TrayCloseExplained = true)) return;
            ShowInTaskbar = false;
            Hide();
            return;
        }

        Close();
    }

    public void ActivateFromSecondaryInstance()
    {
        Dispatcher.Invoke(async () =>
        {
            _edgeHide?.Restore();
            if (_modes?.IsBossHidden == true)
            {
                await _modes.ToggleBossAsync();
            }
            else
            {
                ShowInTaskbar = true;
                Show();
                WindowState = WindowState.Normal;
                Activate();
            }
        });
    }

    private void OnSourceInitialized(object? sender, EventArgs args)
    {
        if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource source)
        {
            source.AddHook(WindowMessageHook);
        }

        _hotkeys = new GlobalHotkeyService(this);
        var monitors = new MonitorService(this);
        _modes = new WindowModeController(this, Workspace, monitors, _hotkeys);
        Workspace.ApplyHotkeys = bindings => _hotkeys.TryApplyAll(bindings, out var error) ? null : error;
        Workspace.ApplyReaderAppearance = RefreshReaderAppearance;
        Workspace.ConfirmEdgeHideIntroduction = () => ShowFirstUseAsync("启用鼠标移出隐藏前", OperationGuide.EdgeHide(Workspace.Settings), "启用移出隐藏",
            () => Workspace.Settings.FirstUse.EdgeHideExplained = true);
        _hotkeys.Triggered += HotkeysOnTriggered;
        if (!_hotkeys.TryApplyAll(Workspace.Settings.Hotkeys, out var registrationError))
        {
            Workspace.StatusMessage = registrationError ?? "全局快捷键注册失败。";
            Workspace.ReportSettingsProblem(Workspace.StatusMessage);
            Dispatcher.BeginInvoke(() => ShowStatusToast(Workspace.StatusMessage), DispatcherPriority.Loaded);
        }

        _edgeHide = new EdgeHideController(this, Workspace, _modes);
        _fontMatch = new FontMatchController(this);
        _tray = new TrayService(this, _modes, _edgeHide);
    }

    private IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Native resize borders do not raise WPF MouseMove/MouseUp events.
        // Observe their messages without consuming them: Windows still owns resizing and its cursor.
        if (_transparentTextMode)
        {
            if (message == WmNcMouseMove)
            {
                SetTransparentResizeHint(wParam.ToInt64() is >= 10 and <= 17);
                if (!_trackingNonClientMouse)
                {
                    var tracking = new NativeTrackMouseEvent
                    {
                        Size = (uint)Marshal.SizeOf<NativeTrackMouseEvent>(),
                        Flags = 0x00000002 | 0x00000010, // TME_LEAVE | TME_NONCLIENT
                        Window = hwnd
                    };
                    _trackingNonClientMouse = TrackMouseEvent(ref tracking);
                }
            }
            else if (message == WmNcMouseLeave)
            {
                _trackingNonClientMouse = false;
                if (!_transparentNativeMoveSize) SetTransparentResizeHint(false);
            }
            else if (message == WmEnterSizeMove)
            {
                _transparentNativeMoveSize = true;
                CancelTransparentDrag();
            }
            else if (message == WmExitSizeMove)
            {
                _transparentNativeMoveSize = false;
                SetTransparentResizeHint(false);
                // Do not take focus back if the user switched to another app during the gesture.
                if (GetForegroundWindow() == hwnd) FocusReaderWindowAfterTransition();
            }
            else if (message is 0x0100 or 0x0101 or 0x0104 or 0x0105) // Native key down/up, including the resize loop.
            {
                RefreshTransparentResizeHint();
            }
        }

        if (message != WmGetMinMaxInfo || lParam == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero)
        {
            var monitorInfo = new NativeMonitorInfo { Size = Marshal.SizeOf<NativeMonitorInfo>() };
            if (GetMonitorInfo(monitor, ref monitorInfo))
            {
                // WM_GETMINMAXINFO also constrains manually sized borderless windows.
                var bounds = monitorInfo.MonitorArea;
                var work = Workspace.IsFullScreen ? bounds : monitorInfo.WorkArea;
                limits.MaxPosition.X = work.Left - bounds.Left;
                limits.MaxPosition.Y = work.Top - bounds.Top;
                limits.MaxSize.X = work.Right - work.Left;
                limits.MaxSize.Y = work.Bottom - work.Top;
                limits.MaxTrackSize = limits.MaxSize;
            }
        }

        limits.MinTrackSize.X = 1;
        limits.MinTrackSize.Y = 1;
        Marshal.StructureToPtr(limits, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    private async void HotkeysOnTriggered(object? sender, HotkeyAction action)
    {
        if (_modes is null)
        {
            return;
        }

        switch (action)
        {
            case HotkeyAction.Boss:
                _fontMatch?.CancelForBoss();
                await _modes.ToggleBossAsync();
                break;
            case HotkeyAction.ToggleClickThrough:
                if (!_modes.IsClickThrough && !Workspace.Settings.FirstUse.ClickThroughExplained
                    && !(_transparentTextMode && _transparentRecoveryExplained)
                    && !await ShowFirstUseAsync("启用点击穿透前", OperationGuide.ClickThrough(Workspace.Settings), "开启点击穿透",
                        () => Workspace.Settings.FirstUse.ClickThroughExplained = true)) return;
                await _modes.ToggleClickThroughAsync();
                break;
            case HotkeyAction.MatchFont:
                await RequestFontMatchAsync();
                break;
        }
    }

    private void WorkspaceOnPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(WorkspaceViewModel.IsBusy))
        {
            BusyOverlay.Visibility = Workspace.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        }
        else if (args.PropertyName == nameof(WorkspaceViewModel.StatusMessage) && Workspace.CurrentPage != PageKind.Settings)
        {
            ShowStatusToast(Workspace.StatusMessage);
        }
        else if (args.PropertyName == nameof(WorkspaceViewModel.CurrentPage) && !_transparentTextMode)
        {
            var reading = Workspace.CurrentPage == PageKind.Reader;
            if (reading)
            {
                WindowFrame.Background = Brushes.Transparent;
            }
            else
            {
                WindowFrame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            }
            SetChromeVisible(!reading);
            ReaderContent.SetReadingMode(reading);
            FeedbackToast.Visibility = Visibility.Collapsed;
        }
        else if (args.PropertyName == nameof(WorkspaceViewModel.Settings)
                 && !_transparentTextMode
                 && Workspace.CurrentPage != PageKind.Reader)
        {
            WindowFrame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        }
    }

    private void HeaderPanel_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs args)
    {
        if (args.ClickCount == 2)
        {
            ToggleCompatibleMaximize();
            return;
        }

        if (args.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void MinimizeButton_OnClick(object sender, RoutedEventArgs args) => MinimizeWindow();

    private void MaximizeButton_OnClick(object sender, RoutedEventArgs args) => ToggleMaximizeWindow();

    private void CloseButton_OnClick(object sender, RoutedEventArgs args)
    {
        CloseFromWindowButton();
    }

    private void ReaderAuxiliaryButton_OnClick(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: string panel })
        {
            return;
        }

        if (Workspace.CurrentPage != PageKind.Reader)
        {
            Workspace.NavigateCommand.Execute("Reader");
        }

        ReaderContent.ToggleAuxiliaryPanel(panel);
    }

    private async void Window_OnDrop(object sender, System.Windows.DragEventArgs args)
    {
        if (args.Data.GetDataPresent(DataFormats.FileDrop) && args.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            await Workspace.ImportPathsAsync(paths.Where(path => Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(path).Equals(".epub", StringComparison.OrdinalIgnoreCase)));
        }
    }

    private async void Window_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs args)
    {
        RefreshTransparentResizeHint();
        if (IsIntroductionOpen)
        {
            if (args.Key is Key.Escape or Key.Enter)
            {
                CompleteFirstUse(args.Key == Key.Enter);
                args.Handled = true;
            }
            return;
        }
        if (_modes is null)
        {
            return;
        }

        var shortcuts = Workspace.Settings.Shortcuts;
        var focusedTextBox = Keyboard.FocusedElement as TextBox;
        if (focusedTextBox?.Tag is string tag && tag.StartsWith("Shortcut:", StringComparison.Ordinal))
        {
            return;
        }

        var focusedTextInput = focusedTextBox is not null;
        var pressedKey = args.Key == Key.System ? args.SystemKey : args.Key;
        if (Keyboard.FocusedElement is Slider && pressedKey is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)
            return;
        if (focusedTextInput && pressedKey is < Key.F1 or > Key.F24)
        {
            return;
        }

        if (ShortcutText.Matches(args, shortcuts.FullScreen))
        {
            _modes.ToggleFullScreen();
            args.Handled = true;
        }
        else if (ShortcutText.Matches(args, shortcuts.ToggleChrome))
        {
            SetChromeVisible(!ChromeVisible);
            args.Handled = true;
        }
        else if (ShortcutText.Matches(args, shortcuts.ToggleTheme))
        {
            Workspace.ToggleDarkThemeCommand.Execute(null);
            args.Handled = true;
        }
        else if (ShortcutText.Matches(args, shortcuts.ToggleTopmost))
        {
            Topmost = !Topmost;
            Workspace.StatusMessage = Topmost ? "窗口已置顶" : "已取消置顶";
            args.Handled = true;
        }
        else if (ShortcutText.Matches(args, shortcuts.AddBookmark))
        {
            await Workspace.AddBookmarkCommand.ExecuteAsync(null);
            args.Handled = true;
        }
        else if (ShortcutText.Matches(args, shortcuts.PreviousChapter))
        {
            await Workspace.PreviousChapterCommand.ExecuteAsync(null);
            args.Handled = true;
        }
        else if (ShortcutText.Matches(args, shortcuts.NextChapter))
        {
            await Workspace.NextChapterCommand.ExecuteAsync(null);
            args.Handled = true;
        }
        else if (Workspace.CurrentPage == PageKind.Reader && Workspace.CurrentChapter is not null
                 && (ShortcutText.Matches(args, shortcuts.PreviousPage)
                     || ShortcutText.Matches(args, shortcuts.PreviousPageAlternate)))
        {
            args.Handled = true;
            await ReaderContent.PreviousPageAsync();
        }
        else if (Workspace.CurrentPage == PageKind.Reader && Workspace.CurrentChapter is not null
                 && (ShortcutText.Matches(args, shortcuts.NextPage)
                     || ShortcutText.Matches(args, shortcuts.NextPageAlternate)))
        {
            args.Handled = true;
            await ReaderContent.NextPageAsync();
        }
        else if (ShortcutText.Matches(args, shortcuts.TransparentTextMode))
        {
            await RequestTransparentTextModeAsync();
            args.Handled = true;
        }
    }

    private void Window_OnPreviewMouseWheel(object sender, MouseWheelEventArgs args)
    {
        if (IsIntroductionOpen) return;
        if (Workspace.CurrentPage != PageKind.Reader)
        {
            return;
        }

        var shortcuts = Workspace.Settings.Shortcuts;
        if (ShortcutText.MatchesWheel(shortcuts.BackgroundOpacityWheel))
        {
            if (_transparentTextMode)
            {
                ToggleTransparentTextMode();
            }

            Workspace.AdjustBackgroundOpacity(args.Delta);
            args.Handled = true;
        }
        else if (ShortcutText.MatchesWheel(shortcuts.TextOpacityWheel))
        {
            Workspace.AdjustTextOpacity(args.Delta);
            args.Handled = true;
        }
    }

    private void Window_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs args)
    {
        CancelTransparentDrag();
        if (!_transparentTextMode || !Workspace.Settings.TransparentTextDragEnabled || args.ClickCount != 1)
        {
            return;
        }

        _transparentDragStart = args.GetPosition(this);
        _transparentDragTimer.Start();
    }

    private void Window_OnPreviewMouseMove(object sender, MouseEventArgs args)
    {
        var pointer = args.GetPosition(this);
        if (!_transparentNativeMoveSize)
        {
            SetTransparentResizeHint(TransparentResizeFeedback.IsNearBoundary(pointer.X, pointer.Y, ActualWidth, ActualHeight));
        }
        if (!_transparentTextMode || !Workspace.Settings.TransparentTextDragEnabled || args.LeftButton != MouseButtonState.Pressed)
        {
            CancelTransparentDrag();
            return;
        }

        var position = args.GetPosition(this);
        var moved = Math.Abs(position.X - _transparentDragStart.X) >= SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(position.Y - _transparentDragStart.Y) >= SystemParameters.MinimumVerticalDragDistance;

        if (_transparentDragTimer.IsEnabled && moved)
        {
            // Immediate dragging remains available for text selection. Only a stationary hold
            // arms window dragging, so the new gesture does not steal normal reader input.
            CancelTransparentDrag();
            return;
        }

        if (!_transparentDragArmed || !moved)
        {
            return;
        }

        CancelTransparentDrag();
        Mouse.Capture(null);
        try
        {
            DragMove();
            args.Handled = true;
        }
        catch (InvalidOperationException)
        {
            // The mouse may have been released between the move event and DragMove.
        }
        finally
        {
            // DragMove runs a native modal loop. Restore keyboard focus after it returns,
            // instead of leaving the explicit ClearFocus from the old drag path in effect.
            if (_transparentTextMode && IsActive) FocusReaderWindowAfterTransition();
        }
    }

    private void Window_OnMouseLeave(object sender, MouseEventArgs args)
    {
        if (!_transparentNativeMoveSize)
        {
            // Entering a native resize strip can also look like leaving the WPF client area.
            // Keep feedback there; native leave tracking hides it when the pointer really exits.
            var pointer = args.GetPosition(this);
            SetTransparentResizeHint(TransparentResizeFeedback.IsNearBoundary(pointer.X, pointer.Y, ActualWidth, ActualHeight));
        }
    }

    private void Window_OnKeyUp(object sender, System.Windows.Input.KeyEventArgs args) => RefreshTransparentResizeHint();

    private void RefreshTransparentResizeHint()
    {
        if (!_transparentTextMode || !IsActive || !IsVisible
            || PresentationSource.FromVisual(this) is null || !GetCursorPos(out var cursor))
        {
            SetTransparentResizeHint(false);
            return;
        }
        // Native screen coordinates remain current even when the mouse is stationary
        // on a non-client grip and WPF receives neither a MouseMove nor a KeyUp.
        var pointer = PointFromScreen(new Point(cursor.X, cursor.Y));
        SetTransparentResizeHint(TransparentResizeFeedback.IsNearBoundary(pointer.X, pointer.Y, ActualWidth, ActualHeight));
    }

    private void SetTransparentResizeHint(bool nearBoundary)
    {
        var eligible = nearBoundary && _transparentTextMode && IsActive && IsVisible
            && WindowState == WindowState.Normal && _modes?.IsClickThrough != true
            && ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        // Only poll while the pointer is in a candidate edge zone. This handles pressing
        // or releasing Ctrl without moving the mouse, including Windows' modal resize loop.
        if (eligible) _transparentResizeHintTimer.Start();
        else _transparentResizeHintTimer.Stop();
        TransparentResizeHint.Visibility = eligible && TransparentResizeFeedback.ShouldReveal(true, ReadResizeHintModifiers())
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ModifierKeys ReadResizeHintModifiers()
    {
        static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        var modifiers = ModifierKeys.None;
        if (Down(0x11)) modifiers |= ModifierKeys.Control;
        if (Down(0x10)) modifiers |= ModifierKeys.Shift;
        if (Down(0x12)) modifiers |= ModifierKeys.Alt;
        if (Down(0x5B) || Down(0x5C)) modifiers |= ModifierKeys.Windows;
        return modifiers;
    }

    private void UpdateTransparentResizeCornerGeometry()
    {
        var width = Math.Max(0, ActualWidth - 6);
        var height = Math.Max(0, ActualHeight - 6);
        var geometry = TransparentResizeFeedback.CreateCornerGeometry(width, height);
        TransparentResizeLightCorners.Data = geometry;
        TransparentResizeDarkCorners.Data = geometry;
        var boundary = new RectangleGeometry(new Rect(0, 0, width, height));
        boundary.Freeze();
        TransparentResizeLightBoundary.Data = boundary;
        TransparentResizeDarkBoundary.Data = boundary;
    }

    private void Window_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs args) => CancelTransparentDrag();

    private void CancelTransparentDrag()
    {
        _transparentDragTimer.Stop();
        _transparentDragArmed = false;
    }

    private void ToggleTransparentTextMode()
    {
        _fontMatchReadingSize = null;
        CancelTransparentDrag();
        FeedbackToast.Visibility = Visibility.Collapsed;
        SetTransparentResizeHint(false);
        UpdateLayout();
        Point? readingOrigin = _transparentTextMode && WindowState != WindowState.Minimized
            && ReaderContent.ReaderSurfaceOriginOnScreen(out var origin) ? origin : null;
        using var readingPosition = PreserveReaderPosition();
        if (_modes?.IsFullScreen == true) _modes.ToggleFullScreen();
        if (!_transparentTextMode)
        {
            if (Workspace.CurrentPage != PageKind.Reader) return;
            var restorePosition = _transparentWindowSizes.HasTransparentPosition;
            if (!ReaderContent.ReaderSurfaceBoundsOnScreen(out var readerBounds))
            {
                // A previously resized strip can leave no reader surface behind normal-mode chrome.
                if (!restorePosition) return;
                readerBounds = new Rect(Left, Top, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight));
            }
            var transparentBounds = _transparentWindowSizes.GetTransparentBounds(Workspace.Settings.TransparentWindow,
                readerBounds.Left, readerBounds.Top, readerBounds.Width, readerBounds.Height);

            _transparentChromeVisible = ChromeVisible;
            _transparentToolbarVisible = ReaderToolbarVisible;
            _transparentSidePanelVisible = ReaderSidePanelVisible;
            _transparentStatusBarVisible = StatusBarVisible;
            _transparentFrameBackground = WindowFrame.Background;
            _transparentFrameBorderBrush = WindowFrame.BorderBrush;
            _transparentFrameBorderThickness = WindowFrame.BorderThickness;
            _transparentFrameCornerRadius = WindowFrame.CornerRadius;
            _transparentRestoreResizeBorder = WindowChrome.GetWindowChrome(this).ResizeBorderThickness;
            _transparentTextMode = true;
            _adjustingTransparentGeometry = true;
            WindowState = WindowState.Normal;
            SetChromeVisible(false);
            SetReaderToolbarVisible(false);
            SetReaderSidePanelVisible(false);
            SetStatusBarVisible(false);
            // Exactly one minimum-alpha hit surface. The reader's nested surfaces stay fully transparent.
            WindowFrame.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            WindowFrame.BorderBrush = Brushes.Transparent;
            WindowFrame.BorderThickness = new Thickness(0);
            WindowFrame.CornerRadius = new CornerRadius(0);
            WindowChrome.GetWindowChrome(this).ResizeBorderThickness = new Thickness(10);
            TransparentResizeAdorner.Visibility = Visibility.Visible;
            ReaderContent.SetTransparentTextMode(true);
            ApplyReadingWindowBounds(transparentBounds.Left, transparentBounds.Top, transparentBounds.Width, transparentBounds.Height,
                preserveOrigin: restorePosition);
            _adjustingTransparentGeometry = false;
        }
        else
        {
            RememberTransparentWindowBounds();
            var settings = Workspace.Settings.TransparentWindow;
            var bounds = _transparentWindowSizes.GetNormalBounds(settings, Left, Top, ActualWidth, ActualHeight);
            _transparentTextMode = false;
            TransparentResizeAdorner.Visibility = Visibility.Collapsed;
            WindowChrome.GetWindowChrome(this).ResizeBorderThickness = _transparentRestoreResizeBorder;
            _adjustingTransparentGeometry = true;
            ApplyReadingWindowBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height, preserveOrigin: true);
            SetChromeVisible(_transparentChromeVisible);
            SetReaderToolbarVisible(_transparentToolbarVisible);
            SetReaderSidePanelVisible(_transparentSidePanelVisible);
            SetStatusBarVisible(_transparentStatusBarVisible);
            WindowFrame.Background = _transparentFrameBackground;
            WindowFrame.BorderBrush = _transparentFrameBorderBrush;
            WindowFrame.BorderThickness = _transparentFrameBorderThickness;
            WindowFrame.CornerRadius = _transparentFrameCornerRadius;
            ReaderContent.SetTransparentTextMode(false);
            _adjustingTransparentGeometry = false;
            Workspace.QueueSettingsSave();
        }
        UpdateLayout();
        if (readingOrigin is { } target) AlignReaderSurface(target);
        FocusReaderWindowAfterTransition();
    }

    public async Task RequestTransparentTextModeAsync()
    {
        if (!_transparentTextMode)
        {
            if (Workspace.CurrentPage != PageKind.Reader || Workspace.CurrentChapter is null) return;
            if (!Workspace.Settings.FirstUse.TransparentModeExplained
                && !await ShowFirstUseAsync("进入纯文字透明模式前", OperationGuide.TransparentMode(Workspace.Settings), "进入透明模式", () =>
                {
                    Workspace.Settings.FirstUse.TransparentModeExplained = true;
                    // This explanation also teaches the global click-through recovery path.
                    Workspace.Settings.FirstUse.ClickThroughExplained = true;
                })) return;
            _transparentRecoveryExplained = true;
        }
        ToggleTransparentTextMode();
    }

    private Task<bool> ShowFirstUseAsync(string title, string explanation, string acceptText, Action remember)
    {
        // Never introduce a visible teaching layer into a hidden or transparent session.
        if (_transparentTextMode || !IsVisible || _modes?.IsBossHidden == true || IsIntroductionOpen) return Task.FromResult(false);
        ReaderContent.PauseAutoReading();
        _rememberFirstUse = remember;
        _firstUseCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FirstUseTitle.Text = title;
        FirstUseText.Text = explanation;
        FirstUseAccept.Content = acceptText;
        FirstUseRemember.IsChecked = true;
        FirstUseOverlay.Visibility = Visibility.Visible;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        FirstUseAccept.Focus();
        return _firstUseCompletion.Task;
    }

    private void FirstUseAccept_OnClick(object sender, RoutedEventArgs args) => CompleteFirstUse(true);
    private void FirstUseCancel_OnClick(object sender, RoutedEventArgs args) => CompleteFirstUse(false);

    private void CompleteFirstUse(bool accepted)
    {
        var completion = _firstUseCompletion;
        if (completion is null) return;
        if (accepted && FirstUseRemember.IsChecked == true)
        {
            _rememberFirstUse?.Invoke();
            Workspace.QueueSettingsSave();
        }
        _firstUseCompletion = null;
        _rememberFirstUse = null;
        FirstUseOverlay.Visibility = Visibility.Collapsed;
        completion.TrySetResult(accepted);
    }

    public async Task RestoreNormalReadingAsync()
    {
        CompleteFirstUse(false);
        if (ReaderContent.CurrentCharacterOffset is { } offset) await Workspace.UpdateCurrentOffsetAsync(offset);
        using var readingPosition = PreserveReaderPosition();
        ReaderContent.PauseAutoReading();
        _edgeHide?.Restore();
        if (_modes?.IsBossHidden == true) await _modes.ToggleBossAsync();
        if (_modes?.IsFullScreen == true) _modes.ToggleFullScreen();
        _modes?.ForceDisableClickThrough(showFeedback: false);
        Workspace.DisableEdgeHide();
        Point? readingOrigin = _transparentTextMode && WindowState != WindowState.Minimized
            && ReaderContent.ReaderSurfaceOriginOnScreen(out var origin) ? origin : null;
        if (_transparentTextMode) ToggleTransparentTextMode();
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Topmost = false;
        await RestoreNormalReadingLayoutAsync(readingOrigin);
        FocusReaderWindowAfterTransition();
    }

    private async Task RestoreNormalReadingLayoutAsync(Point? readingOrigin)
    {
        ApplyReadingWindowBounds(Left, Top, Math.Max(640, ActualWidth), Math.Max(400, ActualHeight), preserveOrigin: readingOrigin.HasValue);
        if (Workspace.CurrentChapter is not null)
        {
            await Workspace.NavigateCommand.ExecuteAsync("Reader");
            SetReaderSidePanelVisible(true, resizeWindow: false);
            SetReaderToolbarVisible(true);
        }
        else await Workspace.NavigateCommand.ExecuteAsync("Library");
        UpdateLayout();
        if (readingOrigin is { } target) AlignReaderSurface(target);
        Workspace.QueueSettingsSave();
    }

    public async Task OpenOperationGuideAsync()
    {
        if (_transparentTextMode || !IsVisible || _modes?.IsClickThrough == true || _modes?.IsBossHidden == true)
            await RestoreNormalReadingAsync();
        if (Workspace.CurrentPage == PageKind.Reader && ReaderContent.CurrentCharacterOffset is { } offset)
            await Workspace.UpdateCurrentOffsetAsync(offset);
        await Workspace.NavigateCommand.ExecuteAsync("Guide");
        ShowInTaskbar = true;
        Show();
        Activate();
    }

    public void PauseAutoReading() => ReaderContent.PauseAutoReading();

    private async void GuideButton_OnClick(object sender, RoutedEventArgs args) => await OpenOperationGuideAsync();

    private void FocusReaderWindowAfterTransition()
    {
        if (!IsVisible || WindowState == WindowState.Minimized || IsFontMatchInteracting) return;
        var version = ++_readerFocusRequestVersion;
        Activate();
        Focusable = true;
        FocusManager.SetFocusedElement(this, this);
        Focus();
        Keyboard.Focus(this);
        // Collapsing the old focused controls can schedule a later focus update.
        // Focus the window again once layout and reading-position restoration have completed.
        Dispatcher.BeginInvoke(() =>
        {
            if (version != _readerFocusRequestVersion || !IsVisible || WindowState == WindowState.Minimized || IsFontMatchInteracting) return;
            Activate();
            FocusManager.SetFocusedElement(this, this);
            Focus();
            Keyboard.Focus(this);
        }, DispatcherPriority.ContextIdle);
    }

    internal void HideForFontMatching()
    {
        PrepareForFontSampling();
        if (_transparentTextMode)
        {
            _fontMatchReadingSize ??= new Size(Width, Height);
            _transparentWindowSizes.RememberBounds(Workspace.Settings.TransparentWindow, Left, Top,
                _fontMatchReadingSize.Value.Width, _fontMatchReadingSize.Value.Height);
        }
        ReaderContent.PauseAutoReading();
        // Keep the document/session alive. Only a deliberate tray action should reveal the reader again.
        Hide();
        ShowInTaskbar = false;
    }

    internal void PrepareForFontSampling()
    {
        ++_readerFocusRequestVersion;
        CancelTransparentDrag();
    }

    private void RememberTransparentWindowBounds()
    {
        if (!_transparentTextMode || _modes?.IsFullScreen == true) return;
        _transparentWindowSizes.RememberBounds(Workspace.Settings.TransparentWindow, Left, Top, ActualWidth, ActualHeight);
    }

    private void AlignReaderSurface(Point target)
    {
        // Measure actual chrome/sidebar offsets, including user-resized drawers. Moving only
        // the frame leaves the viewport anchor and pending reading-position restoration intact.
        for (var pass = 0; pass < 2; pass++)
        {
            UpdateLayout();
            if (!ReaderContent.ReaderSurfaceOriginOnScreen(out var current)) return;
            var delta = target - current;
            if (Math.Abs(delta.X) < .01 && Math.Abs(delta.Y) < .01) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left += delta.X;
            Top += delta.Y;
        }
        UpdateLayout();
    }

    private void ApplyReadingWindowBounds(double left, double top, double width, double height, bool preserveOrigin = false)
    {
        var monitors = new MonitorService(this);
        var monitor = monitors.GetNearestMonitor(left, top, width, height);
        var bounds = monitors.ClampToVisibleArea(left, top, width, height, monitor.DeviceName);
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowState = WindowState.Normal;
        // On exit, keep the exact current top-left even if the larger window extends beyond a screen edge.
        Left = preserveOrigin ? left : bounds.Left;
        Top = preserveOrigin ? top : bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
    }

    private void ToggleCompatibleMaximize()
    {
        if (WindowState != WindowState.Maximized)
        {
            _compatibleRestoreResizeMode = ResizeMode;
            ResizeMode = ResizeMode.CanResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            ResizeMode = _compatibleRestoreResizeMode;
        }

        UpdateMaximizedVisual();
    }

    private void UpdateMaximizedVisual()
    {
        SetTransparentResizeHint(false);
        TransparentResizeAdorner.Visibility = _transparentTextMode && WindowState == WindowState.Normal && !Workspace.IsFullScreen
            ? Visibility.Visible : Visibility.Collapsed;
        _compatibleMaximized = WindowState == WindowState.Maximized;
        WindowFrame.BorderThickness = new Thickness(0);
        WindowFrame.CornerRadius = _compatibleMaximized || Workspace.IsFullScreen ? new CornerRadius(0) : new CornerRadius(12);
        MaximizeIcon.Data = Geometry.Parse(_compatibleMaximized
            ? "M5,3 L13,3 L13,11 M3,5 L11,5 L11,13 L3,13 Z"
            : "M3,3 L13,3 L13,13 L3,13 Z");
        MaximizeButton.ToolTip = _compatibleMaximized ? "还原" : "最大化";
        MaximizeTitleBar.Visibility = _compatibleMaximized ? Visibility.Collapsed : Visibility.Visible;
        ReaderContent.UpdateMaximizeVisual(_compatibleMaximized);
    }

    private async void OnClosing(object? sender, CancelEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }

        args.Cancel = true;
        _allowClose = true;
        _fontMatch?.CancelForBoss();
        RememberTransparentWindowBounds();
        Workspace.Settings.LastReading = CaptureReadingWindow();
        var offset = Workspace.Settings.LastReading is not null ? ReaderContent.CaptureExitOffset() : null;
        Hide();
        ShowInTaskbar = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1.5));
            await Workspace.ShutdownAsync(timeout.Token, offset);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
        }
        finally
        {
            Close();
        }
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        _fontMatch?.Dispose();
        _tray?.Dispose();
        _edgeHide?.Dispose();
        _hotkeys?.Dispose();
        Application.Current.Shutdown();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackMouseEvent(ref NativeTrackMouseEvent tracking);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTrackMouseEvent
    {
        public uint Size;
        public uint Flags;
        public IntPtr Window;
        public uint HoverTime;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref NativeMonitorInfo monitorInfo);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct NativeMonitorInfo
    {
        public int Size;
        public NativeRect MonitorArea;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }
}
