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
    private readonly Rectangle _selection = new()
    {
        Stroke = new SolidColorBrush(Color.FromRgb(105, 183, 255)),
        StrokeThickness = 2, IsHitTestVisible = false, Visibility = Visibility.Collapsed
    };
    private readonly RectangleGeometry _cutout = new();
    private readonly List<Rectangle> _handles = [];
    private readonly TextBlock _metric = new() { FontSize = 12, Foreground = Brushes.White };
    private readonly Border _label = new() { CornerRadius = new(4), Padding = new(8, 4, 8, 4),
        Background = new SolidColorBrush(Color.FromArgb(245, 18, 38, 58)), Visibility = Visibility.Collapsed };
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
        var frame = new RectangleGeometry();
        _surface.SizeChanged += (_, _) => frame.Rect = new Rect(_surface.RenderSize);
        _surface.Children.Add(new System.Windows.Shapes.Path
        {
            Fill = new SolidColorBrush(Color.FromArgb(108, 8, 20, 39)), IsHitTestVisible = false,
            Data = new CombinedGeometry(GeometryCombineMode.Exclude, frame, _cutout)
        });
        _surface.Children.Add(_selection);
        for (var i = 0; i < 8; i++)
        {
            var handle = new Rectangle { Width = 8, Height = 8, RadiusX = 1, RadiusY = 1,
                Fill = Brushes.White, Stroke = _selection.Stroke, StrokeThickness = 1.5,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _handles.Add(handle);
            _surface.Children.Add(handle);
        }
        _label.Child = _metric;
        _label.IsHitTestVisible = false;
        _surface.Children.Add(_label);
        const string instruction = "拖动框选同一段内的 4–6 行横排正文　　松开匹配　　Esc 取消";
        var noteText = new TextBlock { Text = instruction, FontSize = 14, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
        var note = new Border { Background = _label.Background, IsHitTestVisible = false,
            CornerRadius = new(8), Padding = new(18, 12, 18, 12), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top, Margin = new(14, 26, 14, 26), Child = noteText };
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
            note.Visibility = Visibility.Collapsed;
            _surface.CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            if (_start is not { } start) return;
            var end = e.GetPosition(_surface);
            var box = new Rect(start, end);
            box.Intersect(new Rect(_surface.RenderSize));
            if (!box.IsEmpty) UpdateSelection(box, sample);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (_start is not { } start) return;
            _surface.ReleaseMouseCapture();
            var end = e.GetPosition(_surface);
            if (end.X < 0 || end.Y < 0 || end.X > _surface.ActualWidth || end.Y > _surface.ActualHeight)
            {
                _start = null;
                ClearSelection();
                note.Visibility = Visibility.Visible;
                noteText.Text = "请在同一块屏幕内框选文字 · Esc 取消";
                return;
            }
            var sx = sample.Width / Math.Max(1, _surface.ActualWidth); var sy = sample.Height / Math.Max(1, _surface.ActualHeight);
            var left = Math.Clamp((int)(Math.Min(start.X, end.X) * sx), 0, sample.Width - 1);
            var top = Math.Clamp((int)(Math.Min(start.Y, end.Y) * sy), 0, sample.Height - 1);
            var right = Math.Clamp((int)Math.Ceiling(Math.Max(start.X, end.X) * sx), left, sample.Width);
            var bottom = Math.Clamp((int)Math.Ceiling(Math.Max(start.Y, end.Y) * sy), top, sample.Height);
            _start = null;
            if (right - left < 12 || bottom - top < 8)
            {
                ClearSelection();
                note.Visibility = Visibility.Visible;
                noteText.Text = "选区太小，请重新框选。 " + instruction;
                return;
            }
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

    private void UpdateSelection(Rect box, FontSample sample)
    {
        _cutout.Rect = box;
        _selection.Visibility = _label.Visibility = Visibility.Visible;
        Canvas.SetLeft(_selection, box.Left);
        Canvas.SetTop(_selection, box.Top);
        _selection.Width = box.Width;
        _selection.Height = box.Height;
        var index = 0;
        for (var row = 0; row <= 2; row++)
        for (var col = 0; col <= 2; col++)
        {
            if (row == 1 && col == 1) continue;
            var mark = _handles[index++];
            mark.Visibility = Visibility.Visible;
            Canvas.SetLeft(mark, box.Left + col * box.Width / 2 - 4);
            Canvas.SetTop(mark, box.Top + row * box.Height / 2 - 4);
        }
        var sx = sample.Width / Math.Max(1, _surface.ActualWidth);
        var sy = sample.Height / Math.Max(1, _surface.ActualHeight);
        _metric.Text = $"{Math.Ceiling(box.Right * sx) - Math.Floor(box.Left * sx)} × {Math.Ceiling(box.Bottom * sy) - Math.Floor(box.Top * sy)} px";
        Canvas.SetLeft(_label, Math.Max(0, Math.Min(box.Left, _surface.ActualWidth - 142)));
        Canvas.SetTop(_label, box.Top >= 36 ? box.Top - 36 : Math.Min(box.Bottom + 8, _surface.ActualHeight - 32));
    }

    private void ClearSelection()
    {
        _cutout.Rect = Rect.Empty;
        _selection.Visibility = _label.Visibility = Visibility.Collapsed;
        foreach (var handle in _handles) handle.Visibility = Visibility.Collapsed;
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
