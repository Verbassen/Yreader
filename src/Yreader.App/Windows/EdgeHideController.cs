using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Yreader.App.Models;
using Yreader.App.ViewModels;

namespace Yreader.App.Windows;

public sealed class EdgeHideController : IDisposable
{
    private readonly MainWindow _window;
    private readonly WorkspaceViewModel _workspace;
    private readonly WindowModeController _modes;
    private readonly DispatcherTimer _timer;
    private DateTime? _outsideSince;
    private DateTime? _hotZoneSince;
    private Forms.Screen? _hiddenScreen;
    private bool _edgeHidden;

    public EdgeHideController(MainWindow window, WorkspaceViewModel workspace, WindowModeController modes)
    {
        _window = window;
        _workspace = workspace;
        _modes = modes;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
    }

    public void Restore()
    {
        if (!_edgeHidden)
        {
            return;
        }

        _edgeHidden = false;
        _hotZoneSince = null;
        _window.Show();
        _window.Activate();
    }

    private void OnTick(object? sender, EventArgs args)
    {
        var settings = _workspace.Settings.EdgeHide;
        if (!settings.Enabled || _window.WindowState == WindowState.Minimized || _window.IsIntroductionOpen || _window.IsFontMatchInteracting || _workspace.CurrentPage != PageKind.Reader || _modes.IsBossHidden || _modes.IsClickThrough || _modes.IsFullScreen)
        {
            _outsideSince = null;
            return;
        }

        var cursor = Forms.Cursor.Position;
        if (_edgeHidden)
        {
            var screen = _hiddenScreen ?? Forms.Screen.PrimaryScreen;
            if (screen is null)
            {
                return;
            }

            var width = Math.Clamp(settings.HotZoneWidth, 2, 12);
            var bounds = screen.Bounds;
            var inZone = settings.Edge.ToLowerInvariant() switch
            {
                "left" => cursor.X >= bounds.Left && cursor.X <= bounds.Left + width,
                "top" => cursor.Y >= bounds.Top && cursor.Y <= bounds.Top + width,
                "bottom" => cursor.Y <= bounds.Bottom && cursor.Y >= bounds.Bottom - width,
                _ => cursor.X <= bounds.Right && cursor.X >= bounds.Right - width
            };
            if (!inZone)
            {
                _hotZoneSince = null;
                return;
            }

            _hotZoneSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _hotZoneSince >= TimeSpan.FromSeconds(Math.Clamp(settings.DwellSeconds, 0, 1)))
            {
                Restore();
            }

            return;
        }

        if (!_window.IsVisible || !_window.IsActive || _window.WindowState == WindowState.Minimized)
        {
            _outsideSince = null;
            return;
        }

        var position = _window.PointFromScreen(new Point(cursor.X, cursor.Y));
        var inside = position.X >= 0 && position.Y >= 0 && position.X <= _window.ActualWidth && position.Y <= _window.ActualHeight;
        if (inside)
        {
            _outsideSince = null;
            return;
        }

        _outsideSince ??= DateTime.UtcNow;
        if (DateTime.UtcNow - _outsideSince >= TimeSpan.FromSeconds(Math.Clamp(settings.HideDelaySeconds, 0, 3)))
        {
            _hiddenScreen = Forms.Screen.FromPoint(cursor);
            _edgeHidden = true;
            _outsideSince = null;
            _window.Hide();
        }
    }
}
