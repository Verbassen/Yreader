using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Yreader.App.Models;
using Yreader.App.Windows;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;
using Yreader.Core.Services;
using Yreader.Infrastructure.Services;

namespace Yreader.App.ViewModels;

public partial class WorkspaceViewModel : ObservableObject
{
    private readonly IReadingRepository _repository;
    private readonly ITextIndexService _index;
    private readonly ISettingsStore _settingsStore;
    private readonly IReaderSession _session;
    private readonly LibraryImportService _importer;
    private readonly SemaphoreSlim _settingsWrite = new(1, 1);
    private readonly SemaphoreSlim _settingsApplyGate = new(1, 1);
    private CancellationTokenSource? _indexCancellation;
    private Task<bool> _indexReady = Task.FromResult(true);
    private CancellationTokenSource? _settingsSaveCancellation;
    private readonly Stack<ReadingLocator> _navigationBack = new();
    private readonly Stack<ReadingLocator> _navigationForward = new();
    private bool _edgeHideWasApplied;

    public WorkspaceViewModel(
        IReadingRepository repository,
        ITextIndexService index,
        ISettingsStore settingsStore,
        IReaderSession session,
        LibraryImportService importer,
        AppSettings settings)
    {
        _repository = repository;
        _index = index;
        _settingsStore = settingsStore;
        _session = session;
        _importer = importer;
        Settings = settings;
        _edgeHideWasApplied = settings.EdgeHide.Enabled;
        NormalizeAppearance();
        ApplyThemePalette();
        BossHotkeyText = HotkeyText.Format(settings.Hotkeys.FirstOrDefault(binding => binding.Action == HotkeyAction.Boss) ?? HotkeyBinding.BossDefault);
        ClickThroughHotkeyText = HotkeyText.Format(settings.Hotkeys.FirstOrDefault(binding => binding.Action == HotkeyAction.ToggleClickThrough) ?? HotkeyBinding.ClickThroughDefault);
        MatchFontHotkeyText = HotkeyText.Format(settings.Hotkeys.FirstOrDefault(binding => binding.Action == HotkeyAction.MatchFont) ?? HotkeyBinding.MatchFontDefault);
        if (!settings.Hotkeys.Any(binding => binding.Action == HotkeyAction.MatchFont)) settings.Hotkeys.Add(HotkeyBinding.MatchFontDefault);
    }

    public ObservableCollection<BookRecord> Books { get; } = [];

    public ObservableCollection<BookRecord> FilteredBooks { get; } = [];

    public ObservableCollection<BookRecord> RecentBooks { get; } = [];

    public ObservableCollection<SearchResult> SearchResults { get; } = [];

    public ObservableCollection<Bookmark> Bookmarks { get; } = [];

    public Func<IReadOnlyList<HotkeyBinding>, string?>? ApplyHotkeys { get; set; }

    public Action? ApplyReaderAppearance { get; set; }
    [ObservableProperty] private string _matchFontHotkeyText = string.Empty;
    public Func<Task<bool>>? ConfirmEdgeHideIntroduction { get; set; }

    public string OperationGuideText => OperationGuide.Build(Settings);
    public IReadOnlyList<OperationGuide.Section> OperationGuideSections => OperationGuide.Sections(Settings);
    public string TransparentModeDescription => OperationGuide.TransparentMode(Settings);
    public string EdgeHideDescription => OperationGuide.EdgeHide(Settings);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullScreenToolTip))]
    private bool _isFullScreen;

    public string FullScreenToolTip => $"{(IsFullScreen ? "退出全屏" : "全屏阅读")}（{Settings.Shortcuts.FullScreen}）";
    public bool IsDarkTheme => Settings.Appearance.DarkTheme;
    public string ThemeToolTip => $"{(IsDarkTheme ? "切换为白天模式" : "切换为黑夜模式")}（{Settings.Shortcuts.ToggleTheme}）";
    public string BookmarkToolTip => $"添加书签（{Settings.Shortcuts.AddBookmark}）";
    public string BookmarkEmptyHint => $"还没有书签。点击阅读工具栏的书签＋，或按 {Settings.Shortcuts.AddBookmark} 保存当前位置。";
    public string ReadingViewModeToolTip => Settings.Appearance.ViewMode == ReaderViewMode.Page
        ? "当前：分页阅读；点击切换为滚动阅读" : "当前：滚动阅读；点击切换为分页阅读";

    [ObservableProperty] private string _settingsFeedback = string.Empty;
    [ObservableProperty] private bool _settingsFeedbackIsError;
    [ObservableProperty] private string? _settingsErrorField;

    public void NotifyOperationHelpChanged()
    {
        OnPropertyChanged(nameof(OperationGuideText));
        OnPropertyChanged(nameof(OperationGuideSections));
        OnPropertyChanged(nameof(TransparentModeDescription));
        OnPropertyChanged(nameof(EdgeHideDescription));
        OnPropertyChanged(nameof(FullScreenToolTip));
        OnPropertyChanged(nameof(ThemeToolTip));
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(BookmarkToolTip));
        OnPropertyChanged(nameof(BookmarkEmptyHint));
        OnPropertyChanged(nameof(ReadingViewModeToolTip));
    }

    public void ReportSettingsProblem(string message, string? field = null)
    {
        SettingsFeedback = message;
        SettingsFeedbackIsError = true;
        SettingsErrorField = field;
        StatusMessage = message;
    }

    public void DisableEdgeHide()
    {
        Settings.EdgeHide.Enabled = false;
        _edgeHideWasApplied = false;
        OnPropertyChanged(nameof(Settings));
        NotifyOperationHelpChanged();
    }

    private bool RejectSettings(string message, string? field = null)
    {
        ReportSettingsProblem(message, field);
        return false;
    }

    [RelayCommand]
    private async Task ToggleReadingViewModeAsync()
    {
        Settings.Appearance.ViewMode = Settings.Appearance.ViewMode == ReaderViewMode.Page ? ReaderViewMode.Scroll : ReaderViewMode.Page;
        ApplyReaderAppearance?.Invoke();
        OnPropertyChanged(nameof(Settings));
        NotifyOperationHelpChanged();
        if (await SaveAppliedSettingsAsync())
            StatusMessage = Settings.Appearance.ViewMode == ReaderViewMode.Page ? "已切换为分页阅读" : "已切换为滚动阅读";
    }

    public async Task SetReadingViewModeAsync(ReaderViewMode mode)
    {
        if (Settings.Appearance.ViewMode != mode) await ToggleReadingViewModeAsync();
    }

    public event EventHandler<ReadingLocator>? ReadingPositionRequested;

    private void RequestReadingPosition()
    {
        if (CurrentLocator is { } locator) ReadingPositionRequested?.Invoke(this, locator);
    }

    [ObservableProperty]
    private PageKind _currentPage = PageKind.Library;

    [ObservableProperty]
    private BookRecord? _currentBook;

    [ObservableProperty]
    private BookDocument? _currentDocument;

    [ObservableProperty]
    private BookChapter? _currentChapter;

    [ObservableProperty]
    private string _libraryQuery = string.Empty;

    [ObservableProperty]
    private string _libraryFilter = "全部";

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string _searchHint = string.Empty;

    partial void OnSearchQueryChanged(string value)
    {
        SearchCommand.Cancel();
        SearchResults.Clear();
        SearchHint = string.Empty;
    }

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "就绪";

    [ObservableProperty]
    private double _indexProgress;

    [ObservableProperty]
    private AppSettings _settings;

    [ObservableProperty]
    private string _bossHotkeyText = string.Empty;

    [ObservableProperty]
    private string _clickThroughHotkeyText = string.Empty;

    [ObservableProperty]
    private string _jumpPercentageText = string.Empty;

    public ReadingLocator? CurrentLocator => _session.CurrentLocator;

    public bool CanUndoNavigation => _navigationBack.Count > 0;

    public bool CanRedoNavigation => _navigationForward.Count > 0;

    public bool HasBooks => Books.Count > 0;

    public bool CanContinueReading => RecentBooks.Count > 0;

    public bool HasFilteredBooks => FilteredBooks.Count > 0;

    public async Task InitializeAsync(CancellationToken cancellationToken = default, bool resumeReading = true)
    {
        await RefreshLibraryAsync(cancellationToken);
        if (!resumeReading || Settings.LastReading is not { } saved) return;

        // Resume by identity, never by recency. Missing or damaged books must not
        // prevent startup or cause a different book to be opened.
        var book = Books.FirstOrDefault(item => item.Id == saved.BookId);
        if (book is not { SourceAvailable: true })
        {
            Settings.LastReading = null;
            StatusMessage = "上次阅读的书已不可用，请在书架重新定位源文件。";
            return;
        }

        try
        {
            await OpenBookAsync(book);
            if (CurrentPage == PageKind.Reader && CurrentChapter is not null) return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusMessage = $"无法恢复上次阅读：{ex.Message}";
        }

        Settings.LastReading = null;
        CurrentPage = PageKind.Library;
    }

    [RelayCommand]
    private async Task NavigateAsync(string? page)
    {
        if (Enum.TryParse<PageKind>(page, true, out var parsed))
        {
            if (parsed == PageKind.Home)
            {
                parsed = PageKind.Library;
            }

            var leavingReader = CurrentPage == PageKind.Reader && parsed != PageKind.Reader;
            if (leavingReader)
            {
                SyncCurrentBookProgress();
            }

            CurrentPage = parsed;

            if (leavingReader)
            {
                await _session.SaveAsync();
                await RefreshLibraryAsync();
            }
        }
    }

    [RelayCommand]
    private async Task ImportBooksAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入本地书籍",
            Filter = "支持的书籍 (*.txt;*.epub)|*.txt;*.epub|TXT 文件 (*.txt)|*.txt|EPUB 文件 (*.epub)|*.epub",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog() == true)
        {
            await ImportPathsAsync(dialog.FileNames);
        }
    }

    [RelayCommand(CanExecute = nameof(CanContinueReading))]
    private async Task ContinueReadingAsync()
    {
        var book = RecentBooks.FirstOrDefault();
        if (book is null) return;
        if (CurrentBook?.Id == book.Id && CurrentDocument is not null)
        {
            CurrentPage = PageKind.Reader;
            return;
        }

        await OpenBookAsync(book);
    }

    public async Task ImportPathsAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            foreach (var path in paths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var result = await _importer.ImportAsync(path, cancellationToken);
                    StatusMessage = result.AlreadyExisted
                        ? $"“{result.Book.Title}”已在书库中"
                        : result.PossibleDuplicate is null
                            ? $"已导入“{result.Book.Title}”"
                            : $"已导入“{result.Book.Title}”，可能与“{result.PossibleDuplicate.Title}”重复";
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    StatusMessage = $"导入失败：{exception.Message}";
                }
            }

            await RefreshLibraryAsync(cancellationToken);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenBookAsync(BookRecord? book)
    {
        if (book is null)
        {
            return;
        }

        if (!File.Exists(book.SourcePath))
        {
            await _repository.UpdateBookAvailabilityAsync(book.Id, false);
            StatusMessage = "源文件不可用，请从书库菜单重新定位。";
            await RefreshLibraryAsync();
            return;
        }

        IsBusy = true;
        try
        {
            await _session.SaveAsync();
            await _session.OpenAsync(book);
            _navigationBack.Clear();
            _navigationForward.Clear();
            NotifyNavigationAvailability();
            SearchQuery = string.Empty;
            CurrentBook = book;
            CurrentDocument = _session.CurrentDocument;
            CurrentChapter = CurrentDocument?.Chapters.FirstOrDefault(chapter => chapter.Key == _session.CurrentLocator?.ChapterKey)
                ?? CurrentDocument?.Chapters.FirstOrDefault();
            await LoadBookmarksAsync(book.Id);
            CurrentPage = PageKind.Reader;
            StatusMessage = "就绪";
            StartIndexing(book.Id, CurrentDocument);
            await RefreshLibraryAsync();
            OnPropertyChanged(nameof(CurrentLocator));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            StatusMessage = $"无法打开书籍：{exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task SelectChapterAsync(BookChapter? chapter) => SelectChapterAtOffsetAsync(chapter, 0);

    private async Task SelectChapterAtOffsetAsync(BookChapter? chapter, int offset)
    {
        if (chapter is null)
        {
            return;
        }

        RecordNavigationPoint();
        CurrentChapter = chapter;
        await _session.MoveToAsync(chapter.Key, offset);
        SyncCurrentBookProgress();
        OnPropertyChanged(nameof(CurrentLocator));
        RequestReadingPosition();
    }

    public async Task TurnChapterPageAsync(bool forward)
    {
        if (CurrentDocument is not null && CurrentChapter is not null
            && ChapterPageNavigation.FindTarget(CurrentDocument, CurrentChapter, forward) is { } target)
        {
            await SelectChapterAtOffsetAsync(target.Chapter, target.CharacterOffset);
        }
    }

    [RelayCommand]
    private async Task PreviousChapterAsync()
    {
        if (CurrentDocument is null || CurrentChapter is null)
        {
            return;
        }

        var index = CurrentDocument.Chapters.IndexOf(CurrentChapter);
        if (index > 0)
        {
            await SelectChapterAsync(CurrentDocument.Chapters[index - 1]);
        }
    }

    [RelayCommand]
    private async Task NextChapterAsync()
    {
        if (CurrentDocument is null || CurrentChapter is null)
        {
            return;
        }

        var index = CurrentDocument.Chapters.IndexOf(CurrentChapter);
        if (index >= 0 && index < CurrentDocument.Chapters.Count - 1)
        {
            await SelectChapterAsync(CurrentDocument.Chapters[index + 1]);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SearchAsync(CancellationToken cancellationToken)
    {
        SearchResults.Clear();
        var query = SearchQuery.Trim();
        if (CurrentBook is not { } book || query.Length == 0)
        {
            SearchHint = CurrentBook is null ? "请先打开一本书" : "请输入搜索内容";
            return;
        }

        try
        {
            // Opening a book rebuilds the index in one transaction. Wait for its commit
            // without blocking input or reporting a temporary empty result.
            if (!_indexReady.IsCompleted) SearchHint = "正在建立索引，完成后自动搜索…";
            var ready = await _indexReady.WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!ready)
            {
                SearchHint = "索引创建失败，请重新打开书籍";
                return;
            }
            SearchHint = "正在搜索…";
            var results = await Task.Run(() => _index.SearchAsync(book.Id, query, cancellationToken: cancellationToken),
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var result in results) SearchResults.Add(result);
            SearchHint = results.Count == 0 ? "未找到相关内容" : string.Empty;
            if (results.Count > 0) StatusMessage = $"找到 {results.Count} 条结果";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Editing the query or switching books invalidates the previous response.
        }
        catch (Exception)
        {
            if (!cancellationToken.IsCancellationRequested) SearchHint = "搜索失败，请重试";
        }
    }

    [RelayCommand]
    private async Task OpenSearchResultAsync(SearchResult? result)
    {
        if (result is null || CurrentDocument is null)
        {
            return;
        }

        RecordNavigationPoint();
        CurrentChapter = CurrentDocument.Chapters.FirstOrDefault(chapter => chapter.Key == result.ChapterKey);
        await _session.MoveToAsync(result.ChapterKey, result.CharacterOffset);
        SyncCurrentBookProgress();
        OnPropertyChanged(nameof(CurrentLocator));
        RequestReadingPosition();
    }

    [RelayCommand]
    private async Task AddBookmarkAsync()
    {
        if (CurrentBook is null || CurrentChapter is null || _session.CurrentLocator is null)
        {
            return;
        }

        var locator = _session.CurrentLocator;
        var text = CurrentChapter.PlainText;
        var start = Math.Clamp(locator.CharacterOffset, 0, text.Length);
        var excerpt = text.Substring(start, Math.Min(90, text.Length - start));
        var bookmark = new Bookmark(Guid.NewGuid(), CurrentBook.Id, CurrentChapter.Key, locator.CharacterOffset,
            locator.Percentage, CurrentChapter.Title, excerpt, DateTimeOffset.UtcNow);
        var added = await _repository.AddBookmarkAsync(bookmark);
        StatusMessage = added ? "已添加书签" : "当前位置已有书签";
        await LoadBookmarksAsync(CurrentBook.Id);
    }

    [RelayCommand]
    private async Task OpenBookmarkAsync(Bookmark? bookmark)
    {
        if (bookmark is null || CurrentDocument is null)
        {
            return;
        }

        RecordNavigationPoint();
        CurrentChapter = CurrentDocument.Chapters.FirstOrDefault(chapter => chapter.Key == bookmark.ChapterKey);
        await _session.MoveToAsync(bookmark.ChapterKey, bookmark.CharacterOffset);
        SyncCurrentBookProgress();
        OnPropertyChanged(nameof(CurrentLocator));
        RequestReadingPosition();
    }

    [RelayCommand]
    private async Task DeleteBookmarkAsync(Bookmark? bookmark)
    {
        if (bookmark is null)
        {
            return;
        }

        await _repository.RemoveBookmarkAsync(bookmark.Id);
        Bookmarks.Remove(bookmark);
        StatusMessage = "书签已删除";
    }

    [RelayCommand]
    private async Task JumpToPercentageAsync()
    {
        if (CurrentDocument is null || !int.TryParse(JumpPercentageText, out var percentage) || percentage is < 0 or > 100)
        {
            StatusMessage = "请输入 0–100 的进度百分比。";
            return;
        }

        await JumpToProgressAsync(percentage / 100d);
    }

    public async Task JumpToProgressAsync(double progress)
    {
        if (CurrentDocument is null)
        {
            return;
        }

        RecordNavigationPoint();
        progress = Math.Clamp(progress, 0, 1);
        var target = (long)(CurrentDocument.CharacterCount * progress);
        long consumed = 0;
        foreach (var chapter in CurrentDocument.Chapters)
        {
            if (consumed + chapter.PlainText.Length >= target)
            {
                var offset = (int)Math.Clamp(target - consumed, 0, chapter.PlainText.Length);
                CurrentChapter = chapter;
                await _session.MoveToAsync(chapter.Key, offset);
                SyncCurrentBookProgress();
                OnPropertyChanged(nameof(CurrentLocator));
                RequestReadingPosition();
                return;
            }

            consumed += chapter.PlainText.Length;
        }
    }

    [RelayCommand]
    private async Task UndoNavigationAsync()
    {
        if (_navigationBack.Count == 0 || _session.CurrentLocator is not { } current)
        {
            return;
        }

        var target = _navigationBack.Pop();
        _navigationForward.Push(current);
        await RestoreNavigationPointAsync(target);
        NotifyNavigationAvailability();
    }

    [RelayCommand]
    private async Task RedoNavigationAsync()
    {
        if (_navigationForward.Count == 0 || _session.CurrentLocator is not { } current)
        {
            return;
        }

        var target = _navigationForward.Pop();
        _navigationBack.Push(current);
        await RestoreNavigationPointAsync(target);
        NotifyNavigationAvailability();
    }

    private void RecordNavigationPoint()
    {
        if (_session.CurrentLocator is not { } locator)
        {
            return;
        }

        if (_navigationBack.TryPeek(out var previous)
            && previous.ChapterKey == locator.ChapterKey
            && previous.CharacterOffset == locator.CharacterOffset)
        {
            return;
        }

        _navigationBack.Push(locator);
        _navigationForward.Clear();
        NotifyNavigationAvailability();
    }

    private async Task RestoreNavigationPointAsync(ReadingLocator locator)
    {
        if (CurrentDocument is null)
        {
            return;
        }

        var chapter = CurrentDocument.Chapters.FirstOrDefault(item => item.Key == locator.ChapterKey);
        if (chapter is null)
        {
            return;
        }

        CurrentChapter = chapter;
        await _session.MoveToAsync(locator.ChapterKey, locator.CharacterOffset);
        SyncCurrentBookProgress();
        OnPropertyChanged(nameof(CurrentLocator));
        RequestReadingPosition();
    }

    private void NotifyNavigationAvailability()
    {
        OnPropertyChanged(nameof(CanUndoNavigation));
        OnPropertyChanged(nameof(CanRedoNavigation));
    }

    [RelayCommand]
    private async Task ClearHistoryAsync(BookRecord? book)
    {
        if (book is null || System.Windows.MessageBox.Show(
                $"将清除“{book.Title}”的阅读进度、最近打开时间和搜索历史。书籍及书签会保留。",
                "删除历史记录", System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.OK)
        {
            return;
        }

        await _repository.ClearHistoryAsync(book.Id);
        await RefreshLibraryAsync();
        StatusMessage = "历史记录已删除";
    }

    [RelayCommand]
    private async Task RemoveBookAsync(BookRecord? book)
    {
        if (book is null || System.Windows.MessageBox.Show(
                $"从书库移除“{book.Title}”？原始书籍文件不会被删除。",
                "从书库移除", System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.OK)
        {
            return;
        }

        await _repository.RemoveBookAsync(book.Id);
        await RefreshLibraryAsync();
        StatusMessage = "已从书库移除，原文件未改动";
    }

    [RelayCommand]
    private async Task RenameBookAsync(BookRecord? book)
    {
        if (book is null)
        {
            return;
        }

        var dialog = new RenameBookWindow(book.Title)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() != true || string.Equals(dialog.BookTitle, book.Title, StringComparison.CurrentCulture))
        {
            return;
        }

        await _repository.UpdateBookTitleAsync(book.Id, dialog.BookTitle);
        await RefreshLibraryAsync();
        StatusMessage = "书名已更新";
    }

    [RelayCommand]
    private async Task RelinkBookAsync(BookRecord? book)
    {
        if (book is null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = $"重新定位“{book.Title}”",
            Filter = book.Format == BookFormat.Epub ? "EPUB 文件 (*.epub)|*.epub" : "TXT 文件 (*.txt)|*.txt",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var info = new FileInfo(dialog.FileName);
        var hash = await LibraryImportService.ComputeSha256Async(dialog.FileName);
        var candidate = new ImportCandidate(Path.GetFullPath(dialog.FileName), Path.GetFileNameWithoutExtension(dialog.FileName),
            book.Format, info.Length, info.LastWriteTimeUtc, hash);
        await _repository.RelinkBookAsync(book.Id, candidate);
        await RefreshLibraryAsync();
        StatusMessage = "源文件已重新定位";
    }

    [RelayCommand]
    private Task SaveSettingsAsync() => ApplySettingsImmediatelyAsync(showConfirmation: true);

    public async Task<bool> RestoreDefaultsAsync(bool shortcutsOnly)
    {
        await _settingsApplyGate.WaitAsync();
        try
        {
            var defaults = new AppSettings();
            // Registration is atomic: do not discard the user's bindings if a default global key is occupied.
            var error = ApplyHotkeys?.Invoke(defaults.Hotkeys);
            if (!string.IsNullOrWhiteSpace(error)) return RejectSettings($"无法恢复默认快捷键：{error}。原设置已保留。");

            _settingsSaveCancellation?.Cancel();
            Settings.Shortcuts = defaults.Shortcuts;
            Settings.Hotkeys = defaults.Hotkeys;
            BossHotkeyText = HotkeyText.Format(HotkeyBinding.BossDefault);
            ClickThroughHotkeyText = HotkeyText.Format(HotkeyBinding.ClickThroughDefault);
            MatchFontHotkeyText = HotkeyText.Format(HotkeyBinding.MatchFontDefault);
            if (!shortcutsOnly)
            {
                // Keep the root object: the chapter parser and other services hold a reference to it.
                // Reading data lives in the repository; keep the already-seen teaching flags as well.
                Settings.MinimizeOnCloseButton = defaults.MinimizeOnCloseButton;
                Settings.TransparentTextDragEnabled = defaults.TransparentTextDragEnabled;
                Settings.BookmarkPreviewLines = defaults.BookmarkPreviewLines;
                Settings.Appearance = defaults.Appearance;
                Settings.AutoRead = defaults.AutoRead;
                Settings.EdgeHide = defaults.EdgeHide;
                Settings.TransparentWindow = defaults.TransparentWindow;
                Settings.LibrarySort = defaults.LibrarySort;
                Settings.ShowBookCovers = defaults.ShowBookCovers;
                Settings.LibraryGridView = defaults.LibraryGridView;
                OnPropertyChanged(nameof(ShowBookCovers));
                OnPropertyChanged(nameof(LibraryGridView));
                Settings.CustomChapterRegex = defaults.CustomChapterRegex;
                _edgeHideWasApplied = false;
            }
            NormalizeAppearance();
            ApplyThemePalette();
            ApplyReaderAppearance?.Invoke();
            OnPropertyChanged(nameof(Settings));
            NotifyOperationHelpChanged();
            SettingsErrorField = null;
            SettingsFeedbackIsError = false;
            var saved = await SaveAppliedSettingsAsync();
            if (saved)
            {
                SettingsFeedback = shortcutsOnly ? "已恢复默认快捷键设置" : "已恢复默认设置，书籍、书签和阅读进度均已保留";
                StatusMessage = SettingsFeedback;
            }
            return saved;
        }
        finally { _settingsApplyGate.Release(); }
    }

    public async Task<bool> ApplySettingsImmediatelyAsync(bool showConfirmation = false)
    {
        await _settingsApplyGate.WaitAsync();
        try { return await ApplySettingsCoreAsync(showConfirmation); }
        finally { _settingsApplyGate.Release(); }
    }

    private async Task<bool> ApplySettingsCoreAsync(bool showConfirmation)
    {
        SettingsFeedback = string.Empty;
        SettingsFeedbackIsError = false;
        SettingsErrorField = null;
        if (!HotkeyText.TryParse(BossHotkeyText, HotkeyAction.Boss, out var boss, out var bossError))
        {
            return RejectSettings(bossError ?? "Boss 快捷键格式无效。", nameof(BossHotkeyText));
        }

        if (!HotkeyText.TryParse(ClickThroughHotkeyText, HotkeyAction.ToggleClickThrough, out var clickThrough, out var clickError))
        {
            return RejectSettings(clickError ?? "点击穿透快捷键格式无效。", nameof(ClickThroughHotkeyText));
        }

        if (!HotkeyText.TryParse(MatchFontHotkeyText, HotkeyAction.MatchFont, out var matchFont, out var matchError))
            return RejectSettings(matchError ?? "字体匹配快捷键格式无效。", nameof(MatchFontHotkeyText));
        var bindings = new[] { boss, clickThrough, matchFont };
        if (bindings.Select(binding => (binding.Modifiers, binding.VirtualKey)).Distinct().Count() != bindings.Length)
        {
            return RejectSettings("全局快捷键不能使用相同组合。", nameof(MatchFontHotkeyText));
        }

        var shortcutDefinitions = new (string Name, string Text, bool Wheel)[]
        {
            ("全屏", Settings.Shortcuts.FullScreen, false),
            ("显示/隐藏界面", Settings.Shortcuts.ToggleChrome, false),
            ("切换昼夜模式", Settings.Shortcuts.ToggleTheme, false),
            ("窗口置顶", Settings.Shortcuts.ToggleTopmost, false),
            ("添加书签", Settings.Shortcuts.AddBookmark, false),
            ("上一章", Settings.Shortcuts.PreviousChapter, false),
            ("下一章", Settings.Shortcuts.NextChapter, false),
            ("纯文字透明模式", Settings.Shortcuts.TransparentTextMode, false),
            ("背景透明度滚轮", Settings.Shortcuts.BackgroundOpacityWheel, true),
            ("文字透明度滚轮", Settings.Shortcuts.TextOpacityWheel, true)
        }.Select(shortcut => (shortcut.Name, shortcut.Text, shortcut.Wheel, AllowUnmodifiedKey: false))
        .Concat(new (string Name, string Text, bool Wheel, bool AllowUnmodifiedKey)[]
        {
            ("上一页", Settings.Shortcuts.PreviousPage, false, true),
            ("上一页第二绑定", Settings.Shortcuts.PreviousPageAlternate, false, true),
            ("下一页", Settings.Shortcuts.NextPage, false, true),
            ("下一页第二绑定", Settings.Shortcuts.NextPageAlternate, false, true)
        });
        var signatures = new HashSet<string>(bindings.Select(binding =>
            $"{(int)(binding.Modifiers & ~HotkeyModifiers.NoRepeat)}:VK{binding.VirtualKey}"), StringComparer.OrdinalIgnoreCase);
        foreach (var shortcut in shortcutDefinitions)
        {
            if (!ShortcutText.TryNormalize(shortcut.Text, shortcut.Wheel, out var signature, out var shortcutError,
                    allowUnmodifiedKey: shortcut.AllowUnmodifiedKey))
            {
                return RejectSettings($"{shortcut.Name}：{shortcutError}", ShortcutFieldPath(shortcut.Name));
            }

            if (!signatures.Add(signature))
            {
                return RejectSettings($"快捷键冲突：{shortcut.Name} 使用了重复组合。", ShortcutFieldPath(shortcut.Name));
            }
        }

        if (Settings.EdgeHide.Enabled && !_edgeHideWasApplied && !Settings.FirstUse.EdgeHideExplained && ConfirmEdgeHideIntroduction is not null
            && !await ConfirmEdgeHideIntroduction())
        {
            Settings.EdgeHide.Enabled = false;
            OnPropertyChanged(nameof(Settings));
            SettingsFeedback = "已取消启用鼠标移出隐藏。";
            return false;
        }

        var applyError = ApplyHotkeys?.Invoke(bindings);
        if (!string.IsNullOrWhiteSpace(applyError))
        {
            return RejectSettings(applyError);
        }

        Settings.Hotkeys = bindings.ToList();
        _edgeHideWasApplied = Settings.EdgeHide.Enabled;
        NormalizeAppearance();
        ApplyThemePalette();
        ApplyReaderAppearance?.Invoke();
        var saved = await SaveAppliedSettingsAsync();
        OnPropertyChanged(nameof(Settings));
        NotifyOperationHelpChanged();
        if (saved) SettingsFeedback = "设置已保存";
        if (showConfirmation && saved)
        {
            StatusMessage = "设置已保存";
        }

        return true;
    }

    private async Task<bool> SaveAppliedSettingsAsync()
    {
        try { await SaveSettingsCoreAsync(); return true; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ReportSettingsProblem($"设置已生效，但无法保存到本机：{exception.Message}。请检查文件权限或磁盘空间。");
            return false;
        }
    }

    private static string? ShortcutFieldPath(string name) => name switch
    {
        "全屏" => "Settings.Shortcuts.FullScreen", "显示/隐藏界面" => "Settings.Shortcuts.ToggleChrome",
        "切换昼夜模式" => "Settings.Shortcuts.ToggleTheme", "窗口置顶" => "Settings.Shortcuts.ToggleTopmost",
        "添加书签" => "Settings.Shortcuts.AddBookmark", "上一章" => "Settings.Shortcuts.PreviousChapter",
        "下一章" => "Settings.Shortcuts.NextChapter", "纯文字透明模式" => "Settings.Shortcuts.TransparentTextMode",
        "背景透明度滚轮" => "Settings.Shortcuts.BackgroundOpacityWheel", "文字透明度滚轮" => "Settings.Shortcuts.TextOpacityWheel",
        "上一页" => "Settings.Shortcuts.PreviousPage", "上一页第二绑定" => "Settings.Shortcuts.PreviousPageAlternate",
        "下一页" => "Settings.Shortcuts.NextPage", "下一页第二绑定" => "Settings.Shortcuts.NextPageAlternate", _ => null
    };

    [RelayCommand]
    private void SetLibraryFilter(string? filter)
    {
        LibraryFilter = string.IsNullOrWhiteSpace(filter) ? "全部" : filter;
    }

    [RelayCommand]
    private async Task ToggleDarkThemeAsync()
    {
        Settings.Appearance.DarkTheme = !Settings.Appearance.DarkTheme;
        ApplyThemePalette();
        ApplyReaderAppearance?.Invoke();
        OnPropertyChanged(nameof(Settings));
        NotifyOperationHelpChanged();
        StatusMessage = IsDarkTheme ? "已切换为黑夜模式" : "已切换为白天模式";
        await SaveSettingsCoreAsync();
    }

    public void AdjustBackgroundOpacity(int direction)
    {
        Settings.Appearance.BackgroundOpacity = Math.Clamp(
            Settings.Appearance.BackgroundOpacity + Math.Sign(direction) * 0.05, 0, 1);
        ApplyReaderAppearance?.Invoke();
        OnPropertyChanged(nameof(Settings));
        StatusMessage = $"背景透明度 {Settings.Appearance.BackgroundOpacity:P0}";
        QueueSettingsSave();
    }

    public void AdjustTextOpacity(int direction)
    {
        Settings.Appearance.TextOpacity = Math.Clamp(
            Settings.Appearance.TextOpacity + Math.Sign(direction) * 0.05, 0.1, 1);
        ApplyReaderAppearance?.Invoke();
        OnPropertyChanged(nameof(Settings));
        StatusMessage = $"文字透明度 {Settings.Appearance.TextOpacity:P0}";
        QueueSettingsSave();
    }

    public async Task UpdateCurrentOffsetAsync(int characterOffset, CancellationToken cancellationToken = default)
    {
        if (CurrentChapter is null)
        {
            return;
        }

        await _session.MoveToAsync(CurrentChapter.Key, characterOffset, cancellationToken);
        SyncCurrentBookProgress();
        OnPropertyChanged(nameof(CurrentLocator));
    }

    public Task SaveProgressAsync(CancellationToken cancellationToken = default) => _session.SaveAsync(cancellationToken);

    public async Task ShutdownAsync(CancellationToken cancellationToken = default, int? visibleOffset = null)
    {
        SearchCommand.Cancel();
        _indexCancellation?.Cancel();
        _settingsSaveCancellation?.Cancel();
        await SaveSettingsCoreAsync(cancellationToken);
        if (visibleOffset is { } offset && CurrentPage == PageKind.Reader && CurrentChapter is { } chapter)
            await _session.MoveToAsync(chapter.Key, offset, cancellationToken);
        else
            await _session.SaveAsync(cancellationToken);
    }

    partial void OnLibraryQueryChanged(string value) => ApplyLibraryFilter();

    partial void OnLibraryFilterChanged(string value) => ApplyLibraryFilter();

    private async Task RefreshLibraryAsync(CancellationToken cancellationToken = default)
    {
        var records = await _repository.GetBooksAsync(cancellationToken);
        Books.Clear();
        foreach (var record in records)
        {
            var available = File.Exists(record.SourcePath);
            if (available != record.SourceAvailable)
            {
                await _repository.UpdateBookAvailabilityAsync(record.Id, available, cancellationToken);
            }

            Books.Add(record with { SourceAvailable = available });
        }

        RecentBooks.Clear();
        foreach (var book in Books.Where(book => book.LastOpenedAt is not null).OrderByDescending(book => book.LastOpenedAt).Take(5))
        {
            RecentBooks.Add(book);
        }

        OnPropertyChanged(nameof(CanContinueReading));
        ContinueReadingCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(LastReadBook));
        OnPropertyChanged(nameof(LastReadDescription));

        ApplyLibraryFilter();
        if (ShelfSection == "书签" && CurrentPage == PageKind.Library)
            await RefreshShelfBookmarksAsync(cancellationToken);
    }

    private void ApplyLibraryFilter()
    {
        var query = LibraryQuery.Trim();
        var items = Books.Where(book => string.IsNullOrEmpty(query) || book.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        if (ShelfSection == "最近阅读")
            items = items.Where(book => book.LastOpenedAt is not null).OrderByDescending(book => book.LastOpenedAt);
        items = LibraryFilter switch
        {
            "在读" => items.Where(book => book.Status == ReadingStatus.Reading),
            "已读完" => items.Where(book => book.Status == ReadingStatus.Finished),
            "未开始" => items.Where(book => book.Status == ReadingStatus.NotStarted),
            "TXT" => items.Where(book => book.Format == BookFormat.Txt),
            "EPUB" => items.Where(book => book.Format == BookFormat.Epub),
            "源文件不可用" => items.Where(book => !book.SourceAvailable),
            _ => items
        };

        FilteredBooks.Clear();
        foreach (var item in items)
        {
            FilteredBooks.Add(item);
        }

        OnPropertyChanged(nameof(HasBooks));
        OnPropertyChanged(nameof(HasFilteredBooks));
        FilterShelfBookmarks();
    }

    private async Task LoadBookmarksAsync(Guid bookId)
    {
        Bookmarks.Clear();
        foreach (var bookmark in await _repository.GetBookmarksAsync(bookId))
        {
            Bookmarks.Add(bookmark);
        }
    }

    private void StartIndexing(Guid bookId, BookDocument? document)
    {
        if (document is null)
        {
            return;
        }

        _indexCancellation?.Cancel();
        _indexCancellation?.Dispose();
        _indexCancellation = new CancellationTokenSource();
        var cancellationToken = _indexCancellation.Token;
        var progress = new Progress<double>(value => IndexProgress = value);
        _indexReady = Task.Run(async () =>
        {
            try
            {
                await _index.IndexAsync(bookId, document, progress, cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => StatusMessage = "全文索引创建失败，阅读不受影响");
            }
            return false;
        }, cancellationToken);
    }

    private void NormalizeAppearance()
    {
        var appearance = Settings.Appearance;
        appearance.FontSize = ClampFinite(appearance.FontSize, FontMatchPolicy.MinimumSize, FontMatchPolicy.MaximumSize, 18);
        appearance.FontWeight = Math.Clamp(appearance.FontWeight, 100, 900);
        appearance.CharacterSpacing = ClampFinite(appearance.CharacterSpacing, CharacterSpacingPolicy.Minimum, CharacterSpacingPolicy.Maximum, 0);
        appearance.LineHeight = ClampFinite(appearance.LineHeight, LineSpacingPolicy.MinimumMultiplier, LineSpacingPolicy.MaximumMultiplier, 1.65);
        appearance.ParagraphSpacing = ClampFinite(appearance.ParagraphSpacing, 0, 48, 8);
        appearance.BackgroundOpacity = ClampFinite(appearance.BackgroundOpacity, 0, 1, 1);
        appearance.TextOpacity = ClampFinite(appearance.TextOpacity, 0.1, 1, 1);
        appearance.Theme = string.Equals(appearance.Theme, "Sepia", StringComparison.OrdinalIgnoreCase) ? "Sepia" : "Mist";
        Settings.BookmarkPreviewLines = Math.Clamp(Settings.BookmarkPreviewLines, 1, 5);
    }

    private void ApplyThemePalette()
    {
        var appearance = Settings.Appearance;
        var palette = ReaderThemePalette.For(appearance);
        appearance.Background = palette.Background;
        appearance.Foreground = palette.Foreground;
        ApplyApplicationPalette(
            surface: palette.Surface, panel: palette.Panel, input: palette.Input, border: palette.Border,
            accent: palette.Accent, accentHover: palette.AccentHover, track: palette.Track,
            primaryText: palette.PrimaryText, secondaryText: palette.SecondaryText,
            hoverOverlay: palette.HoverOverlay, selectionOverlay: palette.SelectionOverlay, navigationSelection: palette.NavigationSelection);
        SetApplicationBrushColor("ActionBrush", palette.Action);
        SetApplicationBrushColor("ActionTextBrush", palette.ActionText);
        SetApplicationBrushColor("TintBrush", palette.Tint);
        SetApplicationBrushColor("MutedBrush", palette.Muted);
        SetApplicationBrushColor("DangerBrush", palette.Warning);
        SetApplicationBrushColor("ReaderChromeTextBrush", IsDarkTheme ? palette.PrimaryText : palette.SecondaryText);
    }

    private static void ApplyApplicationPalette(
        string surface,
        string panel,
        string input,
        string border,
        string accent,
        string accentHover,
        string track,
        string primaryText,
        string secondaryText,
        string hoverOverlay,
        string selectionOverlay,
        string navigationSelection)
    {
        SetApplicationColor("Surface", surface);
        SetApplicationColor("Panel", panel);
        SetApplicationColor("Input", input);
        SetApplicationColor("BorderColor", border);
        SetApplicationColor("Steel600", accent);
        SetApplicationColor("Steel500", accentHover);
        SetApplicationColor("Steel100", track);
        SetApplicationColor("TextPrimary", primaryText);
        SetApplicationColor("TextSecondary", secondaryText);
        SetApplicationBrushColor("SurfaceBrush", surface);
        SetApplicationBrushColor("PanelBrush", panel);
        SetApplicationBrushColor("InputBrush", input);
        SetApplicationBrushColor("BorderBrush", border);
        SetApplicationBrushColor("Steel600Brush", accent);
        SetApplicationBrushColor("Steel500Brush", accentHover);
        SetApplicationBrushColor("Steel100Brush", track);
        SetApplicationBrushColor("TextPrimaryBrush", primaryText);
        SetApplicationBrushColor("TextSecondaryBrush", secondaryText);
        SetApplicationBrushColor("HoverOverlayBrush", hoverOverlay);
        SetApplicationBrushColor("SelectionOverlayBrush", selectionOverlay);
        SetApplicationBrushColor("NavigationSelectionBrush", navigationSelection);
    }

    private static void SetApplicationColor(string resourceKey, string colorValue)
    {
        if (System.Windows.Application.Current is not { } application
            || System.Windows.Media.ColorConverter.ConvertFromString(colorValue) is not System.Windows.Media.Color color)
        {
            return;
        }

        SetResourceValue(application.Resources, resourceKey, color);
    }

    private static void SetApplicationBrushColor(string resourceKey, string colorValue)
    {
        if (System.Windows.Application.Current is not { } application
            || System.Windows.Media.ColorConverter.ConvertFromString(colorValue) is not System.Windows.Media.Color color)
        {
            return;
        }

        if (application.TryFindResource(resourceKey) is System.Windows.Media.SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = color;
            return;
        }

        // DynamicResource consumers must also be invalidated when a template or style
        // has caused WPF to freeze the original brush instance.
        SetResourceValue(application.Resources, resourceKey, new System.Windows.Media.SolidColorBrush(color));
    }

    private static bool SetResourceValue(System.Windows.ResourceDictionary dictionary, string resourceKey, object value)
    {
        if (dictionary.Contains(resourceKey))
        {
            dictionary[resourceKey] = value;
            return true;
        }

        foreach (var mergedDictionary in dictionary.MergedDictionaries)
        {
            if (SetResourceValue(mergedDictionary, resourceKey, value))
            {
                return true;
            }
        }

        return false;
    }

    private void SyncCurrentBookProgress()
    {
        if (CurrentBook is null || _session.CurrentLocator is null)
        {
            return;
        }

        var locator = _session.CurrentLocator;
        var status = locator.Percentage >= 0.999 ? ReadingStatus.Finished : ReadingStatus.Reading;
        var updated = CurrentBook with
        {
            Progress = locator.Percentage,
            Status = status,
            LastOpenedAt = DateTimeOffset.UtcNow
        };
        CurrentBook = updated;
        ReplaceRecord(Books, updated);
        ReplaceRecord(FilteredBooks, updated);
        ReplaceRecord(RecentBooks, updated);
    }

    private static void ReplaceRecord(ObservableCollection<BookRecord> records, BookRecord replacement)
    {
        for (var index = 0; index < records.Count; index++)
        {
            if (records[index].Id == replacement.Id)
            {
                records[index] = replacement;
                return;
            }
        }
    }

    private static double ClampFinite(double value, double minimum, double maximum, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;

    public void QueueSettingsSave()
    {
        _settingsSaveCancellation?.Cancel();
        _settingsSaveCancellation?.Dispose();
        _settingsSaveCancellation = new CancellationTokenSource();
        var token = _settingsSaveCancellation.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400, token);
                await SaveSettingsCoreAsync(token);
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private async Task SaveSettingsCoreAsync(CancellationToken cancellationToken = default)
    {
        await _settingsWrite.WaitAsync(cancellationToken);
        try
        {
            await _settingsStore.SaveAsync(Settings, cancellationToken);
        }
        finally
        {
            _settingsWrite.Release();
        }
    }
}

internal static class ReadOnlyListExtensions
{
    public static int IndexOf<T>(this IReadOnlyList<T> list, T item)
    {
        for (var index = 0; index < list.Count; index++)
        {
            if (EqualityComparer<T>.Default.Equals(list[index], item))
            {
                return index;
            }
        }

        return -1;
    }
}
