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
    private readonly FontMatchInput? _input;
    private CancellationTokenSource? _session;
    private CancellationTokenSource? _analysis;
    private FontMatchWindow? _card;
    private FontRegionWindow? _selector;
    private FontSample? _sample;
    private NativeFontHint? _hint;
    private FontTextGroup? _reportedGroup;
    private IReadOnlyList<ReaderFont> _fonts = [];
    private FontMatchIntent? _intent;
    private ReadingMatchStyle? _before;
    private ReadingMatchStyle? _applied;
    private ReadingMatchFields _appliedFields;
    private bool _fontAnalysisFailed;
    private string? _lastFont;
    private bool _lastApplyFont = true;
    private bool _lastApplySize = true;
    private bool _sampling;
    private bool _committing;
    private bool _disposed;
    private double _lastDpi;
    private double _candidateDpi;

    public bool IsInteracting => _sampling || _selector is not null || (_card is not null && !_card.IsDownloading);
    public bool IsSampling => _sampling;

    public FontMatchController(MainWindow host, FontMatchInput? input = null)
    {
        _host = host;
        _input = input;
        _catalog = ReaderFontCatalog.Current;
        _host.Workspace.PropertyChanged += WorkspaceChanged;
        SystemEvents.SessionSwitch += SessionSwitched;
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        _host.DpiChanged += ReaderDpiChanged;
    }

    public Task TriggerAsync() => TriggerRegionAsync();

    public async Task TriggerRegionAsync()
    {
        if (_disposed || _sampling || _committing || _host.IsIntroductionOpen) return;
        if (_card is { } existing)
        {
            if (!existing.IsBusy) await ReselectAsync();
            return;
        }
        _session = new(); _sampling = true;
        _intent = NewIntent();
        var token = _session.Token;
        try
        {
            _host.HideForFontMatching();
            // All entry points select first. Repeated shortcuts never invoke the card's Apply action.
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
        card.SetWeight(_host.Workspace.ReadingFontStyle.Weight);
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
            if (!ReferenceEquals(_card, card) || !card.IsVisible || card.IsParkedForCapture) return;
            PositionCard(card, point);
            RefreshChoice();
        }, DispatcherPriority.ContextIdle);
        if (visible) { card.Show(); PositionCard(card, point); }
    }

    private void PositionCard(FontMatchWindow card, Drawing.Point point)
    {
        if (!card.IsLoaded || !card.IsVisible || card.IsParkedForCapture) return;
        if (card.HasUserPosition) { KeepCardOnScreen(card); return; }
        var screen = Forms.Screen.FromPoint(point).WorkingArea;
        var scale = GetScaleAt(point);
        card.FitWorkArea(screen.Width / scale, screen.Height / scale);
        var width = (int)Math.Ceiling(card.ActualWidth * scale);
        var height = (int)Math.Ceiling(card.ActualHeight * scale);
        var left = screen.Left + Math.Max(0, (screen.Width - width) / 2);
        var top = screen.Top + Math.Max(0, (screen.Height - height) / 2);
        PlacePhysical(card, left, top);
    }

    private static void KeepCardOnScreen(FontMatchWindow card)
    {
        if (!card.IsLoaded) return;
        var handle = new WindowInteropHelper(card).Handle;
        var screen = Forms.Screen.FromHandle(handle).WorkingArea;
        var origin = card.PointToScreen(new Point());
        var dpi = VisualTreeHelper.GetDpi(card);
        card.FitWorkArea(screen.Width / dpi.DpiScaleX, screen.Height / dpi.DpiScaleY);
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
        if (groups.Count == 0 && sample.Lines.Count >= 4)
        {
            var line = sample.Lines.MinBy(line => Distance(line.Bounds, sample.Pointer.X - sample.ScreenBounds.X,
                sample.Pointer.Y - sample.ScreenBounds.Y))!;
            groups = [new(line.Text, line.Bounds, line.Words)];
        }
        if (groups.Count == 0)
        {
            card.SetReady("未找到足够的有效文字，已排除标点、数字和符号。请重选包含多个完整文字的正文。", false, false);
            return;
        }
        var px = sample.Pointer.X - sample.ScreenBounds.X;
        var py = sample.Pointer.Y - sample.ScreenBounds.Y;
        var selected = hinted ?? groups.MinBy(g => Distance(g.Bounds, px, py));
        if (hinted is null && selected is not null && Distance(selected.Bounds, px, py) > Math.Pow(28 * GetScaleAt(sample.Pointer), 2))
        {
            card.SetGroups(groups, null);
            card.SetReady("鼠标未命中清晰正文，请从文字组中点选，或使用“重选”。", false, false);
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
        card.SetSpacingEstimate(null);
        card.SetCharacterPitch(null);
        card.SetBusy("正在比较所选文字的字形与大小…");
        try
        {
            var (spacing, characterPitch) = await Task.Run(() =>
                (LineSpacingMatcher.Estimate(sample, sample.Lines, group, token), CharacterSpacingMatcher.MeasurePitch(sample, group)), token);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_card, card)) return;
            card.SetSpacingEstimate(spacing);
            card.SetCharacterPitch(characterPitch);
            var enoughLetters = group.Text.EnumerateRunes().Count(Rune.IsLetter) >= 2;
            if (!enoughLetters && !spacing.IsReliable)
            {
                card.SetReady("有效文字不足，请选择至少两个完整文字；标点、数字和符号不参与匹配。", false, false);
                return;
            }
            var dpi = VisualTreeHelper.GetDpi(_host).DpiScaleY;
            var reported = ReferenceEquals(group, _reportedGroup) ? _hint?.Family : null;
            IReadOnlyList<FontMatchCandidate> candidates;
            var fontAnalysisFailed = !enoughLetters;
            try { candidates = enoughLetters ? await FontVisualMatcher.MatchAsync(sample, group, _fonts, reported,
                _host.Workspace.Settings.Appearance.FontFamily, dpi, token) : []; }
            catch (Exception e) when (e is not OperationCanceledException && (spacing.IsReliable || characterPitch is not null))
            { candidates = []; fontAnalysisFailed = true; }
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_card, card)) return;
            if (reported is not null && enoughLetters)
            {
                var sourceFont = ReaderFontCatalog.ReportedFont(_fonts, reported);
                if (!candidates.Any(candidate => candidate.Font.Id == sourceFont.Id && candidate.ReportedBySource))
                    candidates = new[] { new FontMatchCandidate(sourceFont, sourceFont.Available
                        ? FontVisualMatcher.EstimateFor(sample, group, sourceFont, dpi) : _host.Workspace.Settings.Appearance.FontSize, 0, true) }
                        .Concat(candidates.Where(c => c.Font.Id != sourceFont.Id)).Take(3).ToArray();
            }
            if (candidates.Count == 0)
            {
                if (!spacing.IsReliable && characterPitch is null) { card.SetReady("没有可靠的字体候选，请重选包含多个完整文字的正文。", false, false); return; }
                fontAnalysisFailed = true;
                candidates = [new(CurrentFont(), _host.Workspace.ReadingFontStyle.Size, 0, false)];
            }
            _fontAnalysisFailed = fontAnalysisFailed;
            card.SetCandidates(candidates, _fonts, reported);
            _candidateDpi = dpi;
            _lastFont = null;
            if (_fontAnalysisFailed) card.SetApplicationFields(ReadingMatchFields.None);
            RefreshChoice();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!token.IsCancellationRequested && ReferenceEquals(_card, card)) card.SetReady("分析未完成：" + e.Message, false, false); }
    }

    private void RefreshChoice()
    {
        if (_sample is not { } sample || _card is not { SelectedFont: { } selected, SelectedGroup: { } group } card || card.IsBusy) return;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(_host).DpiScaleY;
            var chosen = card.ApplyFont ? selected : CurrentFont();
            if ((_lastFont != chosen.Id || _lastApplyFont != card.ApplyFont || _lastApplySize != card.ApplySize || Math.Abs(_lastDpi - dpi) > .001) && !_fontAnalysisFailed)
            {
                var estimate = !card.ApplySize || !chosen.Available ? _host.Workspace.ReadingFontStyle.Size
                    : Math.Abs(_candidateDpi - dpi) < .001 && card.CandidateFor(chosen) is { } candidate ? candidate.Size
                    : FontVisualMatcher.EstimateFor(sample, group, chosen, dpi);
                card.SetSize(estimate);
                _lastFont = chosen.Id; _lastApplyFont = card.ApplyFont; _lastApplySize = card.ApplySize; _lastDpi = dpi;
            }
            var size = card.ApplySize ? card.SelectedSize : _host.Workspace.ReadingFontStyle.Size;
            var family = !card.ApplyFont ? _catalog.Resolve(_host.Workspace.Settings.Appearance) : chosen.Available ? _catalog.Resolve(chosen) : null;
            var weight = card.ApplyWeight ? card.SelectedWeight : _host.Workspace.ReadingFontStyle.Weight;
            card.ShowPreview(sample, group, family, size, dpi, weight);
            var spacingLayout = card.RefreshSpacingPreview(sample, family, size, dpi, _host.Workspace.Settings.Appearance.LineHeight, weight,
                _host.Workspace.Settings.Appearance.CharacterSpacing);
            var supported = FontMatchPolicy.IsSupportedSize(size);
            var validSpacing = !card.ApplyCharacterSpacing || CharacterSpacingPolicy.IsSupported(card.SelectedCharacterSpacing);
            var coverage = family is null ? null : FontFallback.Inspect(family, group.Text + "\n" + _host.GetVisibleReaderSample());
            card.ShowCoverage(coverage);
            var canResolve = !card.ApplyFont || chosen.Available || chosen.CanDownload;
            var evidence = _fontAnalysisFailed ? "字体未能匹配。可单独调整字距、行距或手动选择字体。"
                : card.SelectedFields == ReadingMatchFields.CharacterSpacing ? "仅调整字距，字体、字号和行距不变。"
                : card.SelectedFields == ReadingMatchFields.Weight ? "手动调整粗细，请对照截图预览确认。"
                : card.SelectedFields == ReadingMatchFields.LineHeight ? "调整正文行高，请对照预览确认。"
                : !card.ApplyFont ? "正文继续使用当前字体。"
                : card.SelectedIsReported ? $"当前选择：{chosen.Name} · 来源应用报告。"
                : $"当前选择：{chosen.Name} · 替代字体，原字体未确认。";
            var note = !validSpacing ? "字距须在 −2 到 12 之间。负值收紧，0 恢复默认间距。"
                : card.ApplyLineHeight && !spacingLayout.IsMatch ? spacingLayout.Reason ?? "行距暂无法匹配，请检查预览。"
                : !supported ? $"匹配字号 {size:0.##} 超出范围 6–96，请微调或仅应用字体。"
                : !canResolve ? "来源应用报告的字体本机未安装，暂无法自动获取。可选择替代字体，或取消勾选“字体”以仅应用字号。"
                : !chosen.Available ? evidence + (card.SelectedIsReported ? "确认后下载并应用，仅在 Yreader 使用。" : "确认后下载并预览；对照满意后再应用。")
                : evidence + (coverage?.Summary.Length > 0 ? "\n" + coverage.Summary
                    : !card.ApplyLineHeight && card.CanMatchLineSpacing ? "勾选行距可对齐原图。" : "其他样式和阅读位置保留。");
            card.SetReady(note, supported && validSpacing && canResolve && (!card.ApplyFont || coverage?.HasUnresolved != true)
                && (!card.ApplyLineHeight || spacingLayout.IsMatch)
                && card.SelectedFields != ReadingMatchFields.None, card.ApplyFont && chosen.CanDownload);
            _lastDpi = dpi;
        }
        catch (Exception e) { card.ShowCoverage(null); card.SetReady(e.Message, false, false); }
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
        else card.SetFeedback("未找到覆盖样本的本机中文字体。可选择思源字体下载预览，或仅应用字号。");
    }

    private ReaderFont CurrentFont() => _fonts.FirstOrDefault(f => f.Family == _host.Workspace.ReadingFontStyle.Family && f.AssetId == _host.Workspace.ReadingFontStyle.AssetId)
        ?? new(_host.Workspace.ReadingFontStyle.Family, _host.Workspace.ReadingFontStyle.Family, _host.Workspace.ReadingFontStyle.Family, true, _host.Workspace.ReadingFontStyle.AssetId);

    private async Task ApplyAsync()
    {
        if (_committing || _session is null || _card is not { SelectedFont: { } selected, SelectedGroup: { } group } card || _sample is not { } sample) return;
        var token = _session.Token;
        try
        {
            if (!IsIntentValid()) { card.SetReady("阅读目标或字体设置已改变，请重新取样。", false, false); return; }
            if (card.SelectedFields == ReadingMatchFields.None) return;
            var currentDpi = VisualTreeHelper.GetDpi(_host).DpiScaleY;
            if (Math.Abs(currentDpi - _lastDpi) > .001)
            {
                RefreshChoice();
                card.SetFeedback("阅读窗口缩放已变化，预览已刷新，请再次确认应用。");
                return;
            }
            var chosen = card.ApplyFont ? selected : CurrentFont();
            var downloaded = card.ApplyFont && !chosen.Available;
            if (downloaded)
            {
                card.SetDownloading(-1);
                var progress = new Progress<double>(fraction => { if (!token.IsCancellationRequested && ReferenceEquals(_card, card) && card.IsDownloading) card.SetDownloading(fraction); });
                chosen = await _catalog.DownloadAsync(chosen, progress, token);
                token.ThrowIfCancellationRequested();
                card.FinishDownloading();
                card.ReplaceDownloadedFont(chosen);
                _fonts = _fonts.Select(font => font.Id == chosen.Id ? chosen : font).ToArray();
                _lastFont = null;
                _candidateDpi = double.NaN;
                if (!card.SelectedIsReported || card.ApplyLineHeight)
                {
                    RefreshChoice();
                    card.SetFeedback("字体已下载，尚未应用。请对照预览后点击“应用替代字体”。");
                    return;
                }
            }
            if (!IsIntentValid()) { card.SetReady("字体已取得，阅读设置已变化，本次未自动应用。请重新取样。", false, false); return; }
            var family = card.ApplyFont ? _catalog.Resolve(chosen) : _catalog.Resolve(_host.Workspace.Settings.Appearance);
            var visible = _host.GetVisibleReaderSample();
            var coverage = FontFallback.Inspect(family, group.Text + "\n" + visible);
            card.ShowCoverage(coverage);
            if (card.ApplyFont && coverage.HasUnresolved)
                throw new InvalidOperationException("所选字体及备用字体仍无法显示部分文字。请展开查看缺字，选择其他字体或仅应用字号；原样式保持不变。");
            var dpi = VisualTreeHelper.GetDpi(_host).DpiScaleY;
            // A download or a monitor move invalidates the earlier size estimate.
            var size = card.ApplySize ? downloaded || Math.Abs(dpi - _lastDpi) > .001
                ? FontVisualMatcher.EstimateFor(sample, group, chosen, dpi) : card.SelectedSize : _host.Workspace.ReadingFontStyle.Size;
            if (!FontMatchPolicy.IsSupportedSize(size)) throw new InvalidOperationException($"匹配字号 {size:0.##} 超出范围 6–96，请手动调整。");
            var lineHeight = card.ApplyLineHeight ? card.SelectedLineHeight : _host.Workspace.Settings.Appearance.LineHeight;
            var weight = card.ApplyWeight ? card.SelectedWeight : _host.Workspace.ReadingFontStyle.Weight;
            if (card.ApplyLineHeight || card.ApplyCharacterSpacing)
            {
                var layout = card.RefreshSpacingPreview(sample, family, size, dpi, _host.Workspace.Settings.Appearance.LineHeight, weight,
                    _host.Workspace.Settings.Appearance.CharacterSpacing);
                if (card.ApplyLineHeight) lineHeight = card.SelectedLineHeight;
                if (card.ApplyCharacterSpacing && !CharacterSpacingPolicy.IsSupported(card.SelectedCharacterSpacing))
                    throw new InvalidOperationException("字距须在 −2 到 12 之间。");
                if (card.ApplyLineHeight && !layout.IsMatch) throw new InvalidOperationException(layout.Reason ?? "行高预览不可用，请检查字体和字号。");
            }
            var fields = card.SelectedFields;
            var characterSpacing = card.ApplyCharacterSpacing ? card.SelectedCharacterSpacing : _host.Workspace.Settings.Appearance.CharacterSpacing;
            var style = new ReadingMatchStyle(new(chosen.Family, chosen.AssetId, size, weight), lineHeight, characterSpacing);
            _before = _host.Workspace.ReadingMatchStyle;
            _committing = true;
            using (_host.PreserveFontMatchLayout())
            {
                if (!await _host.Workspace.ApplyMatchedStyleAsync(style, fields, token)) throw new IOException("匹配应用或保存失败，原样式已恢复。");
            }
            _applied = _host.Workspace.ReadingMatchStyle;
            _appliedFields = fields;
            _intent = NewIntent();
            token.ThrowIfCancellationRequested();
            if (downloaded) card.UpdateCandidateSize(chosen, size);
            _lastDpi = dpi;
            card.SetSize(size);
            card.ShowPreview(sample, group, family, size, dpi, weight);
            var applied = fields == ReadingMatchFields.CharacterSpacing ? "已应用字距，其他阅读样式不变。"
                : fields == ReadingMatchFields.LineHeight ? "已应用行距，字体、字号和段距保持原值。"
                : fields == ReadingMatchFields.Weight ? "已应用字体粗细，字体、字号和行距保持原值。"
                : !card.ApplyFont ? "已应用所选样式，正文仍使用原字体。"
                : card.SelectedIsReported ? $"已应用来源应用报告的字体：{chosen.Name}。"
                : $"已应用替代字体：{chosen.Name}，原字体尚未确认。";
            card.ShowApplied(applied + (card.ApplyLineHeight && fields != ReadingMatchFields.LineHeight ? " 行距已一并应用。" : string.Empty)
                + (card.ApplyCharacterSpacing && fields != ReadingMatchFields.CharacterSpacing ? " 字距已一并应用。" : string.Empty)
                + (card.ApplyWeight && fields != ReadingMatchFields.Weight ? " 粗细已一并应用。" : string.Empty)
                + (card.ApplyFont && coverage.Summary.Length > 0 ? "\n" + coverage.Summary : string.Empty)
                + "\n当前章节立即更新，后续章节按需使用。可撤销。");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (ReferenceEquals(_card, card))
            {
                card.FinishDownloading();
                RefreshChoice();
                var message = e is OperationCanceledException ? "字体下载超时，请稍后重试。"
                    : e is System.Net.Http.HttpRequestException ? "字体下载失败，请检查网络后重试。" : e.Message;
                card.SetFeedback(message + " 可选择其他字体、仅应用字号，或关闭卡片取消。");
            }
        }
        finally { _committing = false; }
    }

    private async Task UndoAsync()
    {
        if (_before is null || _applied is null || _host.Workspace.ReadingMatchStyle != _applied || _session is null) return;
        _committing = true;
        try
        {
            using (_host.PreserveFontMatchLayout())
                if (await _host.Workspace.ApplyMatchedStyleAsync(_before, _appliedFields, _session.Token))
                {
                    _applied = null;
                    _intent = NewIntent();
                    RefreshChoice();
                    _card?.ShowApplied("已撤销本次修改的样式，其他设置保持原值。", false);
                }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _card?.SetReady("撤销未完成：" + e.Message, false, false); }
        finally { _committing = false; }
    }

    private async Task ReselectAsync()
    {
        if (_session is null) return;
        var token = _session.Token;
        var point = Forms.Cursor.Position;
        _analysis?.Cancel();
        _sampling = true;
        try
        {
            _host.HideForFontMatching();
            if (_card is { } oldCard) await oldCard.HideForCaptureAsync(token);
            var bounds = Forms.Screen.FromPoint(point).Bounds;
            Int32Rect? selectedRegion;
            _host.PrepareForFontSampling();
            // The reader remains hidden for the whole matching session and after cancellation.
            // This lease still ensures a clean frame, but never restores the reading window.
            using (var visibility = _input is null ? await FontCaptureVisibility.PrepareAsync(_host, bounds,
                () => false, token) : null)
            {
                var sample = _input is { } input ? await input.Capture(bounds, point, token)
                    : await visibility!.CaptureAfterRepaintAsync(() => FontSample.Capture(bounds, point), token);
                token.ThrowIfCancellationRequested();
                if (_input is { } selectedInput) selectedRegion = selectedInput.SelectRegion(sample, GetScaleAt(point));
                else
                {
                    var selector = new FontRegionWindow(sample, GetScaleAt(point));
                    _selector = selector;
                    try { selectedRegion = selector.ShowDialog() == true ? selector.SelectedRegion : null; }
                    finally { _selector = null; }
                }
                token.ThrowIfCancellationRequested();
                if (selectedRegion is { } region)
                {
                    _sample = sample.Crop(region); _hint = null; _reportedGroup = null;
                    _hint = _input is { } attributes ? await attributes.ReadFont(_sample.Pointer, token)
                        : await NativeFontSampler.ReadAsync(_sample.Pointer, token);
                }
            }
            token.ThrowIfCancellationRequested();
            if (selectedRegion is not null)
            {
                _card?.SetGroups([], null);
                _card?.SetBusy("正在分析所选文字…");
                _card?.ShowAfterCapture();
                if (_card is { } shown) PositionCard(shown, point);
                await RecognizeAsync(token);
            }
            else if (_sample is null) Cancel();
            else _card?.ShowAfterCapture();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _card?.ShowAfterCapture(); _card?.SetReady(e.Message, false, false); }
        finally { _sampling = false; }
    }

    // An explicit matching request is allowed while the reader stays boss-hidden.
    // A later Boss shortcut still cancels the session through CancelForBoss.
    private FontMatchIntent NewIntent() => new(_host.Workspace.CurrentBook?.Id, _host.Workspace.ReadingFontStyle,
        _host.Workspace.Settings.Appearance.LineHeight, _host.Modes?.IsBossHidden == true, _host.Workspace.Settings.Appearance.CharacterSpacing);
    private bool IsIntentValid() => _intent?.CanApply(_host.Workspace.CurrentBook?.Id, _host.Workspace.ReadingFontStyle,
        _host.Modes?.IsBossHidden == true, _host.Workspace.Settings.Appearance.LineHeight, _host.Workspace.Settings.Appearance.CharacterSpacing) == true;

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
        if (_disposed || _session?.IsCancellationRequested != false) return;
        if (_card is null) ShowCard(point);
        _card?.SetReady("取样未完成：" + message + " 可重选局部正文。", false, false);
    }

    public void CancelForBoss() => Cancel();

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
