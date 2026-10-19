using System.Windows;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.App.Windows;

public sealed class MonitorService(Window window) : IMonitorService
{
    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        return Forms.Screen.AllScreens.Select(screen => new MonitorInfo(
            screen.DeviceName,
            screen.WorkingArea.Left / dpi.DpiScaleX,
            screen.WorkingArea.Top / dpi.DpiScaleY,
            screen.WorkingArea.Width / dpi.DpiScaleX,
            screen.WorkingArea.Height / dpi.DpiScaleY,
            dpi.DpiScaleX,
            dpi.DpiScaleY,
            screen.Primary)).ToArray();
    }

    public MonitorInfo GetNearestMonitor(double left, double top, double width, double height)
    {
        var centerX = left + width / 2;
        var centerY = top + height / 2;
        return GetMonitors()
            .OrderBy(monitor => DistanceSquared(centerX, centerY,
                Math.Clamp(centerX, monitor.WorkLeft, monitor.WorkLeft + monitor.WorkWidth),
                Math.Clamp(centerY, monitor.WorkTop, monitor.WorkTop + monitor.WorkHeight)))
            .First();
    }

    public (double Left, double Top, double Width, double Height) ClampToVisibleArea(
        double left, double top, double width, double height, string? preferredMonitor)
    {
        var monitors = GetMonitors();
        var monitor = monitors.FirstOrDefault(item => item.DeviceName == preferredMonitor)
            ?? monitors.FirstOrDefault(item => item.Primary)
            ?? monitors[0];
        // Keep only the operating-system-valid lower bound. The main window is intentionally
        // allowed to become a tiny reading strip and must not grow again when it is restored.
        var safeWidth = Math.Min(Math.Max(width, 1), monitor.WorkWidth);
        var safeHeight = Math.Min(Math.Max(height, 1), monitor.WorkHeight);
        var safeLeft = Math.Clamp(left, monitor.WorkLeft, monitor.WorkLeft + monitor.WorkWidth - safeWidth);
        var safeTop = Math.Clamp(top, monitor.WorkTop, monitor.WorkTop + monitor.WorkHeight - safeHeight);
        return (safeLeft, safeTop, safeWidth, safeHeight);
    }

    private static double DistanceSquared(double x1, double y1, double x2, double y2)
    {
        var x = x2 - x1;
        var y = y2 - y1;
        return x * x + y * y;
    }
}
