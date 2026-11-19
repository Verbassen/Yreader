using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Yreader.App.Fonts;

/// <summary>A non-activating matching card can close on Esc while the source app keeps focus.</summary>
internal sealed class FontEscapeShortcut : IDisposable
{
    private const int HotkeyId = 0x4F46;
    private readonly Window _window;
    private readonly Action _close;
    private HwndSource? _source;
    private IntPtr _handle;
    private bool _registered;
    private bool _disposed;

    public FontEscapeShortcut(Window window, Action close)
    {
        _window = window; _close = close;
        window.SourceInitialized += SourceInitialized;
        window.IsVisibleChanged += VisibilityChanged;
        window.Closed += Closed;
    }

    private void SourceInitialized(object? sender, EventArgs args)
    {
        _handle = new WindowInteropHelper(_window).Handle;
        _source = HwndSource.FromHwnd(_handle);
        _source?.AddHook(Message);
        Update();
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => Update();
    private void Closed(object? sender, EventArgs args) => Dispose();

    private void Update()
    {
        if (_disposed || _handle == IntPtr.Zero) return;
        if (_window.IsVisible && !_registered)
            _registered = RegisterHotKey(_handle, HotkeyId, 0x4000, 0x1B);
        else if (!_window.IsVisible && _registered) Release();
    }

    private IntPtr Message(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam.ToInt32() == HotkeyId && _registered)
        {
            handled = true;
            _window.Dispatcher.BeginInvoke(() => { if (!_disposed && _window.IsVisible) _close(); }, DispatcherPriority.Input);
        }
        return IntPtr.Zero;
    }

    private void Release()
    {
        if (_registered) UnregisterHotKey(_handle, HotkeyId);
        _registered = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Release();
        _source?.RemoveHook(Message);
        _source = null;
        _window.SourceInitialized -= SourceInitialized;
        _window.IsVisibleChanged -= VisibilityChanged;
        _window.Closed -= Closed;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr handle, int id);
}
