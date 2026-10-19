using System.Globalization;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yreader.Core.Services;

namespace Yreader.App.Fonts;

public sealed record FontChoice(ReaderFont Font, bool Reported, bool Candidate)
{
    public bool Model { get; init; }
    public override string ToString()
    {
        var origin = Reported ? " · 来源应用" : Model ? " · 模型推荐" : Candidate ? " · 相近字体" : string.Empty;
        var availability = Font.Available ? string.Empty : Font.CanDownload ? " · 可下载" : " · 暂不可下载";
        return Font.Name + origin + availability;
    }
}

/// <summary>Independent non-activating card: it never expands the hidden reader or its library.</summary>
public sealed class FontMatchWindow : Window
{
    private readonly StackPanel _body = new() { Margin = new Thickness(16, 12, 16, 14) };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new(0, 8, 0, 0) };
    private readonly TextBlock _recognition = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new(0, 0, 0, 6) };
    private readonly TextBox _coverageText = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 92,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 11, BorderThickness = new(0), Background = Brushes.Transparent };
    private readonly Expander _coverage = new() { Header = "查看详情", Visibility = Visibility.Collapsed, FontSize = 11, Margin = new(0, 6, 0, 0) };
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
    private readonly ProgressBar _progress = new() { Height = 3, Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new(0, 10, 0, 0) };
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly List<FontMatchCandidate> _candidates = [];
    private bool _updating;
    private bool _busy = true;
    private bool _downloading;
    private bool _committed;
    private double _previewRatio = 1;
    private string? _modelName;
    private string? _errorDetails;
    private FontFallbackReport? _coverageReport;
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
    public bool IsDownloading => _downloading;
    public bool IsBusy => _busy;
    public double SelectedSize => double.TryParse(_size.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var size) ? size : double.NaN;
    public bool SelectedIsReported => SelectedFont is { } font && ReportedFamily is { } reported && ReaderFontCatalog.MatchesName(font.Family, reported);
    public bool SelectedIsModel => SelectedFont is { } font && CandidateFor(font)?.ModelPrediction is not null;
    public string RecognitionText => _recognition.Text;
    public string PrimaryText => _apply.Content.ToString() ?? string.Empty;
    public bool CanApply => _apply.IsEnabled && !_busy;
    public string FeedbackText => _message.Text;
    public string DetailsText => _coverageText.Text;
    public bool HasModelCandidates => _candidates.Any(candidate => candidate.ModelPrediction is not null);

    public FontMatchWindow()
    {
        Title = "匹配字体";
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
        var close = new Button { Content = "×", FontSize = 17, Padding = new(5, 0, 5, 0), Background = Brushes.Transparent, BorderThickness = new(0), HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        heading.Children.Add(new TextBlock { Text = "匹配字体", FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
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
        _body.Children.Add(new TextBlock { Text = "原图", FontSize = 10, Margin = new(0, 8, 0, 0), Opacity = .65 });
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
        checks.Children.Add(_applyFont); checks.Children.Add(_applySize);
        _body.Children.Add(checks);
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
        _message.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); ChoiceChanged?.Invoke(); };
        _size.TextChanged += (_, _) => { if (!_updating) QueuePreview(); };
        _fonts.SelectionChanged += (_, _) => { if (!_updating) { _committed = false; _errorDetails = null; RefreshDetails(); ChoiceChanged?.Invoke(); } };
        _groups.SelectionChanged += (_, _) => { if (!_updating) { _committed = false; GroupChanged?.Invoke(); } };
        _applyFont.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        _applySize.Click += (_, _) => { _committed = false; ChoiceChanged?.Invoke(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter && e.OriginalSource is not ComboBoxItem) { InvokePrimary(); e.Handled = true; }
        };
        Closed += (_, _) => _previewTimer.Stop();
        SetBusy("正在匹配字体…");
    }

    public void SetGroups(IReadOnlyList<FontTextGroup> groups, FontTextGroup? selected)
    {
        _updating = true;
        _fonts.ItemsSource = null;
        _candidates.Clear();
        ReportedFamily = null;
        _recognition.Text = string.Empty;
        _recognition.Visibility = Visibility.Collapsed;
        _errorDetails = null;
        _modelName = null;
        ShowCoverage(null);
        _groups.ItemsSource = groups;
        _groups.SelectedItem = selected;
        _groups.Visibility = groups.Count > 1 || selected is null ? Visibility.Visible : Visibility.Collapsed;
        _updating = false;
    }

    public void SetCandidates(IReadOnlyList<FontMatchCandidate> candidates, IReadOnlyList<ReaderFont> all, string? reportedFamily = null, string? modelName = null)
    {
        _updating = true;
        _committed = false;
        ReportedFamily = reportedFamily;
        _modelName = modelName;
        _errorDetails = null;
        _coverageReport = null;
        _recognition.Text = string.Empty;
        _recognition.Visibility = Visibility.Collapsed;
        _candidates.Clear(); _candidates.AddRange(candidates);
        var choices = candidates.Select(c => c.Font).Concat(all).DistinctBy(f => f.Id)
            .Select(font => new FontChoice(font, reportedFamily is not null && ReaderFontCatalog.MatchesName(font.Family, reportedFamily),
                candidates.Any(c => c.Font.Id == font.Id)) { Model = candidates.Any(c => c.Font.Id == font.Id && c.ModelPrediction is not null) }).ToArray();
        _fonts.ItemsSource = choices;
        _fonts.SelectedItem = choices.FirstOrDefault();
        if (candidates.FirstOrDefault() is { } candidate) _size.Text = candidate.Size.ToString("0.##", CultureInfo.CurrentCulture);
        _updating = false;
        _busy = false;
        _size.IsEnabled = true; _applyFont.IsEnabled = true; _applySize.IsEnabled = true;
        _fonts.IsEnabled = true;
        _groups.IsEnabled = true;
        _apply.IsEnabled = true;
        RefreshDetails();
    }

    public FontMatchCandidate? CandidateFor(ReaderFont font) => _candidates.FirstOrDefault(c => c.Font.Id == font.Id);

    public void ReplaceDownloadedFont(ReaderFont font)
    {
        _updating = true;
        var choices = _fonts.Items.Cast<FontChoice>().Select(item => item.Font.Id == font.Id ? item with { Font = font }
            : font.AssetId is not null && item.Font.AssetId == font.AssetId ? item with { Font = item.Font with { Available = true } } : item).ToArray();
        _fonts.ItemsSource = choices;
        _fonts.SelectedItem = choices.FirstOrDefault(item => item.Font.Id == font.Id);
        _updating = false;
        RefreshDetails();
    }

    public void SelectFont(ReaderFont font)
    {
        _fonts.SelectedItem = _fonts.Items.Cast<FontChoice>().FirstOrDefault(choice => choice.Font.Id == font.Id);
    }

    public void SelectSizeOnly()
    {
        _applyFont.IsChecked = false;
        _applySize.IsChecked = true;
        _committed = false;
        ChoiceChanged?.Invoke();
    }

    public void ShowCoverage(FontFallbackReport? report)
    {
        _coverageReport = report;
        RefreshDetails();
        _suggestions.Visibility = report?.MostlyChinese == true && ApplyFont ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshDetails()
    {
        var details = new List<string>();
        if (ReportedFamily is { } reported) details.Add($"来源应用报告：{reported}。实际文字可能包含备用字体。");
        if (SelectedFont is { } font)
        {
            var candidate = CandidateFor(font);
            details.Add($"当前字体：{font.Name}。");
            if (candidate?.ModelPrediction is not null)
            {
                details.Add($"推荐依据：{_modelName ?? "字体模型"}。模型推荐不代表已确认截图原字体；应用只改变阅读字体。");
                details.Add("截图原字体也可能不在模型库中，推荐结果可能有误。");
                details.Add("模型主要判断字体家族，不能确认具体字重或可变轴；应用保留阅读器原有字重和样式。");
                details.Add(candidate.VisualReview ?? "尚未完成视觉复核。");
            }
            else if (!SelectedIsReported)
                details.Add(candidate is not null ? "推荐依据：本机字形比较，作为相近替代字体使用。" : "此字体由用户手动选择，作为替代字体使用。");
            if (!font.Available) details.Add("本机未安装此字体，尚未完成视觉复核。");
            if (font.AssetId is { } asset && ReaderFontCatalog.Downloads.FirstOrDefault(item => item.Id == asset) is { } download)
                details.Add($"下载来源：{download.FontUri}\n下载字体仅供 Yreader 使用，不安装到系统。");
            else if (!font.Available) details.Add("当前没有此字体的自动下载来源。");
        }
        if (_coverageReport?.Characters.Count > 0) details.Add("缺字与备用字体：\n" + _coverageReport.Details);
        if (!string.IsNullOrWhiteSpace(_errorDetails)) details.Add(_errorDetails);
        _coverageText.Text = string.Join("\n\n", details);
        _coverage.Visibility = details.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void UpdateCandidateSize(ReaderFont font, double size)
    {
        var index = _candidates.FindIndex(candidate => candidate.Font.Id == font.Id);
        if (index >= 0) _candidates[index] = _candidates[index] with { Font = font, Size = size };
    }

    public void UpdateCandidate(FontMatchCandidate candidate)
    {
        var index = _candidates.FindIndex(item => item.Font.Id == candidate.Font.Id);
        if (index >= 0) _candidates[index] = candidate;
        RefreshDetails();
    }

    public void ShowPreview(FontSample sample, FontTextGroup group, FontFamily? family, double size, double readerDpi)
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
            _preview.Text = string.Empty;
            _preview.FontFamily = new FontFamily("Microsoft YaHei UI");
            _preview.FontSize = 11;
        }
        else
        {
            _preview.Text = group.Text;
            _preview.FontFamily = FontFallback.ForReading(family);
            _preview.FontSize = FontMatchPolicy.IsSupportedSize(size) ? size * _previewRatio : 16;
        }
    }

    public void SetSize(double size)
    {
        _updating = true;
        _size.Text = size.ToString("0.##", CultureInfo.CurrentCulture);
        _updating = false;
    }

    public void SetReady(string message, bool canApply, bool missing, string? details = null)
    {
        _busy = false;
        _fonts.IsEnabled = true; _size.IsEnabled = true; _applyFont.IsEnabled = true; _applySize.IsEnabled = true;
        SetFeedback(message, details);
        _apply.Content = !ApplyFont && ApplySize ? "仅应用字号"
            : missing && ApplyFont ? SelectedIsReported ? "下载并应用" : "下载并预览" : "应用此字体";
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
        _modelName = null;
        _errorDetails = null;
        _updating = false;
        _recognition.Text = string.Empty;
        _recognition.Visibility = Visibility.Collapsed;
        ShowCoverage(null);
        _busy = true;
        _fonts.IsEnabled = false; _size.IsEnabled = false; _applyFont.IsEnabled = false; _applySize.IsEnabled = false;
        SetFeedback(message);
        _apply.IsEnabled = false;
    }

    public void SetFeedback(string message, string? details = null)
    {
        _message.Text = message;
        _message.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
        _errorDetails = details;
        RefreshDetails();
    }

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
        _message.Visibility = Visibility.Visible;
        _message.Text = (fraction < 0 ? "正在下载字体…" : $"正在下载字体… {fraction:P0}") + "\n关闭卡片可取消下载。";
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
        SetFeedback(message);
        _undo.Visibility = canUndo ? Visibility.Visible : Visibility.Collapsed;
    }

    public void InvokePrimary()
    {
        if (_apply.IsEnabled && !_busy) ApplyRequested?.Invoke();
    }

    private void QueuePreview() { _committed = false; _previewTimer.Stop(); _previewTimer.Start(); }
    private void Nudge(double amount) => _size.Text = Math.Clamp((double.IsFinite(SelectedSize) ? SelectedSize : 18) + amount,
        FontMatchPolicy.MinimumSize, FontMatchPolicy.MaximumSize).ToString("0.##", CultureInfo.CurrentCulture);
}
