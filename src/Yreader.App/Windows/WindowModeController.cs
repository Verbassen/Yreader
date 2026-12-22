using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Yreader.App.ViewModels;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.App.Windows;

public sealed class WindowModeController : IWindowModeController
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExLayered = 0x00080000L;
    private readonly MainWindow _window;
    private readonly WorkspaceViewModel _workspace;
    private readonly IMonitorService _monitors;
    private readonly IGlobalHotkeyService _hotkeys;
    private readonly SemaphoreSlim _transition = new(1, 1);
    private WindowSnapshot? _bossSnapshot;
    private WindowSnapshot? _fullScreenSnapshot;
    private WindowState _fullScreenPreviousState;
    private ResizeMode _fullScreenPreviousResizeMode;
    private bool _fullScreenSidePanelVisible;
    private bool _fullScreenStatusBarVisible;

    public WindowModeController(MainWindow window, WorkspaceViewModel workspace, IMonitorService monitors, IGlobalHotkeyService hotkeys)
    {
        _window = window;
        _workspace = workspace;
        _monitors = monitors;
        _hotkeys = hotkeys;
    }

    public bool IsBossHidden { get; private set; }
    public bool IsClickThrough { get; private set; }
    public bool IsFullScreen { get; private set; }

    // Persist the window underneath F11 so leaving full screen after a restart
    // restores the original dimensions, sidebar and pin state.
    internal (WindowSnapshot Window, bool Maximized, bool SidePanel)? BeforeFullScreen =>
        _fullScreenSnapshot is { } snapshot
            ? (snapshot, _fullScreenPreviousState == WindowState.Maximized, _fullScreenSidePanelVisible)
            : null;

    public async Task ToggleBossAsync()
    {
        await _transition.WaitAsync();
        try
        {
            if (!IsBossHidden)
            {
                await _workspace.SaveProgressAsync();
                _bossSnapshot = CaptureSnapshot();
                IsBossHidden = true;
                _window.Hide();
            }
            else
            {
                IsBossHidden = false;
                if (IsFullScreen) FitFullScreen();
                else RestoreBounds(_bossSnapshot);
                if (_bossSnapshot is { } snapshot) _window.ShowInTaskbar = snapshot.ShowInTaskbar;
                _window.Show();
                _window.Activate();
                _bossSnapshot = null;
            }
        }
        finally
        {
            _transition.Release();
        }
    }

    public async Task<bool> ToggleClickThroughAsync()
    {
        await _transition.WaitAsync();
        try
        {
            if (!IsClickThrough && !_hotkeys.IsRegistered(HotkeyAction.ToggleClickThrough))
            {
                _workspace.StatusMessage = "关闭点击穿透的全局快捷键不可用，已拒绝开启。";
                return false;
            }

            SetClickThrough(!IsClickThrough);
            _window.ShowStatusToast(IsClickThrough ? "点击穿透：已开启" : "点击穿透：已关闭");
            return true;
        }
        finally
        {
            _transition.Release();
        }
    }

    public void ToggleFullScreen()
    {
        using var position = _window.PreserveReaderPosition();
        if (!IsFullScreen)
        {
            _fullScreenSnapshot = CaptureSnapshot();
            _fullScreenPreviousState = _window.WindowState;
            _fullScreenPreviousResizeMode = _window.ResizeMode;
            _fullScreenSidePanelVisible = _window.ReaderSidePanelVisible;
            _fullScreenStatusBarVisible = _window.StatusBarVisible;
            IsFullScreen = true;
            _window.SetFullScreenVisual(true);
            _window.WindowState = WindowState.Normal;
            _window.SetChromeVisible(false);
            _window.SetReaderToolbarVisible(false);
            _window.SetReaderSidePanelVisible(false, resizeWindow: false);
            _window.SetStatusBarVisible(false);
            _window.ResizeMode = ResizeMode.NoResize;

            FitFullScreen();
            _window.Topmost = true;
        }
        else
        {
            IsFullScreen = false;
            _window.SetFullScreenVisual(false);
            _window.ResizeMode = _fullScreenPreviousResizeMode;
            RestoreSnapshot(_fullScreenSnapshot);
            _window.SetReaderSidePanelVisible(_fullScreenSidePanelVisible, resizeWindow: false);
            _window.SetStatusBarVisible(_fullScreenStatusBarVisible);
            _window.WindowState = _fullScreenPreviousState;
            _fullScreenSnapshot = null;
        }
    }

    private void FitFullScreen()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        var bounds = System.Windows.Forms.Screen.FromHandle(handle).Bounds;
        var transform = PresentationSource.FromVisual(_window)?.CompositionTarget?.TransformFromDevice
            ?? System.Windows.Media.Matrix.Identity;
        var area = Rect.Transform(new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height), transform);
        _window.Left = area.Left;
        _window.Top = area.Top;
        _window.Width = area.Width;
        _window.Height = area.Height;
    }

    public void ForceDisableClickThrough(bool showFeedback = true)
    {
        if (IsClickThrough)
        {
            SetClickThrough(false);
            if (showFeedback) _window.ShowStatusToast("点击穿透：已关闭");
        }
    }

    private void SetClickThrough(bool enabled)
    {
        if (enabled) _window.HideTransientWindowFeedback();
        var handle = new WindowInteropHelper(_window).Handle;
        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        style = enabled ? style | WsExTransparent | WsExLayered : style & ~WsExTransparent;
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(style));
        IsClickThrough = enabled;
    }

    private WindowSnapshot CaptureSnapshot()
    {
        var bounds = _window.WindowState == WindowState.Normal
            ? new Rect(_window.Left, _window.Top,
                _window.ActualWidth > 0 ? _window.ActualWidth : _window.Width,
                _window.ActualHeight > 0 ? _window.ActualHeight : _window.Height)
            : _window.RestoreBounds;
        var monitor = _monitors.GetNearestMonitor(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        return new WindowSnapshot(bounds.Left, bounds.Top, bounds.Width, bounds.Height, monitor.DeviceName,
            _window.Topmost, _window.ShowInTaskbar, _window.ChromeVisible, _window.ReaderToolbarVisible,
            _workspace.Settings.Appearance.BackgroundOpacity, _workspace.Settings.Appearance.TextOpacity,
            IsClickThrough, IsFullScreen);
    }

    private void RestoreSnapshot(WindowSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        RestoreBounds(snapshot);
        _window.Topmost = snapshot.Topmost;
        _window.ShowInTaskbar = snapshot.ShowInTaskbar;
        _window.SetChromeVisible(snapshot.ChromeVisible);
        _window.SetReaderToolbarVisible(snapshot.ToolbarVisible);
        _workspace.Settings.Appearance.BackgroundOpacity = snapshot.BackgroundOpacity;
        _workspace.Settings.Appearance.TextOpacity = snapshot.TextOpacity;
        SetClickThrough(snapshot.ClickThrough);
        _window.RefreshReaderAppearance();
    }

    private void RestoreBounds(WindowSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        var clamped = _monitors.ClampToVisibleArea(snapshot.Left, snapshot.Top, snapshot.Width, snapshot.Height, snapshot.MonitorDeviceName);
        ApplyBounds(clamped);
    }

    private void ApplyBounds((double Left, double Top, double Width, double Height) bounds)
    {
        _window.WindowState = WindowState.Normal;
        _window.Left = bounds.Left;
        _window.Top = bounds.Top;
        _window.Width = bounds.Width;
        _window.Height = bounds.Height;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hwnd, int index, int value);

    private static IntPtr GetWindowLongPtr(IntPtr hwnd, int index) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : new IntPtr(GetWindowLong32(hwnd, index));

    private static IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hwnd, index, value) : new IntPtr(SetWindowLong32(hwnd, index, value.ToInt32()));
}
