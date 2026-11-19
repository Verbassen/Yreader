using System.Globalization;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Yreader.Core.Services;

namespace Yreader.App.Fonts;

public sealed record FontChoice(ReaderFont Font, bool Reported, bool Candidate)
{
    public override string ToString() => $"{Font.Name} · {(Reported ? "来源应用报告" : Candidate ? "相近替代" : "其他可选字体")} · {Font.Availability}";
}

/// <summary>Independent non-activating card: it never expands the hidden reader or its library.</summary>
public sealed class FontMatchWindow : Window
{
    private readonly StackPanel _body = new() { Margin = new Thickness(16, 12, 16, 14) };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new(0, 8, 0, 0) };
    private readonly TextBlock _recognition = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new(0, 0, 0, 6) };
    private readonly TextBox _coverageText = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 92,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 11, BorderThickness = new(0), Background = Brushes.Transparent };
    private readonly Expander _coverage = new() { Header = "查看备用字体与具体缺字", Visibility = Visibility.Collapsed, FontSize = 11, Margin = new(0, 6, 0, 0) };
    private readonly WrapPanel _suggestions = new() { Visibility = Visibility.Collapsed, Margin = new(0, 6, 0, 0) };
    private readonly ComboBox _groups = new() { MinHeight = 28, MaxDropDownHeight = 170, Margin = new(0, 6, 0, 0) };
    private readonly ComboBox _fonts = new() { MinHeight = 30, MaxDropDownHeight = 230 };
    private readonly TextBox _size = new() { Width = 56, TextAlignment = TextAlignment.Center, Padding = new(3), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _preview = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 5, 0, 2) };
    private readonly Image _source = new() { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _sourceClip = new() { ClipToBounds = true, MaxHeight = 62, Margin = new(0, 3, 0, 3) };
    private readonly Button _apply = new() { Content = "应用", MinWidth = 68, Padding = new(12, 6, 12, 6) };
    private readonly Button _reselect = new() { Content = "重选", Padding = new(8, 6, 8, 6), Margin = new(7, 0, 0, 0) };
    private readonly Button _undo = new() { Content = "撤销", Padding = new(8, 6, 8, 6), Margin = new(7, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly CheckBox _applyFont = new() { Content = "字体", IsChecked = true, Margin = new(0, 8, 16, 0) };
    private readonly CheckBox _applySize = new() { Content = "字号", IsChecked = true, Margin = new(0, 8, 0, 0) };
    private readonly CheckBox _applyLineHeight = new() { Content = "行距", IsChecked = false, IsEnabled = false, Margin = new(16, 8, 0, 0) };
    private readonly CheckBox _applyWeight = new() { Content = "粗细", IsChecked = false, Margin = new(16, 8, 0, 0) };
    private readonly ComboBox _weight = new() { MinWidth = 128, SelectedValuePath = "Tag" };
    private readonly TextBox _lineHeight = new() { Width = 56, TextAlignment = TextAlignment.Center, Padding = new(3), VerticalContentAlignment = VerticalAlignment.Center, IsEnabled = false };
    private readonly Button _spacingMinus = new() { Content = "−", Padding = new(8, 2, 8, 2), IsEnabled = false };
    private readonly Button _spacingPlus = new() { Content = "+", Padding = new(8, 2, 8, 2), IsEnabled = false };
    private readonly TextBlock _spacingMessage = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new(0, 7, 0, 0) };
    private readonly Image _spacingSource = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly FlowDocumentScrollViewer _spacingPreview = new() { Height = 125, IsToolBarVisible = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Expander _spacingComparison = new() { Header = "查看四行行距对照", Margin = new(0, 6, 0, 0), FontSize = 11, Visibility = Visibility.Collapsed };
    private LineSpacingEstimate? _spacingEstimate;
    private string? _spacingScaleKey;
    private bool _spacingAvailable;
    private readonly ProgressBar _progress = new() { Height = 3, Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new(0, 10, 0, 0) };
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly List<FontMatchCandidate> _candidates = [];
    private readonly FontEscapeShortcut _escapeShortcut;
    private Point? _captureOrigin;
    internal bool IsParkedForCapture => _captureOrigin is not null;
    private bool _updating;
    private bool _busy = true;
    private bool _downloading;
    private bool _committed;
    private double _previewRatio = 1;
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
    public ReaderFont? SelectedFont => (_fonts.SelectedItem as FontChoice)?.Font;
    public FontTextGroup? SelectedGroup => _groups.SelectedItem as FontTextGroup;
    public bool ApplyFont => _applyFont.IsChecked == true;
    public bool ApplySize => _applySize.IsChecked == true;
    public bool ApplyLineHeight => _applyLineHeight.IsChecked == true;
    public bool ApplyWeight => _applyWeight.IsChecked == true;
    public int SelectedWeight => _weight.SelectedValue is int weight ? weight : 400;
    public bool CanMatchLineSpacing => _spacingAvailable;
    public double SelectedLineHeight => double.TryParse(_lineHeight.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ? value : double.NaN;
    public ReadingMatchFields SelectedFields => (ApplyFont ? ReadingMatchFields.Font : 0) | (ApplySize ? ReadingMatchFields.Size : 0)
        | (ApplyLineHeight ? ReadingMatchFields.LineHeight : 0) | (ApplyWeight ? ReadingMatchFields.Weight : 0);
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
        _escapeShortcut = new FontEscapeShortcut(this, Close);
        Title = "匹配字体与行距";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        AllowsTransparency = true;
        var panel = new Border { CornerRadius = new(8), BorderThickness = new(1), Padding = new(0), Child = _body };
        panel.SetResourceReference(Border.BackgroundProperty, "InputBrush");
        panel.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        Content = panel;
        var heading = new DockPanel { Name = "FontMatchDragHandle", Margin = new(0, 0, 0, 10), Background = Brushes.Transparent,
            Cursor = Cursors.Arrow, ToolTip = "拖动可移动此卡片" };
        var close = new Button { Content = "×", ToolTip = "关闭（Esc）", FontSize = 17, Padding = new(5, 0, 5, 0), Background = Brushes.Transparent, BorderThickness = new(0), HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        heading.Children.Add(new TextBlock { Text = "匹配字体与行距", FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        heading.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left) return;
            HasUserPosition = true;
            e.Handled = true;
            try { DragMove(); }
            catch (InvalidOperationException) { /* The button may be released before the native move loop starts. */ }
            finally { DragCompleted?.Invoke(); }
        };
        close.Cursor = Cursors.Arrow;
        _body.Children.Add(heading);
        _groups.Visibility = Visibility.Collapsed;
        _body.Children.Add(_groups);
        _body.Children.Add(_recognition);
        _body.Children.Add(_fonts);
        _sourceClip.Child = _source;
        _body.Children.Add(new TextBlock { Text = "原图 · 局部原始像素", FontSize = 10, Margin = new(0, 8, 0, 0), Opacity = .65 });
        _body.Children.Add(_sourceClip);
        _body.Children.Add(_preview);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 7, 0, 0) };
        controls.Children.Add(new TextBlock { Text = "阅读字号", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 13, 0) });
        var minus = new Button { Content = "−", Padding = new(8, 2, 8, 2) };
        var plus = new Button { Content = "+", Padding = new(8, 2, 8, 2) };
        minus.Click += (_, _) => Nudge(-.5);
        plus.Click += (_, _) => Nudge(.5);
        controls.Children.Add(minus); controls.Children.Add(_size); controls.Children.Add(plus);
        _body.Children.Add(controls);
        var checks = new StackPanel { Orientation = Orientation.Horizontal };
        checks.Children.Add(_applyFont); checks.Children.Add(_applySize); checks.Children.Add(_applyLineHeight); checks.Children.Add(_applyWeight);
        _body.Children.Add(checks);
        var weightControls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 7, 0, 0) };
        weightControls.Children.Add(new TextBlock { Text = "粗细（手动对照）", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 13, 0) });
        string[] weightNames = ["极细", "特细", "细", "常规", "中等", "半粗", "粗", "特粗", "极粗"];
        for (var index = 0; index < weightNames.Length; index++)
            _weight.Items.Add(new ComboBoxItem { Content = $"{(index + 1) * 100} · {weightNames[index]}", Tag = (index + 1) * 100 });
        _weight.SelectedValue = 400;
        weightControls.Children.Add(_weight);
        _body.Children.Add(weightControls);
        var spacingControls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 7, 0, 0) };
        spacingControls.Children.Add(new TextBlock { Text = "行高倍数（0.5–3）", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 13, 0) });
        _spacingMinus.Click += (_, _) => NudgeSpacing(-.05);
        _spacingPlus.Click += (_, _) => NudgeSpacing(.05);
        spacingControls.Children.Add(_spacingMinus); spacingControls.Children.Add(_lineHeight); spacingControls.Children.Add(_spacingPlus);
        _body.Children.Add(spacingControls);
        _body.Children.Add(_spacingMessage);
        var comparisons = new StackPanel();
        comparisons.Children.Add(new TextBlock { Text = "目标原图（可滚动）", Margin = new(0, 4, 0, 4) });
        comparisons.Children.Add(new ScrollViewer { Content = _spacingSource, Height = 125, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
        comparisons.Children.Add(new TextBlock { Text = "阅读效果（段距保持原值）", Margin = new(0, 6, 0, 4) });
        comparisons.Children.Add(_spacingPreview);
        _spacingComparison.Content = comparisons;
        _body.Children.Add(_spacingComparison);
        _body.Children.Add(_progress);
        _body.Children.Add(_message);
        _coverage.Content = _coverageText;
        _coverageText.SetResourceReference(ForegroundProperty, "TextSecondaryBrush");
        _body.Children.Add(_coverage);
        var recommend = new Button { Content = "改用推荐中文字体", Padding = new(6, 4, 6, 4), Margin = new(0, 0, 6, 0) };
        recommend.Click += (_, _) => RecommendRequested?.Invoke();
        var onlySize = new Button { Content = "仅应用字号", Padding = new(6, 4, 6, 4) };
        onlySize.Click += (_, _) => SelectSizeOnly();
        _suggestions.Children.Add(recommend); _suggestions.Children.Add(onlySize);
        _body.Children.Add(_suggestions);
        var buttons = new WrapPanel { Margin = new(0, 12, 0, 0) };
        _apply.SetResourceReference(BackgroundProperty, "Steel600Brush");
        _apply.Foreground = Brushes.White;
        _apply.Click += (_, _) => InvokePrimary();
        _reselect.Click += (_, _) => ReselectRequested?.Invoke();
        _undo.Click += (_, _) => UndoRequested?.Invoke();
        buttons.Children.Add(_apply); buttons.Children.Add(_reselect); buttons.Children.Add(_undo);
        _body.Children.Add(buttons);
        _body.Children.Add(new TextBlock { Text = "Esc 关闭", FontSize = 10, Opacity = .65, Margin = new(0, 7, 0, 0) });
        _message.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); ChoiceChanged?.Invoke(); };
        _size.TextChanged += (_, _) => { if (!_updating) QueuePreview(); };
        _lineHeight.TextChanged += (_, _) => { if (!_updating) { _applyLineHeight.IsChecked = true; QueuePreview(); } };
        _weight.SelectionChanged += (_, _) => { if (!_updating) { _applyWeight.IsChecked = true; QueuePreview(); } };
        _fonts.SelectionChanged += (_, _) => { if (!_updating) { _committed = false; ChoiceChanged?.Invoke(); } };
        _groups.SelectionChanged += (_, _) => { if (!_updating) { _committed = false; GroupChanged?.Invoke(); } };
        _applyFont.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        _applySize.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        _applyLineHeight.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        _applyWeight.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { e.Handled = true; Close(); }
            else if (key == Key.Enter && e.OriginalSource is not ComboBoxItem) { InvokePrimary(); e.Handled = true; }
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) _previewTimer.Stop(); };
        Closing += (_, _) => ParkOutsideCaptureArea();
        Closed += (_, _) => { _escapeShortcut.Dispose(); _previewTimer.Stop(); _spacingPreview.Document = null; };
        SetBusy("正在分析鼠标附近的文字…");
    }

    public async Task HideForCaptureAsync(CancellationToken token)
    {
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
        _fonts.ItemsSource = null;
        _candidates.Clear();
        ReportedFamily = null;
        _recognition.Text = string.Empty;
        ShowCoverage(null);
        _groups.ItemsSource = groups;
        _groups.SelectedItem = selected;
        _groups.Visibility = groups.Count > 1 || selected is null ? Visibility.Visible : Visibility.Collapsed;
        _updating = false;
    }

    public void SetCandidates(IReadOnlyList<FontMatchCandidate> candidates, IReadOnlyList<ReaderFont> all, string? reportedFamily = null)
    {
        _updating = true;
        _committed = false;
        ReportedFamily = reportedFamily;
        _recognition.Text = reportedFamily is null ? "原字体未识别 · 以下提供相近替代字体"
            : $"来源应用报告：{reportedFamily} · 实际字形可能包含备用字体";
        _candidates.Clear(); _candidates.AddRange(candidates);
        var choices = candidates.Select(c => c.Font).Concat(all).DistinctBy(f => f.Id)
            .Select(font => new FontChoice(font, reportedFamily is not null && ReaderFontCatalog.MatchesName(font.Family, reportedFamily),
                candidates.Any(c => c.Font.Id == font.Id))).ToArray();
        _fonts.ItemsSource = choices;
        _fonts.SelectedItem = choices.FirstOrDefault();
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
        var choices = _fonts.Items.Cast<FontChoice>().Select(item => item.Font.Id == font.Id ? item with { Font = font } : item).ToArray();
        _fonts.ItemsSource = choices;
        _fonts.SelectedItem = choices.FirstOrDefault(item => item.Font.Id == font.Id);
        _updating = false;
    }

    public void SelectFont(ReaderFont font)
    {
        _fonts.SelectedItem = _fonts.Items.Cast<FontChoice>().FirstOrDefault(choice => choice.Font.Id == font.Id);
    }

    public void SelectSizeOnly()
    {
        _applyFont.IsChecked = false;
        _applySize.IsChecked = true;
        _applyLineHeight.IsChecked = false;
        _applyWeight.IsChecked = false;
        _committed = false;
        ChoiceChanged?.Invoke();
    }

    public void SelectSpacingOnly()
    {
        _applyFont.IsChecked = false;
        _applySize.IsChecked = false;
        _applyLineHeight.IsChecked = true;
        _applyWeight.IsChecked = false;
        _committed = false;
        ChoiceChanged?.Invoke();
    }

    public void SetApplicationFields(ReadingMatchFields fields)
    {
        _applyFont.IsChecked = (fields & ReadingMatchFields.Font) != 0;
        _applySize.IsChecked = (fields & ReadingMatchFields.Size) != 0;
        _applyLineHeight.IsChecked = (fields & ReadingMatchFields.LineHeight) != 0;
        _applyWeight.IsChecked = (fields & ReadingMatchFields.Weight) != 0;
        _committed = false;
        ChoiceChanged?.Invoke();
    }

    public void SetSpacingEstimate(LineSpacingEstimate? estimate)
    {
        _spacingEstimate = estimate;
        _spacingScaleKey = null;
        _spacingAvailable = estimate?.IsReliable == true;
        _applyLineHeight.IsEnabled = !_busy;
        _lineHeight.IsEnabled = !_busy;
        if (!_spacingAvailable) _applyLineHeight.IsChecked = false;
        _spacingMessage.Text = estimate?.Reason ?? "自动行距待测量，可手动输入倍数。";
        _spacingComparison.Header = _spacingAvailable ? "查看四行行距对照" : "查看手动行高预览";
        _spacingComparison.Visibility = Visibility.Visible;
        _spacingPreview.Document = null;
    }

    public LineSpacingLayoutResult RefreshSpacingPreview(FontSample sample, FontFamily? family, double size, double dpi, double existingMultiplier, int weight = 400)
    {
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
        if (family is null || !LineSpacingPolicy.IsSupported(multiplier) || !FontMatchPolicy.IsSupportedSize(size))
        {
            _spacingPreview.Document = null;
            _spacingMessage.Text = "行高倍数需在 0.5–3 之间，并使用可预览的字体。";
            return new(false, 0, _spacingMessage.Text);
        }
        var texts = estimate is null ? Enumerable.Repeat(SelectedGroup?.Text ?? "正文预览", 4).ToArray()
            : estimate.Lines.Take(6).Select(line => line.Text).ToArray();
        var result = LineSpacingLayout.Evaluate(family, size, multiplier, dpi, texts, weight);
        var cardDpi = VisualTreeHelper.GetDpi(this).DpiScaleY;
        var sourceBounds = estimate?.Bounds ?? SelectedGroup?.Bounds ?? new Int32Rect(0, 0, sample.Width, sample.Height);
        _spacingSource.Source = new CroppedBitmap(sample.Image, sourceBounds);
        _spacingSource.Width = sourceBounds.Width / cardDpi;
        _spacingSource.Height = sourceBounds.Height / cardDpi;
        var preview = LineSpacingLayout.CreateDocument(family, size * dpi / cardDpi, multiplier, texts, weight);
        preview.Foreground = Foreground;
        _spacingPreview.Document = preview;
        _spacingMessage.Text = (estimate is null ? "自动测量不可用，可手动调整。预览重复所选文字，不代表目标原有行距。\n"
            : $"目标 {estimate.PixelDistance:0.##} 像素 · {estimate.IntervalCount} 个有效间隔\n")
            + (ApplyLineHeight ? $"预览 {result.ActualPixels:0.##} 像素 · 只匹配段内行距" : "勾选“行距”后应用；当前保留原行距。")
            + (ApplyLineHeight && !result.IsMatch ? "\n" + result.Reason : string.Empty);
        if (multiplier < 1) _spacingMessage.Text += "\n小于 1 倍时文字可能重叠。";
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
        _previewRatio = readerDpi / cardDpi;
        _source.Source = new CroppedBitmap(sample.Image, group.Bounds);
        // CroppedBitmap has 96 DPI; explicitly set physical pixel dimensions for this monitor.
        _source.Width = group.Bounds.Width / cardDpi;
        _source.Height = group.Bounds.Height / cardDpi;
        _source.Stretch = Stretch.Fill;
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
            _preview.FontSize = FontMatchPolicy.IsSupportedSize(size) ? size * _previewRatio : 16;
            _preview.FontWeight = FontWeight.FromOpenTypeWeight(weight);
        }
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
        _fonts.IsEnabled = true; _size.IsEnabled = true; _applyFont.IsEnabled = true; _applySize.IsEnabled = true;
        _message.Text = message;
        _applyLineHeight.IsEnabled = true;
        _lineHeight.IsEnabled = true;
        _spacingMinus.IsEnabled = true; _spacingPlus.IsEnabled = true;
        _applyWeight.IsEnabled = true; _weight.IsEnabled = true;
        _apply.Content = missing && ApplyFont ? SelectedIsReported ? "下载并应用" : "下载并预览"
            : SelectedFields == ReadingMatchFields.LineHeight ? "仅应用行距"
            : SelectedFields == ReadingMatchFields.Weight ? "仅应用粗细"
            : SelectedFields == ReadingMatchFields.Size ? "仅应用字号"
            : ApplyLineHeight || ApplyWeight ? "应用所选样式"
            : SelectedIsReported ? "应用来源字体" : "应用替代字体";
        _apply.IsEnabled = canApply && !_committed;
        _reselect.IsEnabled = true;
    }

    public void SetBusy(string message)
    {
        _previewTimer.Stop();
        _updating = true;
        _fonts.ItemsSource = null;
        _candidates.Clear();
        ReportedFamily = null;
        _updating = false;
        _recognition.Text = "正在分析所选文字…";
        ShowCoverage(null);
        _busy = true;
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
                if (ReferenceEquals(child, _body.Children[0]) || ReferenceEquals(child, _message) || ReferenceEquals(child, _progress)) continue;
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
