using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;

namespace Yreader.App.Fonts;

/// <summary>Only restores a visible native window hidden by this capture. Never shows an iconic window.</summary>
public sealed class FontCaptureVisibility : IDisposable
{
    private readonly Window _window;
    private readonly IntPtr _handle;
    private readonly Func<bool> _canRestore;
    private readonly WindowState _state;
    private readonly bool _wpfVisible;
    private readonly IntPtr _previousWindow;
    public bool WasHidden { get; }
    private bool _disposed;

    public static async Task<FontCaptureVisibility> PrepareAsync(Window window, Drawing.Rectangle sampleArea, Func<bool> canRestore, CancellationToken cancellationToken)
    {
        // Decide occlusion only after the user's switch to the source application has reached the compositor.
        await WaitForRepaintAsync(window, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var visibility = new FontCaptureVisibility(window, sampleArea, canRestore);
        return visibility;
    }

    public FontCaptureVisibility(Window window, Drawing.Rectangle sampleArea, Func<bool> canRestore)
    {
        _window = window; _canRestore = canRestore;
        _state = window.WindowState;
        _handle = new WindowInteropHelper(window).Handle;
        // WPF's state can lag a native minimize transition. Both views must permit taking a visible snapshot.
        if (_handle == IntPtr.Zero || _state == WindowState.Minimized || IsIconic(_handle) || !IsWindowVisible(_handle) || IsCloaked(_handle)) return;
        if (!GetWindowRect(_handle, out var rectangle)
            || !Drawing.Rectangle.FromLTRB(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom).IntersectsWith(sampleArea)) return;
        var overlap = Drawing.Rectangle.Intersect(sampleArea, Drawing.Rectangle.FromLTRB(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom));
        if (IsCoveredByOtherWindows(_handle, overlap)) return;
        WasHidden = true;
        _wpfVisible = window.IsVisible;
        _previousWindow = GetWindow(_handle, 3); // GW_HWNDPREV, for restoring the original stacking position.
        // Keep the layered renderer's visibility in sync with the HWND. Hiding only the HWND leaves
        // WPF rendering a "visible" transparent surface while its native target is hidden.
        if (_wpfVisible) window.Hide();
        else ShowWindow(_handle, 0); // Also support native-only windows which WPF never showed.
    }

    public async Task<T> CaptureAfterRepaintAsync<T>(Func<T> capture, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Always wait after all reader/card hides, including an already-hidden or occluded reader.
        // A prior flush is not a guarantee that the card's layered surface has left the desktop frame.
        await WaitForRepaintAsync(_window, cancellationToken, 180);
        cancellationToken.ThrowIfCancellationRequested();
        return capture();
    }

    internal static async Task WaitForRepaintAsync(Window window, CancellationToken cancellationToken, int settleMilliseconds = 50)
    {
        // A single DwmFlush does not let the other application's pending paint messages run.
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle, cancellationToken);
        DwmFlush();
        await Task.Delay(settleMilliseconds, cancellationToken);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle, cancellationToken);
        DwmFlush();
    }

    private static bool IsCoveredByOtherWindows(IntPtr reader, Drawing.Rectangle overlap)
    {
        var remaining = new List<Drawing.Rectangle> { overlap };
        var count = 0;
        for (var window = GetTopWindow(IntPtr.Zero); window != IntPtr.Zero && window != reader && count++ < 2048; window = GetWindow(window, 2))
        {
            if (!IsWindowVisible(window) || IsIconic(window) || IsCloaked(window) || !IsOpaque(window)) continue;
            if (!GetWindowRect(window, out var rectangle)) continue;
            // DWM frame bounds omit the invisible resize margins which cannot cover reader pixels.
            var cover = Drawing.Rectangle.FromLTRB(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
            if (DwmGetFrameBounds(window, 9, out var frame, Marshal.SizeOf<NativeRect>()) == 0
                && frame.Right > frame.Left && frame.Bottom > frame.Top)
                cover = Drawing.Rectangle.Intersect(cover, Drawing.Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom));
            var next = new List<Drawing.Rectangle>();
            foreach (var part in remaining)
            {
                var cut = Drawing.Rectangle.Intersect(part, cover);
                if (cut.Width <= 0 || cut.Height <= 0) { next.Add(part); continue; }
                Add(part.Left, part.Top, part.Width, cut.Top - part.Top);
                Add(part.Left, cut.Bottom, part.Width, part.Bottom - cut.Bottom);
                Add(part.Left, cut.Top, cut.Left - part.Left, cut.Height);
                Add(cut.Right, cut.Top, part.Right - cut.Right, cut.Height);
                void Add(int x, int y, int width, int height) { if (width > 0 && height > 0) next.Add(new(x, y, width, height)); }
            }
            remaining = next;
            if (remaining.Count == 0) return true;
            if (remaining.Count > 128) return false; // Prefer a clean temporary hide over uncertain complex coverage.
        }
        return false;
    }

    private static bool IsCloaked(IntPtr hwnd) => DwmGetCloaked(hwnd, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static bool IsOpaque(IntPtr hwnd)
    {
        var style = GetWindowLongPtr(hwnd, -20).ToInt64();
        if ((style & 0x20) != 0) return false;
        if ((style & 0x80000) == 0) return true;
        return GetLayeredWindowAttributes(hwnd, out _, out var alpha, out var flags) && (flags & 1) == 0 && (flags & 2) != 0 && alpha == 255;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (WasHidden && _canRestore() && IsWindow(_handle) && !IsIconic(_handle)
            && _window.WindowState == _state)
        {
            if (_wpfVisible)
            {
                var activate = _window.ShowActivated;
                try { _window.ShowActivated = false; _window.Show(); }
                finally { _window.ShowActivated = activate; }
                var after = IsWindow(_previousWindow) ? _previousWindow : _window.Topmost ? new IntPtr(-1) : IntPtr.Zero;
                SetWindowPos(_handle, after, 0, 0, 0, 0, 0x0213); // Restore stacking without moving, resizing or activation.
                return;
            }
            // SW_SHOWNA does not activate, but still raises an occluded background reader.
            // Show it atomically without changing its own or its owner's Z-order.
            SetWindowPos(_handle, IntPtr.Zero, 0, 0, 0, 0, 0x0257);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rectangle);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint color, out byte alpha, out uint flags);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetCloaked(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetFrameBounds(IntPtr hwnd, int attribute, out NativeRect value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
