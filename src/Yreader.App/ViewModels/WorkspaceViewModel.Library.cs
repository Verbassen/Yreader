using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yreader.App.Models;
using Yreader.Core.Models;

namespace Yreader.App.ViewModels;

public sealed record ShelfBookmark(BookRecord Book, Bookmark Mark);

public partial class WorkspaceViewModel
{
    private IReadOnlyList<ShelfBookmark> _allShelfBookmarks = [];
    private int _bookmarkRequest;

    [ObservableProperty] private string _shelfSection = "书架";
    [ObservableProperty] private IReadOnlyList<ShelfBookmark> _shelfBookmarks = [];
    [ObservableProperty] private bool _loadingShelfBookmarks;

    public BookRecord? LastReadBook => RecentBooks.FirstOrDefault();

    public string LastReadDescription => LastReadBook is not { } book ? string.Empty
        : !book.SourceAvailable ? "源文件不可用"
        : CurrentBook?.Id == book.Id && CurrentChapter is { } chapter ? chapter.Title
        : book.LastOpenedAt?.LocalDateTime.ToString("上次阅读  M 月 d 日  HH:mm") ?? string.Empty;

    // Expose direct change notifications. Settings is a stable object shared with the parser.
    public bool ShowBookCovers
    {
        get => Settings.ShowBookCovers;
        set
        {
            if (Settings.ShowBookCovers == value) return;
            Settings.ShowBookCovers = value;
            OnPropertyChanged();
            _ = SaveAppliedSettingsAsync();
        }
    }
    public bool LibraryGridView => Settings.LibraryGridView;

    [RelayCommand]
    private void ToggleCovers() => ShowBookCovers = !ShowBookCovers;

    [RelayCommand]
    private async Task SetLibraryLayoutAsync(string layout)
    {
        if (!ShowBookCovers || layout is not ("Grid" or "List")) return;
        Settings.LibraryGridView = layout == "Grid";
        OnPropertyChanged(nameof(LibraryGridView));
        await SaveAppliedSettingsAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SelectShelfSectionAsync(string section)
    {
        if (section is not ("书架" or "最近阅读" or "书签") || section == ShelfSection) return;
        ShelfSection = section;
        LibraryQuery = string.Empty;
        LibraryFilter = "全部";
        ApplyLibraryFilter();
        if (section == "书签")
        {
            await RefreshShelfBookmarksAsync();
        }
        else
        {
            _bookmarkRequest++;
            LoadingShelfBookmarks = false;
            _allShelfBookmarks = [];
            ShelfBookmarks = [];
        }
    }

    // Only query the cross-book index on the bookmarks tab. Reader bookmarks always
    // refer to the current document and must never be replaced by these results.
    private async Task RefreshShelfBookmarksAsync(CancellationToken cancellationToken = default)
    {
        var request = ++_bookmarkRequest;
        var books = Books.ToArray();
        LoadingShelfBookmarks = true;
        try
        {
            var marks = new List<ShelfBookmark>();
            foreach (var book in books)
            {
                if (request != _bookmarkRequest) return;
                var entries = await _repository.GetBookmarksAsync(book.Id, cancellationToken);
                marks.AddRange(entries.Select(mark => new ShelfBookmark(book, mark)));
                // SQLite calls may complete synchronously. Keep the UI responsive on big shelves.
                if (books.Length > 30) await Task.Yield();
            }
            if (request != _bookmarkRequest) return;
            _allShelfBookmarks = marks.OrderByDescending(entry => entry.Mark.CreatedAt).ToArray();
            FilterShelfBookmarks();
        }
        finally
        {
            if (request == _bookmarkRequest) LoadingShelfBookmarks = false;
        }
    }

    private void FilterShelfBookmarks()
    {
        if (ShelfSection != "书签") return;
        var ids = FilteredBooks.Select(book => book.Id).ToHashSet();
        ShelfBookmarks = _allShelfBookmarks.Where(entry => ids.Contains(entry.Book.Id)).ToArray();
    }

    [RelayCommand]
    private async Task ReadShelfBookmarkAsync(ShelfBookmark? entry)
    {
        if (entry is null || IsBusy) return;
        if (!entry.Book.SourceAvailable)
        {
            await RelinkBookAsync(entry.Book);
            return;
        }
        if (CurrentBook?.Id != entry.Book.Id || CurrentDocument is null)
            await OpenBookAsync(entry.Book);
        if (CurrentBook?.Id != entry.Book.Id || CurrentDocument is null) return;
        if (!CurrentDocument.Chapters.Any(chapter => chapter.Key == entry.Mark.ChapterKey))
        {
            StatusMessage = "书签对应的章节已变动，请在目录中重新定位。";
            return;
        }
        CurrentPage = PageKind.Reader;
        await OpenBookmarkAsync(entry.Mark);
    }

    [RelayCommand]
    private async Task DeleteShelfBookmarkAsync(ShelfBookmark? entry)
    {
        if (entry is null) return;
        await DeleteBookmarkAsync(entry.Mark);
        _allShelfBookmarks = _allShelfBookmarks.Where(item => item.Mark.Id != entry.Mark.Id).ToArray();
        FilterShelfBookmarks();
    }
}
