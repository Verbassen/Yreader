using System.Globalization;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Yreader.Core.Services;

namespace Yreader.App.Fonts;

public sealed record FontChoice(ReaderFont Font, bool Reported, bool Candidate)
{
    public string DisplayName => Font.Name.Equals(Font.Family, StringComparison.OrdinalIgnoreCase) ? Font.Name : $"{Font.Name}   {Font.Family}";
    public string Description => $"{(Reported ? "来源应用报告" : Candidate ? "相近替代" : "其他可选字体")} · {Font.Availability}";
    internal static string SearchKey(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
    internal bool Matches(string key) => SearchKey(Font.Name).Contains(key, StringComparison.OrdinalIgnoreCase)
        || SearchKey(Font.Family).Contains(key, StringComparison.OrdinalIgnoreCase)
        || ReaderFontCatalog.NormalizeName(Font.Name).Contains(key, StringComparison.OrdinalIgnoreCase);
    public override string ToString() => $"{Font.Name} · {Description}";
}

/// <summary>Independent non-activating card: it never expands the hidden reader or its library.</summary>
public sealed partial class FontMatchWindow : Window
{
    private LineSpacingEstimate? _spacingEstimate;
    private string? _spacingScaleKey;
    private bool _spacingAvailable;
    private double? _sourcePitch;
    private bool _manualCharacterSpacing;
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly List<FontMatchCandidate> _candidates = [];
    private readonly FontEscapeShortcut _escapeShortcut;
    private Point? _captureOrigin;
    internal bool IsParkedForCapture => _captureOrigin is not null;
    private bool _updating;
    private bool _busy = true;
    private bool _downloading;
    private bool _committed;
    private readonly Dictionary<UIElement, Visibility> _downloadVisibility = [];
    public string? ReportedFamily { get; private set; }

    public event Action? ApplyRequested;
    public event Action? ReselectRequested;
    public event Action? UndoRequested;
    public event Action? ChoiceChanged;
    public event Action? GroupChanged;
    public event Action? DragCompleted;
    public event Action? RecommendRequested;
    public bool HasUserPosition { get; private set; }
    public ReaderFont? SelectedFont => _fonts.SelectedItem?.Font;
    public FontTextGroup? SelectedGroup => _groups.SelectedItem as FontTextGroup;
    public bool ApplyFont => _applyFont.IsChecked == true;
    public bool ApplySize => _applySize.IsChecked == true;
    public bool ApplyLineHeight => _applyLineHeight.IsChecked == true;
    public bool ApplyCharacterSpacing => _applyCharacterSpacing.IsChecked == true;
    public double SelectedCharacterSpacing => double.TryParse(_characterSpacing.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ? value : double.NaN;
    public bool ApplyWeight => _applyWeight.IsChecked == true;
    public int SelectedWeight => _weight.SelectedValue is int weight ? weight : 400;
    public bool CanMatchLineSpacing => _spacingAvailable;
    public double SelectedLineHeight => double.TryParse(_lineHeight.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ? value : double.NaN;
    public ReadingMatchFields SelectedFields => (ApplyFont ? ReadingMatchFields.Font : 0) | (ApplySize ? ReadingMatchFields.Size : 0)
        | (ApplyLineHeight ? ReadingMatchFields.LineHeight : 0) | (ApplyWeight ? ReadingMatchFields.Weight : 0)
        | (ApplyCharacterSpacing ? ReadingMatchFields.CharacterSpacing : 0);
    public string SpacingText => _spacingMessage.Text;
    public bool IsDownloading => _downloading;
    public bool IsBusy => _busy;
    public double SelectedSize => double.TryParse(_size.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var size) ? size : double.NaN;
    public bool SelectedIsReported => SelectedFont is { } font && ReportedFamily is { } reported && ReaderFontCatalog.MatchesName(font.Family, reported);
    public string RecognitionText => _recognition.Text;
    public string PrimaryText => _apply.Content.ToString() ?? string.Empty;
    public bool CanApply => _apply.IsEnabled && !_busy;
    public string FeedbackText => _message.Text;

    public FontMatchWindow()
    {
        InitializeComponent();
        _escapeShortcut = new FontEscapeShortcut(this, Escape);
        CloseCard.Click += (_, _) => Close();
        FontMatchDragHandle.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || Guides.IsMouseOver || CloseCard.IsMouseOver) return;
            HasUserPosition = true;
            e.Handled = true;
            try { DragMove(); }
            catch (InvalidOperationException) { /* Button released before the native move loop started. */ }
            finally { DragCompleted?.Invoke(); }
        };
        Minus.Click += (_, _) => Nudge(-.5);
        Plus.Click += (_, _) => Nudge(.5);
        PitchMinus.Click += (_, _) => NudgeCharacterSpacing(-.1);
        PitchPlus.Click += (_, _) => NudgeCharacterSpacing(.1);
        UseSourcePitch.Click += (_, _) =>
        {
            _manualCharacterSpacing = false;
            _applyCharacterSpacing.IsChecked = true;
            _committed = false;
            ChoiceChanged?.Invoke();
        };
        _spacingMinus.Click += (_, _) => NudgeSpacing(-.05);
        _spacingPlus.Click += (_, _) => NudgeSpacing(.05);
        Recommend.Click += (_, _) => RecommendRequested?.Invoke();
        OnlySize.Click += (_, _) => SelectSizeOnly();
        Guides.Click += (_, _) => UpdateRules();
        _spacingPreview.AddHandler(ScrollViewer.ScrollChangedEvent,
            new ScrollChangedEventHandler((_, e) => PreviewRules.RenderTransform = new TranslateTransform(0, -e.VerticalOffset)));
        string[] weightNames = ["极细", "特细", "细", "常规", "中等", "半粗", "粗", "特粗", "极粗"];
        for (var index = 0; index < weightNames.Length; index++)
            _weight.Items.Add(new ComboBoxItem { Content = $"{(index + 1) * 100} · {weightNames[index]}", Tag = (index + 1) * 100 });
        _weight.SelectedValue = 400;
        _apply.Click += (_, _) => InvokePrimary();
        _reselect.Click += (_, _) => ReselectRequested?.Invoke();
        _undo.Click += (_, _) => UndoRequested?.Invoke();
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); ChoiceChanged?.Invoke(); };
        _size.TextChanged += (_, _) => { if (!_updating) QueuePreview(); };
        _characterSpacing.TextChanged += (_, _) =>
        {
            if (_updating) return;
            _manualCharacterSpacing = true;
            _applyCharacterSpacing.IsChecked = true;
            QueuePreview();
        };
        _applyCharacterSpacing.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        _lineHeight.TextChanged += (_, _) => { if (!_updating) { _applyLineHeight.IsChecked = true; QueuePreview(); } };
        _weight.SelectionChanged += (_, _) => { if (!_updating) { _applyWeight.IsChecked = true; QueuePreview(); } };
        _fonts.SelectionChanged += () => { if (!_updating) { _committed = false; ChoiceChanged?.Invoke(); } };
        _groups.SelectionChanged += (_, _) => { if (!_updating) { _committed = false; GroupChanged?.Invoke(); } };
        _applyFont.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        _applySize.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        _applyLineHeight.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        _applyWeight.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { e.Handled = true; Escape(); }
            else if (_fonts.IsOpen) return;
            else if (key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                _fonts.Open();
            }
            else if (key == Key.Enter && !_fonts.IsKeyboardFocusWithin && !_groups.IsDropDownOpen
                && !_weight.IsDropDownOpen && e.OriginalSource is not (ComboBoxItem or ButtonBase))
            {
                InvokePrimary();
                e.Handled = true;
            }
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) _previewTimer.Stop(); };
        Closing += (_, _) => ParkOutsideCaptureArea();
        Closed += (_, _) => { _escapeShortcut.Dispose(); _previewTimer.Stop(); _spacingPreview.Document = null; };
        SetBusy("正在分析鼠标附近的文字…");
    }

    private void Escape()
    {
        if (_fonts.Dismiss()) return;
        if (_groups.IsDropDownOpen) { _groups.IsDropDownOpen = false; return; }
        if (_weight.IsDropDownOpen) { _weight.IsDropDownOpen = false; return; }
        Close();
    }

    internal void FitWorkArea(double width, double height)
    {
        Width = Math.Min(956, Math.Max(320, width - 20));
        SourceView.Height = Math.Clamp(height - 465, 78, 194);
        ControlsView.MaxHeight = Math.Clamp(height - SourceView.Height - 355, 105, 285);
    }

    private void UpdateRules()
    {
        SourceRules.Visibility = PreviewRules.Visibility = Guides.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void DrawRules(Canvas canvas, IEnumerable<double> offsets)
    {
        canvas.Children.Clear();
        foreach (var offset in offsets)
        {
            var line = new System.Windows.Shapes.Line
            {
                X1 = 0, X2 = 980, Y1 = offset, Y2 = offset, StrokeThickness = 1, StrokeDashArray = new() { 3, 3 },
                Opacity = .34, SnapsToDevicePixels = true
            };
            line.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Steel500Brush");
            canvas.Children.Add(line);
        }
    }

    public async Task HideForCaptureAsync(CancellationToken token)
    {
        _fonts.Dismiss();
        _groups.IsDropDownOpen = _weight.IsDropDownOpen = false;
        _previewTimer.Stop();
        if (IsVisible)
        {
            // Some layered-window compositors retain a collapsed surface at the old position on Hide.
            // Move the intact surface beyond every monitor first, then let that move reach the frame.
            ParkOutsideCaptureArea();
            await FontCaptureVisibility.WaitForRepaintAsync(this, token);
        }
        token.ThrowIfCancellationRequested();
        Hide();
    }

    public void ShowAfterCapture()
    {
        if (_captureOrigin is { } origin)
        {
            Left = origin.X; Top = origin.Y;
            _captureOrigin = null;
        }
        Show();
    }

    private void ParkOutsideCaptureArea()
    {
        if (!IsVisible || _captureOrigin is not null) return;
        _captureOrigin = new Point(Left, Top);
        var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        var dpi = VisualTreeHelper.GetDpi(this);
        var x = bounds.Left - (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX) - 64;
        var y = bounds.Top - (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY) - 64;
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, 0x0215);
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);

    public void SetGroups(IReadOnlyList<FontTextGroup> groups, FontTextGroup? selected)
    {
        _updating = true;
        _fonts.SetChoices([]);
        _candidates.Clear();
        ReportedFamily = null;
        _recognition.Text = string.Empty;
        ShowCoverage(null);
        _groups.ItemsSource = groups;
        _groups.SelectedItem = selected;
        _groups.Visibility = groups.Count > 1 || (groups.Count > 0 && selected is null) ? Visibility.Visible : Visibility.Collapsed;
        _updating = false;
    }

    public void SetCandidates(IReadOnlyList<FontMatchCandidate> candidates, IReadOnlyList<ReaderFont> all, string? reportedFamily = null)
    {
        _updating = true;
        _committed = false;
        ReportedFamily = reportedFamily;
        _recognition.Text = reportedFamily is null ? "原字体未识别 · 以下提供相近替代字体"
            : $"来源应用报告：{reportedFamily} · 实际字形可能包含备用字体";
        _recognition.Visibility = reportedFamily is null ? Visibility.Collapsed : Visibility.Visible;
        FontHint.ToolTip = _recognition.Text;
        _candidates.Clear(); _candidates.AddRange(candidates);
        var choices = candidates.Select(c => c.Font).Concat(all).DistinctBy(f => f.Id)
            .Select(font => new FontChoice(font, reportedFamily is not null && ReaderFontCatalog.MatchesName(font.Family, reportedFamily),
                candidates.Any(c => c.Font.Id == font.Id))).ToArray();
        _fonts.SetChoices(choices);
        if (candidates.FirstOrDefault() is { } candidate) _size.Text = candidate.Size.ToString("0.##", CultureInfo.CurrentCulture);
        _updating = false;
        _busy = false;
        _size.IsEnabled = true; _applyFont.IsEnabled = true; _applySize.IsEnabled = true;
        _fonts.IsEnabled = true;
        _groups.IsEnabled = true;
        _apply.IsEnabled = true;
    }

    public FontMatchCandidate? CandidateFor(ReaderFont font) => _candidates.FirstOrDefault(c => c.Font.Id == font.Id);

    public void ReplaceDownloadedFont(ReaderFont font)
    {
        _updating = true;
        var choices = _fonts.Choices.Select(item => item.Font.Id == font.Id ? item with { Font = font } : item).ToArray();
        _fonts.SetChoices(choices, font.Id);
        _updating = false;
    }

    public void SelectFont(ReaderFont font)
    {
        _fonts.SelectedItem = _fonts.Choices.FirstOrDefault(choice => choice.Font.Id == font.Id);
    }

    public void SelectSizeOnly()
    {
        _applyFont.IsChecked = false;
        _applySize.IsChecked = true;
        _applyLineHeight.IsChecked = false;
        _applyWeight.IsChecked = false;
        _applyCharacterSpacing.IsChecked = false;
        _committed = false;
        ChoiceChanged?.Invoke();
    }

    public void SelectSpacingOnly()
    {
        _applyFont.IsChecked = false;
        _applySize.IsChecked = false;
        _applyLineHeight.IsChecked = true;
        _applyWeight.IsChecked = false;
        _applyCharacterSpacing.IsChecked = false;
        _committed = false;
        ChoiceChanged?.Invoke();
    }

    public void SetApplicationFields(ReadingMatchFields fields)
    {
        _applyFont.IsChecked = (fields & ReadingMatchFields.Font) != 0;
        _applySize.IsChecked = (fields & ReadingMatchFields.Size) != 0;
        _applyLineHeight.IsChecked = (fields & ReadingMatchFields.LineHeight) != 0;
        _applyCharacterSpacing.IsChecked = (fields & ReadingMatchFields.CharacterSpacing) != 0;
        _applyWeight.IsChecked = (fields & ReadingMatchFields.Weight) != 0;
        _committed = false;
        ChoiceChanged?.Invoke();
    }

    public void SetCharacterPitch(double? pixels)
    {
        _sourcePitch = pixels is > 0 && double.IsFinite(pixels.Value) ? pixels : null;
        _manualCharacterSpacing = false;
        _applyCharacterSpacing.IsChecked = false;
    }

    private void NudgeCharacterSpacing(double delta)
    {
        var current = double.IsFinite(SelectedCharacterSpacing) ? SelectedCharacterSpacing : 0;
        _characterSpacing.Text = Math.Clamp(current + delta, CharacterSpacingPolicy.Minimum, CharacterSpacingPolicy.Maximum)
            .ToString("0.##", CultureInfo.CurrentCulture);
    }

    private void RefreshCharacterSpacing(double size, double dpi, double existingSpacing)
    {
        var matched = CharacterSpacingPolicy.TryMatch(_sourcePitch ?? double.NaN, size, dpi, out var proposed);
        UseSourcePitch.Content = matched ? "按原图" : "手动";
        UseSourcePitch.IsEnabled = matched && !_busy;
        UseSourcePitch.ToolTip = matched ? "按原图的字中心距和当前字号计算，并勾选字距。"
            : _sourcePitch is null ? "请框选至少四个连续汉字，也可以手动调节。" : "超出可调范围。请先调整字号。";
        if (_manualCharacterSpacing) return;
        _updating = true;
        // If the requested gap goes out of range after changing font size, let validation
        // stop Apply instead of silently substituting the current reader value.
        var showEstimate = matched || (ApplyCharacterSpacing && double.IsFinite(proposed));
        _characterSpacing.Text = (showEstimate ? proposed : existingSpacing).ToString("0.##", CultureInfo.CurrentCulture);
        _updating = false;
    }

    public void SetSpacingEstimate(LineSpacingEstimate? estimate)
    {
        _spacingEstimate = estimate;
        _spacingScaleKey = null;
        _spacingAvailable = estimate?.IsReliable == true;
        _applyLineHeight.IsEnabled = !_busy;
        _lineHeight.IsEnabled = !_busy;
        if (!_spacingAvailable) _applyLineHeight.IsChecked = false;
        _spacingMessage.Visibility = Visibility.Visible;
        _spacingMessage.Text = estimate?.Reason ?? "自动行距待测量，可手动输入倍数。";
        _spacingComparison.Header = _spacingAvailable ? "查看四行行距对照" : "查看手动行高预览";
        PreviewTitle.Text = _spacingAvailable ? "阅读预览" : "手动预览 · 重复样本";
        _spacingPreview.Document = null;
    }

    public LineSpacingLayoutResult RefreshSpacingPreview(FontSample sample, FontFamily? family, double size, double dpi, double existingMultiplier,
        int weight = 400, double existingSpacing = 0)
    {
        RefreshCharacterSpacing(size, dpi, existingSpacing);
        var spacing = ApplyCharacterSpacing ? SelectedCharacterSpacing : existingSpacing;
        var estimate = _spacingEstimate is { IsReliable: true } ? _spacingEstimate : null;
        var key = estimate is null ? "manual" : $"{estimate.PixelDistance:R}|{size:R}|{dpi:R}";
        if (_spacingScaleKey != key)
        {
            var proposed = existingMultiplier;
            if (estimate is not null) LineSpacingPolicy.TryGetMultiplier(estimate.PixelDistance, size, dpi, out proposed);
            _updating = true;
            _lineHeight.Text = double.IsFinite(proposed) ? proposed.ToString("0.######", CultureInfo.CurrentCulture) : string.Empty;
            _updating = false;
            _spacingScaleKey = key;
        }
        _applyLineHeight.IsEnabled = !_busy;
        _lineHeight.IsEnabled = !_busy;
        var multiplier = ApplyLineHeight ? SelectedLineHeight : existingMultiplier;
        var cardDpi = VisualTreeHelper.GetDpi(this).DpiScaleY;
        SourceMetric.Text = (_sourcePitch is { } pitchPx ? $"字中心距 {pitchPx:0.##} px    " : "")
            + (estimate is null ? "行距未测得" : $"行距 {estimate.PixelDistance:0.##} px");
        PreviewMetric.Text = string.Empty;
        SourceRules.Children.Clear();
        PreviewRules.Children.Clear();
        _preview.Visibility = Visibility.Visible;
        _spacingMessage.Visibility = Visibility.Visible;
        if (estimate is not null)
            DrawRules(SourceRules, estimate.Lines.Take(6).Select(row =>
                14 + (row.Bounds.Y + row.Bounds.Height - estimate.Bounds.Y) / cardDpi));

        if (!CharacterSpacingPolicy.IsSupported(spacing))
        {
            _spacingPreview.Document = null;
            _spacingMessage.Text = "额外字距请填 −2 到 12 之间的数字。";
            return new(false, 0, _spacingMessage.Text);
        }
        if (family is null || !LineSpacingPolicy.IsSupported(multiplier) || !FontMatchPolicy.IsSupportedSize(size))
        {
            _spacingPreview.Document = null;
            _spacingMessage.Text = family is null ? "选择本机字体或下载后可预览行距。" : "请检查字号及行高倍数（0.5–3）。";
            return new(false, 0, _spacingMessage.Text);
        }
        var texts = estimate is null ? Enumerable.Repeat(SelectedGroup?.Text ?? "正文预览", 4).ToArray()
            : estimate.Lines.Take(6).Select(line => line.Text).ToArray();
        var result = LineSpacingLayout.Evaluate(family, size, multiplier, dpi, texts, weight, spacing);
        var fontSize = size * dpi / cardDpi;
        var pitch = result.ActualPixels / cardDpi;
        var previewSpacing = spacing * dpi / cardDpi;
        var preview = LineSpacingLayout.CreateDocument(family, fontSize, multiplier, texts, weight, previewSpacing);
        // Leave a quarter em for overhang without adding an unnecessary scrollbar.
        preview.ColumnWidth = preview.PageWidth = Math.Max(1, preview.PageWidth - 3.75 * (fontSize + previewSpacing));
        var inkHeight = (estimate?.Lines[0].Bounds.Height ?? SelectedGroup?.Bounds.Height ?? 0) / cardDpi;
        var inkCenter = result.FirstInkCenter is { } center ? center * dpi / cardDpi : pitch / 2;
        var inset = Math.Max(0, 10 + inkHeight / 2 - inkCenter);
        preview.PagePadding = new(0, inset, 0, 4);
        preview.Foreground = CharacterSpacingLayout.Configure(_spacingPreview, Foreground, fontSize, previewSpacing);
        _preview.Visibility = Visibility.Collapsed;
        _spacingPreview.Document = preview;
        PreviewMetric.Text = (_sourcePitch is not null || ApplyCharacterSpacing ? $"字中心距 {(size + spacing) * dpi:0.##} px    " : "")
            + $"行距 {result.ActualPixels:0.##} px";
        DrawRules(PreviewRules, Enumerable.Range(0, texts.Length).Select(i =>
            4 + inset + inkCenter + inkHeight / 2 + pitch * i));
        _spacingMessage.Text = estimate is null
            ? "行距无法可靠测量。右侧重复所选文字，可手动调整行高。"
            : ApplyLineHeight ? "只匹配段内行距，段距不变。" : "勾选行距可对齐原图，当前保留阅读行距。";
        if (ApplyLineHeight && !result.IsMatch) _spacingMessage.Text += " " + result.Reason;
        if (multiplier < 1) _spacingMessage.Text += " 小于 1 倍时文字可能重叠。";
        _applyLineHeight.ToolTip = _spacingMessage.Text;
        if (estimate is not null && multiplier >= 1 && result.IsMatch)
            _spacingMessage.Visibility = Visibility.Collapsed;
        return result;
    }

    public void ShowCoverage(FontFallbackReport? report)
    {
        _coverageText.Text = report?.Details ?? string.Empty;
        _coverage.Visibility = report?.Characters.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _suggestions.Visibility = report?.MostlyChinese == true && ApplyFont ? Visibility.Visible : Visibility.Collapsed;
    }

    public void UpdateCandidateSize(ReaderFont font, double size)
    {
        var index = _candidates.FindIndex(candidate => candidate.Font.Id == font.Id);
        if (index >= 0) _candidates[index] = _candidates[index] with { Font = font, Size = size };
    }

    public void ShowPreview(FontSample sample, FontTextGroup group, FontFamily? family, double size, double readerDpi, int weight = 400)
    {
        var cardDpi = VisualTreeHelper.GetDpi(this).DpiScaleY;
        ShowOriginal(sample, _spacingEstimate is { IsReliable: true } estimate ? estimate.Bounds : group.Bounds, cardDpi);
        if (family is null)
        {
            _preview.Text = SelectedFont?.CanDownload == true ? "下载后显示真实字体预览" : "本机未安装，暂无法显示此字体预览";
            _preview.FontFamily = new FontFamily("Microsoft YaHei UI");
            _preview.FontSize = 11;
        }
        else
        {
            _preview.Text = group.Text;
            _preview.FontFamily = FontFallback.ForReading(family);
            _preview.FontSize = FontMatchPolicy.IsSupportedSize(size) ? size * readerDpi / cardDpi : 16;
            _preview.FontWeight = FontWeight.FromOpenTypeWeight(weight);
        }
    }

    private void ShowOriginal(FontSample sample, Int32Rect bounds, double cardDpi)
    {
        _spacingSource.Source = new CroppedBitmap(sample.Image, bounds);
        _spacingSource.Width = bounds.Width / cardDpi;
        _spacingSource.Height = bounds.Height / cardDpi;
    }

    public void SetWeight(int weight)
    {
        _updating = true;
        weight = Math.Clamp(weight, 100, 900);
        if (!_weight.Items.Cast<ComboBoxItem>().Any(item => Equals(item.Tag, weight)))
            _weight.Items.Add(new ComboBoxItem { Content = $"{weight} · 当前粗细", Tag = weight });
        _weight.SelectedValue = weight;
        _updating = false;
    }

    public void SetSize(double size)
    {
        _updating = true;
        _size.Text = size.ToString("0.##", CultureInfo.CurrentCulture);
        _updating = false;
    }

    public void SetReady(string message, bool canApply, bool missing)
    {
        _busy = false;
        Minus.IsEnabled = Plus.IsEnabled = true;
        _fonts.IsEnabled = true; _size.IsEnabled = true; _applyFont.IsEnabled = true; _applySize.IsEnabled = true;
        _message.Text = message;
        _applyCharacterSpacing.IsEnabled = _characterSpacing.IsEnabled = PitchMinus.IsEnabled = PitchPlus.IsEnabled = true;
        _applyLineHeight.IsEnabled = true;
        _lineHeight.IsEnabled = true;
        _spacingMinus.IsEnabled = true; _spacingPlus.IsEnabled = true;
        _applyWeight.IsEnabled = true; _weight.IsEnabled = true;
        _apply.Content = missing && ApplyFont ? SelectedIsReported ? "下载并应用" : "下载并预览"
            : SelectedFields == ReadingMatchFields.CharacterSpacing ? "仅应用字距"
            : SelectedFields == ReadingMatchFields.LineHeight ? "仅应用行距"
            : SelectedFields == ReadingMatchFields.Weight ? "仅应用粗细"
            : SelectedFields == ReadingMatchFields.Size ? "仅应用字号"
            : ApplyLineHeight || ApplyWeight || ApplyCharacterSpacing ? "应用所选样式"
            : SelectedIsReported ? "应用来源字体" : "应用替代字体";
        _apply.IsEnabled = canApply && !_committed;
        _reselect.IsEnabled = true;
    }

    public void SetBusy(string message)
    {
        _previewTimer.Stop();
        _updating = true;
        _fonts.SetChoices([]);
        _candidates.Clear();
        ReportedFamily = null;
        _updating = false;
        _spacingPreview.Document = null;
        _spacingSource.Source = null;
        _preview.Text = SourceMetric.Text = PreviewMetric.Text = string.Empty;
        SourceRules.Children.Clear();
        PreviewRules.Children.Clear();
        _recognition.Visibility = Visibility.Collapsed;
        _spacingMessage.Visibility = Visibility.Collapsed;
        FontHint.ToolTip = null;
        _recognition.Text = "正在分析所选文字…";
        ShowCoverage(null);
        _busy = true;
        Minus.IsEnabled = Plus.IsEnabled = false;
        _applyCharacterSpacing.IsEnabled = _characterSpacing.IsEnabled = PitchMinus.IsEnabled = PitchPlus.IsEnabled = UseSourcePitch.IsEnabled = false;
        _applyLineHeight.IsEnabled = false; _lineHeight.IsEnabled = false;
        _spacingMinus.IsEnabled = false; _spacingPlus.IsEnabled = false;
        _applyWeight.IsEnabled = false; _weight.IsEnabled = false;
        _fonts.IsEnabled = false; _size.IsEnabled = false; _applyFont.IsEnabled = false; _applySize.IsEnabled = false;
        _message.Text = message;
        _apply.IsEnabled = false;
    }

    public void SetFeedback(string message) => _message.Text = message;

    public void SetDownloading(double fraction)
    {
        if (!_downloading)
        {
            _downloadVisibility.Clear();
            foreach (UIElement child in _body.Children)
            {
                if (ReferenceEquals(child, FontMatchDragHandle) || ReferenceEquals(child, _message) || ReferenceEquals(child, _progress)) continue;
                _downloadVisibility[child] = child.Visibility;
                child.Visibility = Visibility.Collapsed;
            }
        }
        _busy = true; _downloading = true;
        _apply.IsEnabled = false; _reselect.IsEnabled = false; _fonts.IsEnabled = false; _groups.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _progress.IsIndeterminate = fraction < 0;
        _progress.Value = Math.Clamp(fraction, 0, 1);
        _message.Text = fraction < 0 ? "正在取得字体，仅在 Yreader 使用…" : $"后台下载 {fraction:P0} · 可继续阅读，关闭卡片取消";
    }

    public void FinishDownloading()
    {
        _downloading = false; _busy = false;
        _progress.Visibility = Visibility.Collapsed;
        _fonts.IsEnabled = true; _groups.IsEnabled = true; _reselect.IsEnabled = true;
        foreach (var (child, visibility) in _downloadVisibility) child.Visibility = visibility;
        _downloadVisibility.Clear();
    }

    public void ShowApplied(string message, bool canUndo = true)
    {
        _committed = true; _busy = false;
        _apply.IsEnabled = false;
        _message.Text = message;
        _undo.Visibility = canUndo ? Visibility.Visible : Visibility.Collapsed;
    }

    public void InvokePrimary()
    {
        if (_apply.IsEnabled && !_busy) ApplyRequested?.Invoke();
    }

    private void QueuePreview() { _committed = false; _previewTimer.Stop(); _previewTimer.Start(); }
    private void Nudge(double amount) => _size.Text = Math.Clamp((double.IsFinite(SelectedSize) ? SelectedSize : 18) + amount,
        FontMatchPolicy.MinimumSize, FontMatchPolicy.MaximumSize).ToString("0.##", CultureInfo.CurrentCulture);
    private void NudgeSpacing(double amount)
    {
        if (_busy) return;
        _lineHeight.Text = Math.Clamp((double.IsFinite(SelectedLineHeight) ? SelectedLineHeight : 1.65) + amount,
            LineSpacingPolicy.MinimumMultiplier, LineSpacingPolicy.MaximumMultiplier).ToString("0.######", CultureInfo.CurrentCulture);
    }
}
