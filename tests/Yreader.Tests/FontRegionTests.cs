using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Yreader.App.Fonts;

namespace Yreader.Tests;

internal static class FontRegionTests
{
    internal static void VerifyEscapeCancelsRealSelector()
    {
        var (sample, _, _) = LineSpacingTests.Fixture([20, 50, 80, 110]);
        foreach (var (systemKey, native, dragging) in new[] { (false, false, false), (true, false, true), (false, true, true) })
        {
            var selector = new FontRegionWindow(sample, 1);
            var handled = false;
            var captured = false;
            var captureState = string.Empty;
            selector.Loaded += (_, _) => selector.Dispatcher.BeginInvoke(() =>
            {
                var handle = new WindowInteropHelper(selector).Handle;
                if (dragging)
                {
                    var surface = ((Grid)selector.Content).Children.OfType<Canvas>().Single();
                    // Initialize this real HWND's mouse input provider before taking capture.
                    SendMessage(handle, 0x0200, IntPtr.Zero, new IntPtr((10 << 16) | 10));
                    captured = surface.CaptureMouse();
                    captureState = $"visible={surface.IsVisible}, enabled={surface.IsEnabled}, size={surface.ActualWidth}x{surface.ActualHeight}, windowVisible={selector.IsVisible}";
                }
                if (native)
                {
                    var id = (int)typeof(FontRegionWindow).GetField("EscapeHotkeyId", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
                    SendMessage(handle, 0x0312, new IntPtr(id), new IntPtr(0x1B0000));
                    handled = !selector.IsVisible;
                }
                else
                {
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, HwndSource.FromHwnd(handle), 0, Key.Escape)
                        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    if (systemKey)
                        typeof(KeyEventArgs).GetMethod("MarkSystem", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(args, null);
                    selector.RaiseEvent(args);
                    handled = args.Handled;
                }
                if (selector.IsVisible) selector.Close(); // Keep a failing test from trapping the desktop.
            }, DispatcherPriority.ContextIdle);
            try
            {
                Assert.NotEqual(true, selector.ShowDialog());
                Assert.True(handled, systemKey ? "Esc must also cancel while Alt is still held." : "Esc must cancel selection.");
                if (dragging) Assert.True(captured, "The dragging fixture must own mouse capture before cancellation: " + captureState);
                Assert.Null(selector.SelectedRegion);
                Assert.Null(Mouse.Captured);
            }
            finally { selector.Close(); }
        }
    }

    internal static void VerifyTemporaryEscapeRegistration()
    {
        const int probeId = 0x1FFE;
        var initiallyAvailable = RegisterHotKey(IntPtr.Zero, probeId, 0x4000, 0x1B);
        if (!initiallyAvailable) return; // Respect an unrelated application already owning Esc.
        UnregisterHotKey(IntPtr.Zero, probeId);
        var (sample, _, _) = LineSpacingTests.Fixture([20, 50, 80, 110]);
        var selector = new FontRegionWindow(sample, 1);
        var protectedWhileOpen = false;
        selector.Loaded += (_, _) => selector.Dispatcher.BeginInvoke(() =>
        {
            var available = RegisterHotKey(IntPtr.Zero, probeId, 0x4000, 0x1B);
            protectedWhileOpen = !available;
            if (available) UnregisterHotKey(IntPtr.Zero, probeId);
            selector.Close();
        }, DispatcherPriority.ContextIdle);
        try
        {
            selector.ShowDialog();
            Assert.True(protectedWhileOpen, "Selection needs a temporary Esc route even if keyboard focus remains in the source app.");
            var availableAfterClose = RegisterHotKey(IntPtr.Zero, probeId, 0x4000, 0x1B);
            if (availableAfterClose) UnregisterHotKey(IntPtr.Zero, probeId);
            Assert.True(availableAfterClose, "Closing the selector must release Esc for other applications.");
        }
        finally { selector.Close(); }
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr handle, int id);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
}
