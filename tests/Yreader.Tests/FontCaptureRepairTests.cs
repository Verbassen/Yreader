using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yreader.App.Fonts;

namespace Yreader.Tests;

internal static class FontCaptureRepairTests
{
    internal static void VerifyLatePaintIsNotCaptured()
    {
        var window = new Window();
        var bitmap = new RenderTargetBitmap(8, 8, 96, 96, PixelFormats.Pbgra32);
        void Paint(Brush brush)
        {
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen()) drawing.DrawRectangle(brush, null, new Rect(0, 0, 8, 8));
            bitmap.Render(visual);
        }
        Paint(Brushes.Red);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        timer.Tick += (_, _) => { timer.Stop(); Paint(Brushes.Blue); };
        try
        {
            using var visibility = new FontCaptureVisibility(window, new(0, 0, 8, 8), () => false);
            timer.Start();
            var capture = visibility.CaptureAfterRepaintAsync(() =>
            {
                var pixels = new byte[8 * 8 * 4]; bitmap.CopyPixels(pixels, 32, 0); return pixels;
            }, CancellationToken.None);
            Pump(capture);
            Assert.True(capture.Result[0] == 255 && capture.Result[2] == 0,
                "Capture must allow late paint after hiding the matching card, rather than freezing the earlier red frame.");
        }
        finally { timer.Stop(); window.Close(); }
    }

    internal static void VerifyCardEscape()
    {
        foreach (var system in new[] { false, true })
        {
            var card = new FontMatchWindow { Left = -20000, Top = -20000 };
            var closed = false;
            card.Closed += (_, _) => closed = true;
            try
            {
                var handle = new WindowInteropHelper(card).EnsureHandle();
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, HwndSource.FromHwnd(handle), 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                if (system) typeof(KeyEventArgs).GetMethod("MarkSystem", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(args, null);
                card.RaiseEvent(args);
                Assert.True(closed && args.Handled, "The matching card must close on Esc, including when Alt has not been released.");
            }
            finally { card.Close(); }
        }
    }

    internal static void VerifyHiddenCardStopsPreview()
    {
        var card = new FontMatchWindow { Left = -20000, Top = -20000 };
        var callbacks = 0;
        card.ChoiceChanged += () => callbacks++;
        try
        {
            card.Show();
            var size = (TextBox)typeof(FontMatchWindow).GetField("_size", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(card)!;
            size.Text = "23";
            card.Hide();
            Pump(Task.Delay(220));
            Assert.Equal(0, callbacks); // Hiding for reselect must not repaint or resize the old transparent card.
        }
        finally { card.Close(); }
    }

    internal static void VerifyCaptureParkingRestoresCard()
    {
        var card = new FontMatchWindow { Left = -20000, Top = -20000 };
        try
        {
            card.Show(); card.UpdateLayout();
            var original = new Rect(card.Left, card.Top, card.ActualWidth, card.ActualHeight);
            Pump(card.HideForCaptureAsync(CancellationToken.None));
            Assert.False(card.IsVisible);
            Assert.True(card.Left != original.Left || card.Top != original.Top,
                "The native matching card must leave its original screen position before hiding.");
            card.ShowAfterCapture(); card.UpdateLayout();
            Assert.True(card.IsVisible);
            Assert.Equal(original, new Rect(card.Left, card.Top, card.ActualWidth, card.ActualHeight));
        }
        finally { card.Close(); }
    }

    internal static void VerifyCardEscapeLifetime()
    {
        const int probe = 0x1FFD;
        if (!RegisterHotKey(IntPtr.Zero, probe, 0x4000, 0x1B)) return;
        UnregisterHotKey(IntPtr.Zero, probe);
        var card = new FontMatchWindow { Left = -20000, Top = -20000 };
        try
        {
            card.Show(); card.UpdateLayout();
            var available = RegisterHotKey(IntPtr.Zero, probe, 0x4000, 0x1B);
            if (available) UnregisterHotKey(IntPtr.Zero, probe);
            Assert.False(available, "A non-activating matching card needs its own Esc route.");
            Pump(card.HideForCaptureAsync(CancellationToken.None));
            available = RegisterHotKey(IntPtr.Zero, probe, 0x4000, 0x1B);
            if (available) UnregisterHotKey(IntPtr.Zero, probe);
            Assert.True(available, "Reselect must release Esc for the region window.");
            card.ShowAfterCapture();
            var shortcut = typeof(FontMatchWindow).Assembly.GetType("Yreader.App.Fonts.FontEscapeShortcut")!;
            var id = (int)shortcut.GetField("HotkeyId", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
            var closed = false;
            card.Closed += (_, _) => closed = true;
            SendMessage(new WindowInteropHelper(card).Handle, 0x0312, new IntPtr(id), new IntPtr(0x1B0000));
            Pump(Task.Delay(40));
            Assert.True(closed, "A native Esc notification must close the card without applying.");
            available = RegisterHotKey(IntPtr.Zero, probe, 0x4000, 0x1B);
            if (available) UnregisterHotKey(IntPtr.Zero, probe);
            Assert.True(available, "Closing must release Esc for the source application.");
        }
        finally { UnregisterHotKey(IntPtr.Zero, probe); card.Close(); }
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr handle, int id);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

    private static void Pump(Task task)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        _ = task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }
}
