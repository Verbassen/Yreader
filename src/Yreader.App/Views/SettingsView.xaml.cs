using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using System.ComponentModel;
using System.Windows;
using Yreader.App.ViewModels;
using Yreader.App.Windows;
using Yreader.App.Fonts;

namespace Yreader.App.Views;

public partial class SettingsView : System.Windows.Controls.UserControl
{
    private readonly DispatcherTimer _applyTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private bool _isReady;
    private TextBox? _activeShortcutField;
    private string _shortcutBeforeCapture = string.Empty;
    private bool _shortcutChanged;
    private readonly Dictionary<TextBox, TextBlock> _shortcutFeedback = [];
    private WorkspaceViewModel? _observedWorkspace;
    private string? _lastCapturedField;
    private bool _loadingFonts;
    private int _fontLoadVersion;

    public SettingsView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _isReady = true;
            ObserveWorkspace();
        };
        DataContextChanged += (_, _) => ObserveWorkspace();
        Unloaded += (_, _) =>
        {
            _isReady = false;
            _applyTimer.Stop();
            if (_observedWorkspace is not null) _observedWorkspace.PropertyChanged -= WorkspaceFeedbackChanged;
            _observedWorkspace = null;
        };
        AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(SettingsValueChanged));
        AddHandler(ToggleButton.CheckedEvent, new System.Windows.RoutedEventHandler(SettingsValueChanged));
        AddHandler(ToggleButton.UncheckedEvent, new System.Windows.RoutedEventHandler(SettingsValueChanged));
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(SettingsValueChanged));
        AddHandler(RangeBase.ValueChangedEvent, new System.Windows.RoutedPropertyChangedEventHandler<double>(SettingsValueChanged));
        _applyTimer.Tick += ApplyTimerOnTick;
    }

    private void SettingsValueChanged(object sender, System.Windows.RoutedEventArgs args)
    {
        if (!_isReady || _loadingFonts)
        {
            return;
        }

        switch (args.OriginalSource)
        {
            case TextBox textBox:
                if (IsShortcutField(textBox))
                {
                    return;
                }

                textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                break;
            case ToggleButton toggle:
                toggle.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateSource();
                break;
            case ComboBox combo:
                combo.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateSource();
                break;
            case RangeBase range:
                range.GetBindingExpression(RangeBase.ValueProperty)?.UpdateSource();
                break;
        }

        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void Root_OnPreviewMouseDown(object sender, MouseButtonEventArgs args)
    {
        if (_activeShortcutField is not null && !_activeShortcutField.IsMouseOver)
        {
            Keyboard.ClearFocus();
        }
    }

    private void ShortcutBox_OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        _activeShortcutField = textBox;
        _lastCapturedField = textBox.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path?.Path;
        _shortcutBeforeCapture = textBox.Text;
        _shortcutChanged = false;
        textBox.SelectAll();
    }

    private void ShortcutBox_OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        var key = args.Key == Key.System ? args.SystemKey : args.Key;
        if (key == Key.Escape)
        {
            textBox.SetCurrentValue(TextBox.TextProperty, _shortcutBeforeCapture);
            _shortcutChanged = false;
            Keyboard.ClearFocus();
            args.Handled = true;
            return;
        }

        if (key == Key.Tab)
        {
            return;
        }

        if (ShortcutText.IsModifierKey(key))
        {
            args.Handled = true;
            return;
        }

        args.Handled = true;
        if (string.Equals(textBox.Tag as string, "Shortcut:Wheel", StringComparison.Ordinal))
        {
            SetShortcutStatus("此项需要按住修饰键并滚动鼠标滚轮。");
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var requiresModifier = string.Equals(textBox.Tag as string, "Shortcut:Global", StringComparison.Ordinal)
            || (!string.Equals(textBox.Tag as string, "Shortcut:Page", StringComparison.Ordinal)
                && key is < Key.F1 or > Key.F24);
        if (requiresModifier && modifiers == ModifierKeys.None)
        {
            SetShortcutStatus("普通按键和全局快捷键需要搭配 Ctrl、Alt、Shift 或 Win。");
            return;
        }

        textBox.SetCurrentValue(TextBox.TextProperty, ShortcutText.Format(key, modifiers));
        _shortcutChanged = true;
        textBox.SelectAll();
    }

    private void ShortcutBox_OnPreviewMouseWheel(object sender, MouseWheelEventArgs args)
    {
        if (sender is not TextBox textBox
            || !string.Equals(textBox.Tag as string, "Shortcut:Wheel", StringComparison.Ordinal))
        {
            return;
        }

        args.Handled = true;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None)
        {
            SetShortcutStatus("滚轮快捷键需要搭配 Ctrl、Alt、Shift 或 Win。");
            return;
        }

        textBox.SetCurrentValue(TextBox.TextProperty, ShortcutText.FormatWheel(modifiers));
        _shortcutChanged = true;
        textBox.SelectAll();
    }

    private async void ShortcutBox_OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (sender is not TextBox textBox || !ReferenceEquals(textBox, _activeShortcutField))
        {
            return;
        }

        _activeShortcutField = null;
        if (!_shortcutChanged)
        {
            return;
        }

        var original = _shortcutBeforeCapture;
        _shortcutChanged = false;
        textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        if (DataContext is WorkspaceViewModel workspace
            && !await workspace.ApplySettingsImmediatelyAsync(showConfirmation: true))
        {
            textBox.SetCurrentValue(TextBox.TextProperty, original);
            textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    private void SetShortcutStatus(string message)
    {
        if (DataContext is WorkspaceViewModel workspace)
        {
            workspace.ReportSettingsProblem(message, _lastCapturedField);
        }
    }

    private void ShortcutBox_OnLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not TextBox textBox || _shortcutFeedback.ContainsKey(textBox)
            || textBox.Parent is not StackPanel parent) return;
        var feedback = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 5, 0, 0),
            Visibility = Visibility.Collapsed
        };
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        parent.Children.Add(feedback);
        _shortcutFeedback[textBox] = feedback;
        UpdateShortcutFeedback();
    }

    private void ObserveWorkspace()
    {
        if (_observedWorkspace is not null) _observedWorkspace.PropertyChanged -= WorkspaceFeedbackChanged;
        _observedWorkspace = DataContext as WorkspaceViewModel;
        if (_observedWorkspace is not null) _observedWorkspace.PropertyChanged += WorkspaceFeedbackChanged;
        UpdateShortcutFeedback();
        _ = LoadFontChoicesAsync();
    }

    private void WorkspaceFeedbackChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(WorkspaceViewModel.Settings)) _ = LoadFontChoicesAsync();
        if (args.PropertyName is nameof(WorkspaceViewModel.SettingsFeedback) or nameof(WorkspaceViewModel.SettingsErrorField)
            or nameof(WorkspaceViewModel.SettingsFeedbackIsError)) UpdateShortcutFeedback();
    }

    private void UpdateShortcutFeedback()
    {
        foreach (var (field, feedback) in _shortcutFeedback)
        {
            var path = field.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path?.Path;
            var matches = _observedWorkspace is { SettingsFeedbackIsError: true } workspace
                && (path == workspace.SettingsErrorField || path == _lastCapturedField);
            feedback.Text = matches ? _observedWorkspace!.SettingsFeedback : string.Empty;
            feedback.Visibility = matches ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static bool IsShortcutField(TextBox textBox) =>
        textBox.Tag is string tag && tag.StartsWith("Shortcut:", StringComparison.Ordinal);

    private async Task LoadFontChoicesAsync()
    {
        if (_observedWorkspace is not { } workspace) return;
        var version = ++_fontLoadVersion;
        try
        {
            var fonts = await ReaderFontCatalog.Current.GetChoicesAsync();
            if (version != _fontLoadVersion || !ReferenceEquals(workspace, _observedWorkspace)) return;
            _loadingFonts = true;
            var choices = fonts.Where(f => f.Available).ToList();
            var selected = choices.FirstOrDefault(f => f.AssetId == workspace.Settings.Appearance.FontAssetId
                && ReaderFontCatalog.MatchesName(f.Family, workspace.Settings.Appearance.FontFamily));
            selected ??= new(workspace.Settings.Appearance.FontFamily, workspace.Settings.Appearance.FontFamily,
                workspace.Settings.Appearance.FontFamily, true, workspace.Settings.Appearance.FontAssetId);
            if (!choices.Contains(selected)) choices.Insert(0, selected);
            FontSelector.ItemsSource = choices;
            FontSelector.SelectedItem = selected;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { workspace.ReportSettingsProblem("无法读取字体目录：" + e.Message); }
        finally { _loadingFonts = false; }
    }

    private void FontSelector_OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_loadingFonts || !_isReady || _observedWorkspace is not { } workspace || FontSelector.SelectedItem is not ReaderFont font) return;
        workspace.Settings.Appearance.FontFamily = font.Family;
        workspace.Settings.Appearance.FontAssetId = font.AssetId;
    }

    private async void ApplyTimerOnTick(object? sender, EventArgs args)
    {
        _applyTimer.Stop();
        if (DataContext is WorkspaceViewModel workspace)
        {
            await workspace.ApplySettingsImmediatelyAsync();
        }
    }

    private async void RestoreDefaults_OnClick(object sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel workspace || sender is not Button button) return;
        var shortcutsOnly = Equals(button.Tag, "Shortcuts");
        var message = shortcutsOnly
            ? "恢复所有窗口内快捷键及 Boss／点击穿透／截图匹配全局快捷键？其他设置、书籍、书签和阅读进度不会改变。"
            : "恢复全部偏好和快捷键？主题、排版、阅读方式、透明窗口尺寸等将回到默认值。书籍、书签和阅读进度不会改变。";
        if (MessageBox.Show(message, shortcutsOnly ? "恢复默认快捷键设置" : "恢复默认设置",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _applyTimer.Stop();
        button.IsEnabled = false;
        var wasReady = _isReady;
        _isReady = false;
        try { await workspace.RestoreDefaultsAsync(shortcutsOnly); }
        finally { _isReady = wasReady; button.IsEnabled = true; }
    }

    private void SettingsScroll_OnSizeChanged(object sender, System.Windows.SizeChangedEventArgs args)
    {
        var contentWidth = Math.Max(280, Math.Min(1440, args.NewSize.Width - 56));
        SettingsContent.Width = contentWidth;

        var columns = contentWidth switch
        {
            >= 1180 => 4,
            >= 820 => 3,
            >= 540 => 2,
            _ => 1
        };

        AppearanceFields.Columns = columns;
        AutoReadFields.Columns = Math.Min(columns, 2);
        EdgeHideFields.Columns = Math.Min(columns, 2);
        GlobalShortcutFields.Columns = Math.Min(columns, 2);
        LocalShortcutFields.Columns = Math.Min(columns, 3);
    }
}
