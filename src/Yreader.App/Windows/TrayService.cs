using System.Drawing;
using Yreader.App.Models;
using Forms = System.Windows.Forms;

namespace Yreader.App.Windows;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayService(MainWindow window, WindowModeController modes, EdgeHideController edgeHide)
    {
        var executableIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty) ?? SystemIcons.Application;
        async Task ShowReaderAsync()
        {
            edgeHide.Restore();
            if (modes.IsBossHidden)
            {
                await modes.ToggleBossAsync();
            }
            else
            {
                RestoreWindow(window);
            }
        }
        var menu = CreateMenu(ShowReaderAsync, () => modes.ForceDisableClickThrough(), window.OpenOperationGuideAsync, window.RequestClose,
            window.RequestFontMatchRegionAsync, window.RestoreNormalReadingAsync, window.PauseAutoReading);
        menu.SetLogo(executableIcon);
        void RefreshMenu() => menu.ApplyState(ReaderThemePalette.For(window.Workspace.Settings.Appearance),
            modes.IsClickThrough, window.ReaderContent.IsAutoReading);
        RefreshMenu();
        menu.Opening += (_, _) => RefreshMenu();
        _icon = new Forms.NotifyIcon
        {
            Text = "Yreader Match " + typeof(TrayService).Assembly.GetName().Version?.ToString(3),
            Icon = executableIcon,
            Visible = true,
            ContextMenuStrip = menu
        };
        _icon.DoubleClick += async (_, _) => await ShowReaderAsync();
    }

    private static TrayMenu CreateMenu(Func<Task> showReader, Action disableClickThrough, Func<Task> openGuide, Action exit,
        Func<Task> matchFont, Func<Task> restoreReading, Action pauseReading) =>
        new(showReader, disableClickThrough, openGuide, exit, matchFont, restoreReading, pauseReading);

    private static void RestoreWindow(MainWindow window)
    {
        window.ShowInTaskbar = true;
        if (window.WindowState == System.Windows.WindowState.Minimized)
        {
            window.WindowState = System.Windows.WindowState.Normal;
        }

        window.Show();
        window.Activate();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
