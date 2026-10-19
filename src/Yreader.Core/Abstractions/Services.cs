using Yreader.Core.Models;

namespace Yreader.Core.Abstractions;

public interface IBookParser
{
    bool CanParse(string path);
    Task<BookDocument> ParseAsync(string path, string? encodingName = null, CancellationToken cancellationToken = default);
}

public interface IReaderSession
{
    BookRecord? CurrentBook { get; }
    BookDocument? CurrentDocument { get; }
    ReadingLocator? CurrentLocator { get; }
    Task OpenAsync(BookRecord book, CancellationToken cancellationToken = default);
    Task MoveToAsync(string chapterKey, int characterOffset = 0, CancellationToken cancellationToken = default);
    Task SaveAsync(CancellationToken cancellationToken = default);
}

public interface IReadingRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BookRecord>> GetBooksAsync(CancellationToken cancellationToken = default);
    Task<BookRecord?> GetBookByPathAsync(string canonicalPath, CancellationToken cancellationToken = default);
    Task<BookRecord?> FindByHashAsync(string sha256, string exceptPath, CancellationToken cancellationToken = default);
    Task<BookRecord> UpsertBookAsync(ImportCandidate candidate, CancellationToken cancellationToken = default);
    Task UpdateBookAvailabilityAsync(Guid bookId, bool available, CancellationToken cancellationToken = default);
    Task UpdateBookTitleAsync(Guid bookId, string title, CancellationToken cancellationToken = default);
    Task UpdateBookOpenedAsync(Guid bookId, double progress, ReadingStatus status, CancellationToken cancellationToken = default);
    Task RelinkBookAsync(Guid bookId, ImportCandidate candidate, CancellationToken cancellationToken = default);
    Task RemoveBookAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task ClearHistoryAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<ReadingLocator?> GetReadingLocatorAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task SaveReadingLocatorAsync(ReadingLocator locator, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Bookmark>> GetBookmarksAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<bool> AddBookmarkAsync(Bookmark bookmark, CancellationToken cancellationToken = default);
    Task RemoveBookmarkAsync(Guid bookmarkId, CancellationToken cancellationToken = default);
}

public interface ITextIndexService
{
    Task IndexAsync(Guid bookId, BookDocument document, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SearchResult>> SearchAsync(Guid bookId, string query, int limit = 100, CancellationToken cancellationToken = default);
    Task ClearAsync(Guid bookId, CancellationToken cancellationToken = default);
}

public interface ISettingsStore
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}

public interface IGlobalHotkeyService : IDisposable
{
    event EventHandler<HotkeyAction>? Triggered;
    bool IsRegistered(HotkeyAction action);
    bool TryRegister(HotkeyBinding binding, out string? error);
    void Unregister(HotkeyAction action);
}

public interface IWindowModeController
{
    bool IsBossHidden { get; }
    bool IsClickThrough { get; }
    bool IsFullScreen { get; }
    Task ToggleBossAsync();
    Task<bool> ToggleClickThroughAsync();
    void ToggleFullScreen();
}

public interface IMonitorService
{
    IReadOnlyList<MonitorInfo> GetMonitors();
    MonitorInfo GetNearestMonitor(double left, double top, double width, double height);
    (double Left, double Top, double Width, double Height) ClampToVisibleArea(
        double left,
        double top,
        double width,
        double height,
        string? preferredMonitor);
}
