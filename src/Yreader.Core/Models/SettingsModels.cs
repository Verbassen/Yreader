namespace Yreader.Core.Models;

public enum ReaderViewMode
{
    Scroll,
    Page
}

public enum AutoReadMode
{
    Off,
    Page,
    Scroll
}

public enum HotkeyAction
{
    Boss,
    ToggleClickThrough,
    // Value 2 belonged to the retired minimal-window mode; do not reuse it.
    MatchFont = 3
}

public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Windows = 0x0008,
    NoRepeat = 0x4000
}

public sealed record HotkeyBinding(HotkeyAction Action, HotkeyModifiers Modifiers, uint VirtualKey)
{
    public static HotkeyBinding BossDefault => new(HotkeyAction.Boss, HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x7B);
    public static HotkeyBinding ClickThroughDefault => new(HotkeyAction.ToggleClickThrough, HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x7A);
    public static HotkeyBinding MatchFontDefault => new(HotkeyAction.MatchFont, HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x46);
}

public sealed class ReaderAppearanceSettings
{
    public bool ShowChapterArt { get; set; } = true;
    public string Theme { get; set; } = "Mist";
    public string FontFamily { get; set; } = "Microsoft YaHei UI";
    public string? FontAssetId { get; set; }
    public double FontSize { get; set; } = 18;
    public int FontWeight { get; set; } = 400;
    public bool TransparentHeadingSameSizeAsBody { get; set; } = true;
    public string Foreground { get; set; } = "#FF243247";
    public string Background { get; set; } = "#FFF7F9FC";
    public double TextOpacity { get; set; } = 1;
    public double BackgroundOpacity { get; set; } = 1;
    public double LineHeight { get; set; } = 1.65;
    public double CharacterSpacing { get; set; }
    public double ParagraphSpacing { get; set; } = 10;
    public double FirstLineIndent { get; set; } = 2;
    public bool WordWrap { get; set; } = true;
    public bool PreventPunctuationWrap { get; set; } = true;
    public bool SingleLine { get; set; }
    public bool CompressBlankLines { get; set; } = true;
    public bool DarkTheme { get; set; }
    public ReaderViewMode ViewMode { get; set; } = ReaderViewMode.Scroll;
}

public sealed class AutoReadSettings
{
    public AutoReadMode Mode { get; set; } = AutoReadMode.Off;
    public double PageIntervalSeconds { get; set; } = 10;
    public double ScrollPixelsPerSecond { get; set; } = 35;
    public bool ResumeAfterManualOperation { get; set; }
}

public sealed class EdgeHideSettings
{
    public bool Enabled { get; set; }
    public double HideDelaySeconds { get; set; } = 0.5;
    public string Edge { get; set; } = "Right";
    public int HotZoneWidth { get; set; } = 4;
    public double DwellSeconds { get; set; } = 0.2;
    public string MonitorTarget { get; set; } = "Current";
}

public sealed class LocalShortcutSettings
{
    public string FullScreen { get; set; } = "F11";
    public string ToggleChrome { get; set; } = "F12";
    public string ToggleTheme { get; set; } = "F10";
    public string ToggleTopmost { get; set; } = "Ctrl + T";
    public string AddBookmark { get; set; } = "Ctrl + M";
    public string PreviousChapter { get; set; } = "Ctrl + [";
    public string NextChapter { get; set; } = "Ctrl + ]";
    public string PreviousPage { get; set; } = "Up";
    public string PreviousPageAlternate { get; set; } = "Left";
    public string NextPage { get; set; } = "Down";
    public string NextPageAlternate { get; set; } = "Right";
    public string TransparentTextMode { get; set; } = "Ctrl + B";
    public string BackgroundOpacityWheel { get; set; } = "Ctrl + Wheel";
    public string TextOpacityWheel { get; set; } = "Alt + Wheel";
}

public sealed class TransparentWindowSettings
{
    public double? LastWindowWidth { get; set; }
    public double? LastWindowHeight { get; set; }
    public bool KeepWindowSizeOnExit { get; set; }
}

public sealed class FirstUseSettings
{
    public bool TransparentModeExplained { get; set; }
    public bool ClickThroughExplained { get; set; }
    public bool EdgeHideExplained { get; set; }
    public bool TrayCloseExplained { get; set; }
}

// The book's locator stays in SQLite and typography stays in Appearance. A null
// session means the application was not on a reading surface when it exited.
public sealed record ReadingSessionState(
    Guid BookId,
    double Left, double Top, double Width, double Height,
    bool Transparent, bool FullScreen, bool Maximized, bool Topmost,
    bool HeaderVisible, bool SidePanelVisible, double SidePanelWidth, bool BookmarksVisible);

public sealed class AppSettings
{
    public ReadingSessionState? LastReading { get; set; }
    public int SchemaVersion { get; set; } = 1;
    public bool MinimizeOnCloseButton { get; set; } = true;
    public bool TransparentTextDragEnabled { get; set; } = true;
    public int BookmarkPreviewLines { get; set; } = 2;
    public ReaderAppearanceSettings Appearance { get; set; } = new();
    public AutoReadSettings AutoRead { get; set; } = new();
    public EdgeHideSettings EdgeHide { get; set; } = new();
    public TransparentWindowSettings TransparentWindow { get; set; } = new();
    public FirstUseSettings FirstUse { get; set; } = new();
    public LocalShortcutSettings Shortcuts { get; set; } = new();
    public List<HotkeyBinding> Hotkeys { get; set; } =
    [
        HotkeyBinding.BossDefault,
        HotkeyBinding.ClickThroughDefault,
        HotkeyBinding.MatchFontDefault
    ];
    public string LibrarySort { get; set; } = "RecentlyOpened";
    // Keep the shelf text-only until the user explicitly enables artwork.
    public bool ShowBookCovers { get; set; }
    public bool LibraryGridView { get; set; } = true;
    public string? CustomChapterRegex { get; set; }
}

public sealed record WindowSnapshot(
    double Left,
    double Top,
    double Width,
    double Height,
    string MonitorDeviceName,
    bool Topmost,
    bool ShowInTaskbar,
    bool ChromeVisible,
    bool ToolbarVisible,
    double BackgroundOpacity,
    double TextOpacity,
    bool ClickThrough,
    bool FullScreen);

public sealed record MonitorInfo(
    string DeviceName,
    double WorkLeft,
    double WorkTop,
    double WorkWidth,
    double WorkHeight,
    double DpiScaleX,
    double DpiScaleY,
    bool Primary);
