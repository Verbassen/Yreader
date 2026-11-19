using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace Yreader.App.Fonts;

public sealed class FontRegionWindow : Window
{
    private const int EscapeHotkeyId = 0x4F45;
    private HwndSource? _source;
    private bool _escapeRegistered;
    private bool _finished;
    private readonly Canvas _surface = new() { Focusable = true };
    private readonly Rectangle _selection = new() { Stroke = new SolidColorBrush(Color.FromRgb(90, 129, 163)), StrokeThickness = 1,
        Fill = new SolidColorBrush(Color.FromArgb(12, 79, 120, 159)) };
    private Point? _start;
    public Int32Rect? SelectedRegion { get; private set; }

    public FontRegionWindow(FontSample sample, double dpi)
    {
        Title = "框选一小段正文 · Esc 取消";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; Topmost = true;
        Width = sample.Width / dpi; Height = sample.Height / dpi;
        Left = sample.ScreenBounds.Left / dpi; Top = sample.ScreenBounds.Top / dpi;
        Cursor = Cursors.Cross;
        var grid = new Grid();
        grid.Children.Add(new Image { Source = sample.Image, Stretch = Stretch.Fill });
        grid.Children.Add(_surface);
        _surface.Background = Brushes.Transparent;
        _surface.Children.Add(_selection);
        var note = new Border { Background = new SolidColorBrush(Color.FromRgb(249, 250, 251)), BorderBrush = new SolidColorBrush(Color.FromRgb(211, 215, 219)),
            BorderThickness = new(1), CornerRadius = new(5), Padding = new(10, 6, 10, 6), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Margin = new(14), Child = new TextBlock { Text = "拖动框选正文；匹配行距建议同段 4–6 行 · Esc 取消", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(75, 94, 115)) } };
        grid.Children.Add(note);
        Content = grid;
        SourceInitialized += (_, _) =>
        {
            FontMatchController.PlacePhysical(this, sample.ScreenBounds.Left, sample.ScreenBounds.Top, sample.Width, sample.Height);
            var handle = new WindowInteropHelper(this).Handle;
            _source = HwndSource.FromHwnd(handle);
            _source?.AddHook(WindowMessage);
            // Only reserve Esc while the selector exists; source apps may retain keyboard focus.
            _escapeRegistered = RegisterHotKey(handle, EscapeHotkeyId, 0x4000, 0x1B);
        };
        Loaded += (_, _) => { Activate(); Focus(); Keyboard.Focus(_surface); };
        MouseLeftButtonDown += (_, e) =>
        {
            _start = e.GetPosition(_surface);
            _surface.CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            if (_start is not { } start) return;
            var end = e.GetPosition(_surface);
            Canvas.SetLeft(_selection, Math.Min(start.X, end.X));
            Canvas.SetTop(_selection, Math.Min(start.Y, end.Y));
            _selection.Width = Math.Abs(start.X - end.X); _selection.Height = Math.Abs(start.Y - end.Y);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (_start is not { } start) return;
            _surface.ReleaseMouseCapture();
            var end = e.GetPosition(_surface);
            if (end.X < 0 || end.Y < 0 || end.X > _surface.ActualWidth || end.Y > _surface.ActualHeight)
            {
                _start = null;
                _selection.Width = _selection.Height = 0;
                ((TextBlock)note.Child).Text = "请在同一块屏幕内框选文字 · Esc 取消";
                return;
            }
            var sx = sample.Width / Math.Max(1, _surface.ActualWidth); var sy = sample.Height / Math.Max(1, _surface.ActualHeight);
            var left = Math.Clamp((int)(Math.Min(start.X, end.X) * sx), 0, sample.Width - 1);
            var top = Math.Clamp((int)(Math.Min(start.Y, end.Y) * sy), 0, sample.Height - 1);
            var right = Math.Clamp((int)Math.Ceiling(Math.Max(start.X, end.X) * sx), left, sample.Width);
            var bottom = Math.Clamp((int)Math.Ceiling(Math.Max(start.Y, end.Y) * sy), top, sample.Height);
            _start = null;
            if (right - left < 12 || bottom - top < 8) return;
            if (_finished) return;
            _finished = true;
            SelectedRegion = new(left, top, right - left, bottom - top);
            DialogResult = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if ((e.Key == Key.System ? e.SystemKey : e.Key) != Key.Escape) return;
            e.Handled = true;
            CancelSelection();
        };
        Closed += (_, _) =>
        {
            _finished = true;
            _start = null;
            _surface.ReleaseMouseCapture();
            if (_source is { } source)
            {
                if (_escapeRegistered) UnregisterHotKey(source.Handle, EscapeHotkeyId);
                _escapeRegistered = false;
                source.RemoveHook(WindowMessage);
                _source = null;
            }
        };
    }

    private void CancelSelection()
    {
        if (_finished) return;
        _finished = true;
        _start = null;
        _surface.ReleaseMouseCapture();
        SelectedRegion = null;
        DialogResult = false;
    }

    private IntPtr WindowMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam.ToInt32() == EscapeHotkeyId)
        {
            handled = true;
            CancelSelection();
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr handle, int id);
}
