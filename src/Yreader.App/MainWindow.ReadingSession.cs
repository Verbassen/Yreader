using System.Windows;
using System.Windows.Media;
using Yreader.App.Models;
using Yreader.Core.Models;

namespace Yreader.App;

public partial class MainWindow
{
    private ReadingSessionState? CaptureReadingWindow()
    {
        if (Workspace.CurrentPage != PageKind.Reader || Workspace.CurrentBook is not { } book
            || Workspace.CurrentChapter is null) return null;

        var restore = _modes?.BeforeFullScreen;
        var beforeFullScreen = restore?.Window;
        var bounds = beforeFullScreen is { } previous
            ? new Rect(previous.Left, previous.Top, previous.Width, previous.Height)
            : WindowState != WindowState.Normal ? RestoreBounds
            : new Rect(Left, Top, ActualWidth, ActualHeight);
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1
            || !double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y))
            bounds = new Rect(Left, Top, Width, Height);

        return new ReadingSessionState(book.Id, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            _transparentTextMode, beforeFullScreen is not null,
            restore?.Maximized ?? WindowState == WindowState.Maximized,
            beforeFullScreen?.Topmost ?? Topmost,
            _transparentTextMode ? _transparentChromeVisible : beforeFullScreen?.ChromeVisible ?? ChromeVisible,
            _transparentTextMode ? _transparentSidePanelVisible : restore?.SidePanel ?? ReaderSidePanelVisible,
            ReaderContent.SidePanelWidth, ReaderContent.ShowingBookmarks);
    }

    // Run after the HWND and its monitor are available, before the first visible frame.
    private void RestoreReadingWindow(object? sender, EventArgs args)
    {
        SourceInitialized -= RestoreReadingWindow;
        if (Workspace.Settings.LastReading is not { } saved || Workspace.CurrentBook?.Id != saved.BookId) return;

        WindowFrame.Background = Brushes.Transparent;
        SetChromeVisible(saved.HeaderVisible);
        ReaderContent.SetReadingMode(true, saved);
        Topmost = saved.Topmost;
        ApplyReadingWindowBounds(saved.Left, saved.Top, saved.Width >= 1 ? saved.Width : Width,
            saved.Height >= 1 ? saved.Height : Height);
        if (saved.Transparent)
        {
            // Seed the geometry policy so first entry needs no visible normal reader.
            _transparentWindowSizes.RememberBounds(Workspace.Settings.TransparentWindow, Left, Top, Width, Height);
            _transparentRecoveryExplained = Workspace.Settings.FirstUse.TransparentModeExplained;
            ToggleTransparentTextMode();
        }
        if (saved.Maximized) ToggleCompatibleMaximize();
        if (saved.FullScreen) _modes?.ToggleFullScreen();
    }
}
