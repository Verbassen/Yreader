using System.ComponentModel;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Yreader.Core.Services;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Yreader.App.Fonts;

public sealed class FontMatchController : IDisposable
{
    private readonly MainWindow _host;
    private readonly ReaderFontCatalog _catalog;
    private CancellationTokenSource? _session;
    private CancellationTokenSource? _analysis;
    private FontMatchWindow? _card;
    private FontRegionWindow? _selector;
    private FontSample? _sample;
    private NativeFontHint? _hint;
    private FontTextGroup? _reportedGroup;
    private IReadOnlyList<ReaderFont> _fonts = [];
    private FontMatchIntent? _intent;
    private ReadingFontStyle? _before;
    private ReadingFontStyle? _applied;
    private string? _lastFont;
    private bool _lastApplyFont = true;
    private bool _sampling;
    private bool _committing;
    private bool _disposed;
    private bool _keepHostHidden;
    private double _lastDpi;
    private double _candidateDpi;
    private readonly FontCandidateProvider _candidateProvider;
    private string? _analysisNotice;

    public bool IsInteracting => _sampling || _selector is not null || (_card is not null && !_card.IsDownloading);
    public bool IsSampling => _sampling;

    public FontMatchController(MainWindow host, FontCandidateProvider? candidateProvider = null)
    {
        _host = host;
        _candidateProvider = candidateProvider ?? FontCandidateProvider.Current;
        _catalog = ReaderFontCatalog.Current;
        _host.Workspace.PropertyChanged += WorkspaceChanged;
        SystemEvents.SessionSwitch += SessionSwitched;
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        _host.DpiChanged += ReaderDpiChanged;
    }

    public async Task TriggerAsync()
    {
        if (_disposed || _sampling || _host.Modes?.IsBossHidden == true || _host.IsIntroductionOpen) return;
        if (_card is { } current)
        {
            if (current.IsDownloading) { current.Show(); return; }
            if (!current.IsBusy) current.InvokePrimary();
            return;
        }
        _session = new CancellationTokenSource();
        _keepHostHidden = false;
        _intent = new(_host.Workspace.CurrentBook?.Id, _host.Workspace.ReadingFontStyle);
        var token = _session.Token;
        var point = Forms.Cursor.Position;
        try
        {
            _sampling = true;
            var screen = Forms.Screen.FromPoint(point);
            var dpi = GetScaleAt(point);
            var width = Math.Min(screen.Bounds.Width, (int)(620 * dpi));
            var height = Math.Min(screen.Bounds.Height, (int)(150 * dpi));
            var area = new Drawing.Rectangle(Math.Clamp(point.X - width / 2, screen.Bounds.Left, screen.Bounds.Right - width),
                Math.Clamp(point.Y - height / 2, screen.Bounds.Top, screen.Bounds.Bottom - height), width, height);
            (FontSample Sample, NativeFontHint? Hint) capture;
            try { capture = await CaptureAsync(area, point, readNative: true, token); }
            finally { _sampling = false; }
            _sample = capture.Sample; _hint = capture.Hint;
            token.ThrowIfCancellationRequested();
            ShowCard(point);
            _fonts = await _catalog.GetChoicesAsync().WaitAsync(token);
            await RecognizeAsync(token);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!token.IsCancellationRequested) ShowError(e.Message, point); }
        finally { if (_card is null) _sampling = false; }
    }

    private async Task<(FontSample Sample, NativeFontHint? Hint)> CaptureAsync(Drawing.Rectangle area, Drawing.Point point, bool readNative, CancellationToken token)
    {
        _host.PrepareForFontSampling();
        using var visibility = await FontCaptureVisibility.PrepareAsync(_host, area,
            () => !_disposed && !_keepHostHidden && _host.Modes?.IsBossHidden != true, token);
        var sample = await visibility.CaptureAfterRepaintAsync(() => FontSample.Capture(area, point), token);
        var hint = readNative ? await NativeFontSampler.ReadAsync(point, token) : null;
        return (sample, hint);
    }

    public async Task TriggerRegionAsync()
    {
        if (_disposed || _sampling || _host.Modes?.IsBossHidden == true || _host.IsIntroductionOpen) return;
        if (_card is { } existing)
        {
            if (!existing.IsBusy) await ReselectAsync();
            return;
        }
        _session = new(); _keepHostHidden = false; _sampling = true;
        _intent = new(_host.Workspace.CurrentBook?.Id, _host.Workspace.ReadingFontStyle);
        var token = _session.Token;
        try
        {
            // Menu input has no target text under the cursor. Let the menu close, then explicitly select.
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            token.ThrowIfCancellationRequested();
            _fonts = await _catalog.GetChoicesAsync().WaitAsync(token);
            token.ThrowIfCancellationRequested();
            ShowCard(Forms.Cursor.Position, false);
            await ReselectAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowError(e.Message, Forms.Cursor.Position); }
        finally { _sampling = false; }
    }

    private void ShowCard(Drawing.Point point, bool visible = true)
    {
        var card = new FontMatchWindow();
        _card = card;
        card.Closed += (_, _) => { if (ReferenceEquals(_card, card)) Cancel(); };
        card.ApplyRequested += async () => await ApplyAsync();
        card.ReselectRequested += async () => await ReselectAsync();
        card.GroupChanged += async () => await AnalyzeGroupAsync();
        card.ChoiceChanged += RefreshChoice;
        card.RecommendRequested += RecommendChineseFont;
        card.UndoRequested += async () => await UndoAsync();
        card.SizeChanged += (_, _) => PositionCard(card, point);
        card.DragCompleted += () => KeepCardOnScreen(card);
        card.DpiChanged += (_, _) => card.Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_card, card) || !card.IsVisible) return;
            PositionCard(card, point);
            RefreshChoice();
        }, DispatcherPriority.ContextIdle);
        if (visible) { card.Show(); PositionCard(card, point); }
    }

    private void PositionCard(FontMatchWindow card, Drawing.Point point)
    {
        if (!card.IsLoaded) return;
        if (card.HasUserPosition) { KeepCardOnScreen(card); return; }
        var screen = Forms.Screen.FromPoint(point).WorkingArea;
        var scale = GetScaleAt(point);
        var width = (int)Math.Ceiling(card.ActualWidth * scale);
        var height = (int)Math.Ceiling(card.ActualHeight * scale);
        var left = point.X + (int)(22 * scale);
        if (left + width > screen.Right) left = point.X - width - (int)(22 * scale);
        left = Math.Clamp(left, screen.Left, Math.Max(screen.Left, screen.Right - width));
        var top = Math.Clamp(point.Y + (int)(20 * scale), screen.Top, Math.Max(screen.Top, screen.Bottom - height));
        PlacePhysical(card, left, top);
    }

    private static void KeepCardOnScreen(FontMatchWindow card)
    {
        if (!card.IsLoaded) return;
        var handle = new WindowInteropHelper(card).Handle;
        var screen = Forms.Screen.FromHandle(handle).WorkingArea;
        var origin = card.PointToScreen(new Point());
        var dpi = VisualTreeHelper.GetDpi(card);
        var left = Math.Clamp((int)origin.X, screen.Left, Math.Max(screen.Left, screen.Right - (int)Math.Ceiling(card.ActualWidth * dpi.DpiScaleX)));
        var top = Math.Clamp((int)origin.Y, screen.Top, Math.Max(screen.Top, screen.Bottom - (int)Math.Ceiling(card.ActualHeight * dpi.DpiScaleY)));
        if (Math.Abs(left - origin.X) > 1 || Math.Abs(top - origin.Y) > 1) PlacePhysical(card, left, top);
    }

    private async Task RecognizeAsync(CancellationToken token)
    {
        if (_sample is not { } sample || _card is not { } card) return;
        IReadOnlyList<FontTextGroup> groups;
        try { groups = await sample.RecognizeAsync(token); }
        catch (Exception e) when (e is not OperationCanceledException && _hint is not null)
        { groups = []; }
        token.ThrowIfCancellationRequested();
        FontTextGroup? hinted = null;
        if (_hint is { } hint)
        {
            var bounds = Drawing.Rectangle.Intersect(sample.ScreenBounds, Drawing.Rectangle.Round(new Drawing.RectangleF((float)hint.Bounds.X, (float)hint.Bounds.Y, (float)hint.Bounds.Width, (float)hint.Bounds.Height)));
            if (bounds.Width > 3 && bounds.Height > 3 && hint.Text.Length > 1)
            {
                var rect = new Int32Rect(bounds.X - sample.ScreenBounds.X, bounds.Y - sample.ScreenBounds.Y, bounds.Width, bounds.Height);
                hinted = FontSampleText.GroupLines(sample, new[] { (IReadOnlyList<SampleWord>)new[] { new SampleWord(hint.Text, rect) } })
                    .MinBy(group => Distance(group.Bounds, sample.Pointer.X - sample.ScreenBounds.X, sample.Pointer.Y - sample.ScreenBounds.Y));
                // OCR boxes provide tighter ink bounds; use them when the line text agrees.
                var hintLetters = FontSampleText.LettersOnly(hint.Text);
                var existing = groups.FirstOrDefault(g => hintLetters.Length > 0 && FontSampleText.LettersOnly(g.Text).Contains(hintLetters, StringComparison.Ordinal)
                    && g.Bounds.Y <= rect.Y + rect.Height && g.Bounds.Y + g.Bounds.Height >= rect.Y);
                if (existing is not null && !hint.Mixed) hinted = existing;
                else if (hint.Mixed || bounds.Width < hint.Bounds.Width - 2 || bounds.Height < hint.Bounds.Height - 2) hinted = null;
                else if (hinted is not null) groups = new[] { hinted }.Concat(groups).ToArray();
            }
        }
        _reportedGroup = hinted;
        if (groups.Count == 0)
        {
            card.SetReady("文字不足，请重选至少两个完整文字。", false, false);
            return;
        }
        var px = sample.Pointer.X - sample.ScreenBounds.X;
        var py = sample.Pointer.Y - sample.ScreenBounds.Y;
        var selected = hinted ?? groups.MinBy(g => Distance(g.Bounds, px, py));
        if (hinted is null && selected is not null && Distance(selected.Bounds, px, py) > Math.Pow(28 * GetScaleAt(sample.Pointer), 2))
        {
            card.SetGroups(groups, null);
            card.SetReady("请选择文字组，或重新框选。", false, false);
            return;
        }
        card.SetGroups(groups, selected);
        await AnalyzeGroupAsync();
    }

    private async Task AnalyzeGroupAsync()
    {
        if (_sample is not { } sample || _card is not { SelectedGroup: { } group } card || _session is null) return;
        _analysis?.Cancel(); _analysis?.Dispose();
        _analysis = CancellationTokenSource.CreateLinkedTokenSource(_session.Token);
        var token = _analysis.Token;
        card.SetBusy("正在匹配字体…");
        try
        {
            if (group.Text.EnumerateRunes().Count(Rune.IsLetter) < 2)
            {
                card.SetReady("文字不足，请重选至少两个完整文字。", false, false);
                return;
            }
            var dpi = VisualTreeHelper.GetDpi(_host).DpiScaleY;
            var reported = ReferenceEquals(group, _reportedGroup) && _hint?.Mixed == false && !string.IsNullOrWhiteSpace(_hint.Family) ? _hint.Family : null;
            var result = await _candidateProvider.AnalyzeAsync(sample, group, _fonts, reported,
                _host.Workspace.Settings.Appearance.FontFamily, _host.Workspace.Settings.Appearance.FontSize, dpi, token);
            var candidates = result.Candidates;
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_card, card)) return;
            if (reported is not null)
            {
                var sourceFont = ReaderFontCatalog.ReportedFont(_fonts, reported);
                if (!candidates.Any(candidate => candidate.Font.Id == sourceFont.Id && candidate.ReportedBySource))
                    candidates = new[] { new FontMatchCandidate(sourceFont, sourceFont.Available
                        ? FontVisualMatcher.EstimateFor(sample, group, sourceFont, dpi) : _host.Workspace.Settings.Appearance.FontSize, 0, true) }
                        .Concat(candidates.Where(c => c.Font.Id != sourceFont.Id)).Take(3).ToArray();
            }
            if (candidates.Count == 0) { card.SetReady("未找到合适字体，请重新框选。", false, false); return; }
            card.SetCandidates(candidates, _fonts, reported, result.Model?.ModelName);
            _analysisNotice = result.Model is null ? result.Notice : null;
            _candidateDpi = dpi;
            _lastFont = null;
            RefreshChoice();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!token.IsCancellationRequested && ReferenceEquals(_card, card)) card.SetReady("匹配未完成，请重试。", false, false, e.Message); }
    }

    private void RefreshChoice()
    {
        if (_sample is not { } sample || _card is not { SelectedFont: { } selected, SelectedGroup: { } group } card || card.IsBusy) return;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(_host).DpiScaleY;
            var chosen = card.ApplyFont ? selected : CurrentFont();
            if (_lastFont != chosen.Id || _lastApplyFont != card.ApplyFont || Math.Abs(_lastDpi - dpi) > .001)
            {
                var estimate = !chosen.Available ? _host.Workspace.ReadingFontStyle.Size
                    : Math.Abs(_candidateDpi - dpi) < .001 && card.CandidateFor(chosen) is { } candidate ? candidate.Size
                    : FontVisualMatcher.EstimateFor(sample, group, chosen, dpi);
                card.SetSize(estimate);
                _lastFont = chosen.Id; _lastApplyFont = card.ApplyFont; _lastDpi = dpi;
            }
            var size = card.ApplySize ? card.SelectedSize : _host.Workspace.ReadingFontStyle.Size;
            var family = chosen.Available ? _catalog.Resolve(chosen) : null;
            card.ShowPreview(sample, group, family, size, dpi);
            var supported = FontMatchPolicy.IsSupportedSize(size);
            var coverage = family is null ? null : FontFallback.Inspect(family, group.Text + "\n" + _host.GetVisibleReaderSample());
            card.ShowCoverage(coverage);
            var canResolve = chosen.Available || chosen.CanDownload;
            var note = !supported ? "字号需在 6–96 之间。"
                : !canResolve ? "暂无下载来源，请选择其他字体。"
                : card.ApplyFont && coverage?.HasUnresolved == true ? "部分文字无法显示，请更换字体。"
                : card.ApplyFont && coverage?.MostlyChinese == true ? "此字体不支持多数中文，建议更换。"
                : card.ApplyFont && coverage?.Characters.Count > 0 ? "部分文字使用备用字体。"
                : !chosen.Available ? "下载后可预览。"
                : !card.ApplyFont ? string.Empty
                : _analysisNotice is not null ? "模型暂不可用，已提供相近字体。"
                : card.ReportedFamily is null && !card.HasModelCandidates ? "未识别原字体，可试用相近字体。"
                : card.SelectedIsReported ? string.Empty : "请对照原图预览。";
            card.SetReady(note, supported && canResolve && (!card.ApplyFont || coverage?.HasUnresolved != true)
                && (card.ApplyFont || card.ApplySize), chosen.CanDownload);
        }
        catch (Exception e) { card.ShowCoverage(null); card.SetReady("字体无法预览，请选择其他字体。", false, false, e.Message); }
    }

    private void RecommendChineseFont()
    {
        if (_card is not { } card) return;
        var chinese = string.Concat((_host.GetVisibleReaderSample() + card.SelectedGroup?.Text)
            .EnumerateRunes().Where(FontFallback.IsChinese).Distinct().Take(128));
        var preferred = new[] { "Microsoft YaHei", "SimSun", "KaiTi", "Source Han Sans SC", "Source Han Serif SC" };
        var font = _fonts.Where(f => f.Available && f.Id != card.SelectedFont?.Id)
            .OrderBy(f => { var index = Array.FindIndex(preferred, name => ReaderFontCatalog.MatchesName(name, f.Family)); return index < 0 ? 100 : index; })
            .FirstOrDefault(f => ReaderFontCatalog.Covers(_catalog.Resolve(f), chinese));
        if (font is not null) card.SelectFont(font);
        else card.SetFeedback("未找到可用中文字体，可下载思源字体。\n也可仅应用字号。");
    }

    private ReaderFont CurrentFont() => _fonts.FirstOrDefault(f => f.Family == _host.Workspace.ReadingFontStyle.Family && f.AssetId == _host.Workspace.ReadingFontStyle.AssetId)
        ?? new(_host.Workspace.ReadingFontStyle.Family, _host.Workspace.ReadingFontStyle.Family, _host.Workspace.ReadingFontStyle.Family, true, _host.Workspace.ReadingFontStyle.AssetId);

    private async Task ApplyAsync()
    {
        if (_committing || _session is null || _card is not { SelectedFont: { } selected, SelectedGroup: { } group } card || _sample is not { } sample) return;
        var token = _session.Token;
        var failureMessage = "应用失败，请查看详情。";
        try
        {
            if (!IsIntentValid()) { card.SetReady("阅读设置已变化，请重新取样。", false, false); return; }
            var chosen = card.ApplyFont ? selected : CurrentFont();
            var downloaded = !chosen.Available;
            if (downloaded)
            {
                failureMessage = "字体下载失败，请重试。";
                card.SetDownloading(-1);
                var progress = new Progress<double>(fraction => { if (!token.IsCancellationRequested && ReferenceEquals(_card, card) && card.IsDownloading) card.SetDownloading(fraction); });
                chosen = await _catalog.DownloadAsync(chosen, progress, token);
                token.ThrowIfCancellationRequested();
                card.FinishDownloading();
                card.ReplaceDownloadedFont(chosen);
                _fonts = _fonts.Select(font => font.Id == chosen.Id || font.AssetId == chosen.AssetId ? font with { Available = true } : font).ToArray();
                if (card.CandidateFor(chosen) is { ModelPrediction: not null } candidate)
                {
                    var reviewed = await FontVisualMatcher.ReviewModelAsync(sample, group, candidate with { Font = chosen }, VisualTreeHelper.GetDpi(_host).DpiScaleY, token);
                    token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(_card, card)) return;
                    card.UpdateCandidate(reviewed);
                }
                _lastFont = null;
                _candidateDpi = double.NaN;
                if (!card.SelectedIsReported)
                {
                    RefreshChoice();
                    if (card.CanApply && card.FeedbackText is "" or "请对照原图预览。" or "未识别原字体，可试用相近字体。" or "模型暂不可用，已提供相近字体。")
                        card.SetFeedback("已下载，请预览后应用。");
                    return;
                }
            }
            failureMessage = "应用失败，请查看详情。";
            if (!IsIntentValid()) { card.SetReady("阅读设置已变化，请重新取样。", false, false); return; }
            var family = _catalog.Resolve(chosen);
            var visible = _host.GetVisibleReaderSample();
            var coverage = FontFallback.Inspect(family, group.Text + "\n" + visible);
            card.ShowCoverage(coverage);
            if (card.ApplyFont && coverage.HasUnresolved)
            {
                card.SetReady("部分文字无法显示，请更换字体。", false, false);
                return;
            }
            var dpi = VisualTreeHelper.GetDpi(_host).DpiScaleY;
            // A download or a monitor move invalidates the earlier size estimate.
            var size = card.ApplySize ? downloaded || Math.Abs(dpi - _lastDpi) > .001
                ? FontVisualMatcher.EstimateFor(sample, group, chosen, dpi) : card.SelectedSize : _host.Workspace.ReadingFontStyle.Size;
            if (!FontMatchPolicy.IsSupportedSize(size)) { card.SetReady("字号需在 6–96 之间。", false, false); return; }
            var style = new ReadingFontStyle(chosen.Family, chosen.AssetId, size);
            _before = _host.Workspace.ReadingFontStyle;
            _committing = true;
            using (_host.PreserveReaderPosition())
            {
                if (!await _host.Workspace.ApplyMatchedFontAsync(style, token))
                {
                    card.SetFeedback("应用失败，已恢复原样式。");
                    return;
                }
            }
            _applied = style;
            _intent = new(_host.Workspace.CurrentBook?.Id, style);
            token.ThrowIfCancellationRequested();
            if (downloaded) card.UpdateCandidateSize(chosen, size);
            _lastDpi = dpi;
            card.SetSize(size);
            card.ShowPreview(sample, group, family, size, dpi);
            var applied = !card.ApplyFont ? "已应用字号。" : card.ApplySize ? "已应用字体和字号。" : "已应用此字体。";
            card.ShowApplied(applied);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (ReferenceEquals(_card, card))
            {
                card.FinishDownloading();
                RefreshChoice();
                var message = e is OperationCanceledException ? "下载超时，请重试。"
                    : e is System.Net.Http.HttpRequestException ? "下载失败，请检查网络后重试。" : failureMessage;
                card.SetFeedback(message, e.Message);
            }
        }
        finally { _committing = false; }
    }

    private async Task UndoAsync()
    {
        if (_before is null || _applied is null || _host.Workspace.ReadingFontStyle != _applied || _session is null) return;
        _committing = true;
        try
        {
            using (_host.PreserveReaderPosition())
                if (await _host.Workspace.ApplyMatchedFontAsync(_before, _session.Token))
                {
                    _applied = null;
                    _intent = new(_host.Workspace.CurrentBook?.Id, _host.Workspace.ReadingFontStyle);
                    _card?.ShowApplied("已恢复原字体和字号。", false);
                }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _card?.SetReady("撤销未完成，请重试。", false, false, e.Message); }
        finally { _committing = false; }
    }

    private async Task ReselectAsync()
    {
        if (_session is null || _host.Modes?.IsBossHidden == true) return;
        var token = _session.Token;
        var point = Forms.Cursor.Position;
        _analysis?.Cancel();
        _card?.Hide();
        _sampling = true;
        try
        {
            var bounds = Forms.Screen.FromPoint(point).Bounds;
            var capture = await CaptureAsync(bounds, point, false, token);
            token.ThrowIfCancellationRequested();
            var selector = new FontRegionWindow(capture.Sample, GetScaleAt(point));
            _selector = selector;
            var picked = selector.ShowDialog();
            _selector = null;
            token.ThrowIfCancellationRequested();
            if (picked == true && selector.SelectedRegion is { } region)
            {
                _sample = capture.Sample.Crop(region); _hint = null; _reportedGroup = null;
                _card?.Show();
                await RecognizeAsync(token);
            }
            else if (_sample is null) Cancel();
            else _card?.Show();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _card?.Show(); _card?.SetReady("取样未完成，请重新框选。", false, false, e.Message); }
        finally { _sampling = false; }
    }

    private bool IsIntentValid() => _intent?.CanApply(_host.Workspace.CurrentBook?.Id, _host.Workspace.ReadingFontStyle, _host.Modes?.IsBossHidden == true) == true;

    private void WorkspaceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_committing || _session is null) return;
        if (e.PropertyName is "CurrentBook" or "Settings")
        {
            if (!IsIntentValid()) Cancel();
        }
    }

    private void ShowError(string message, Drawing.Point point)
    {
        if (_disposed || _session?.IsCancellationRequested != false || _host.Modes?.IsBossHidden == true) return;
        if (_card is null) ShowCard(point);
        _card?.SetReady("取样未完成，请重新框选。", false, false, message);
    }

    public void CancelForBoss() { _keepHostHidden = true; Cancel(); }

    public void Cancel()
    {
        _intent?.Cancel();
        _session?.Cancel(); _analysis?.Cancel();
        var card = _card; _card = null;
        card?.Close();
        var selector = _selector; _selector = null;
        selector?.Close();
        _sample = null; _hint = null; _reportedGroup = null;
        _session?.Dispose(); _session = null;
        _analysis?.Dispose(); _analysis = null;
        _before = null; _applied = null; _lastFont = null;
    }

    private void SessionSwitched(object sender, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionLock) _host.Dispatcher.BeginInvoke(Cancel); }
    private void DisplayChanged(object? sender, EventArgs e) => _host.Dispatcher.BeginInvoke(Cancel);
    private void ReaderDpiChanged(object sender, DpiChangedEventArgs e) => RefreshChoice();
    public void Dispose()
    {
        _disposed = true; Cancel();
        _host.Workspace.PropertyChanged -= WorkspaceChanged;
        SystemEvents.SessionSwitch -= SessionSwitched;
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        _host.DpiChanged -= ReaderDpiChanged;
    }

    private static double Distance(Int32Rect rect, int x, int y) => Math.Pow(x - Math.Clamp(x, rect.X, rect.X + rect.Width), 2) + Math.Pow(y - Math.Clamp(y, rect.Y, rect.Y + rect.Height), 2);
    internal static void PlacePhysical(Window window, int x, int y, int width = 0, int height = 0) =>
        SetWindowPos(new WindowInteropHelper(window).Handle, new IntPtr(-1), x, y, width, height, 0x0010u | (width == 0 ? 0x0001u : 0));
    internal static double GetScaleAt(Drawing.Point point)
    {
        var monitor = MonitorFromPoint(point, 2);
        return GetDpiForMonitor(monitor, 0, out var x, out _) == 0 ? x / 96d : 1;
    }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
