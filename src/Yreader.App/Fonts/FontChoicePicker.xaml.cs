namespace Yreader.App.Fonts;

/// <summary>Filtering and moving through matches never changes the reader's pending selection.</summary>
public partial class FontChoicePicker : UserControl
{
    private FontChoice? _selected;
    public IReadOnlyList<FontChoice> Choices { get; private set; } = [];
    public event Action? SelectionChanged;
    public FontChoice? SelectedItem
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Current.Text = value?.Font.Name ?? "选择字体";
            Current.ToolTip = value?.ToString();
            SelectionChanged?.Invoke();
        }
    }

    public FontChoicePicker()
    {
        InitializeComponent();
        Picker.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Down or Key.F4 or Key.Enter)) return;
            e.Handled = true;
            Open();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Dismiss(); };
    }

    public void SetChoices(IReadOnlyList<FontChoice> choices, string? selectedId = null)
    {
        Dismiss();
        Choices = choices;
        SelectedItem = selectedId is null ? choices.FirstOrDefault() : choices.FirstOrDefault(c => c.Font.Id == selectedId);
    }

    public bool IsOpen => Menu.IsOpen;
    public void Open()
    {
        if (!IsEnabled || Choices.Count == 0 || !IsVisible) return;
        Menu.IsOpen = true;
    }

    public bool Dismiss()
    {
        if (!Menu.IsOpen) return false;
        Menu.IsOpen = false;
        ClearResults();
        return true;
    }

    private void OpenSearch(object sender, RoutedEventArgs e) => Open();

    private void OnOpened(object sender, EventArgs e)
    {
        RefreshResults();
        Search.Focus();
        Keyboard.Focus(Search);
    }

    private void OnClosed(object sender, EventArgs e)
    {
        // Popup.Closed can arrive after a rapid reopen. Keep the new session intact.
        if (!Menu.IsOpen) ClearResults();
    }

    private void ClearResults()
    {
        Search.Clear();
        Results.ItemsSource = null;
    }

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        Search.Clear();
        Search.Focus();
    }

    private void OnFilter(object sender, TextChangedEventArgs e)
    {
        if (IsOpen) RefreshResults();
    }

    private void RefreshResults()
    {
        var query = FontChoice.SearchKey(Search.Text);
        var matches = query.Length == 0 ? Choices : Choices.Where(c => c.Matches(query)).ToArray();
        Clear.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = matches.Count == 0 ? "未找到字体，请更换关键词或清除搜索"
            : $"{matches.Count} 款字体　 ↑ ↓ 选择　 Enter 确认　 Esc 取消";
        Results.ItemsSource = matches;
        Results.SelectedItem = query.Length == 0 ? SelectedItem : matches.FirstOrDefault();
        if (Results.SelectedItem is { } item) Results.ScrollIntoView(item);
    }

    private void HandleSearchKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up:
            case Key.Down:
                if (Results.Items.Count > 0)
                {
                    Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Results.Items.Count - 1);
                    Results.ScrollIntoView(Results.SelectedItem);
                }
                break;
            case Key.Enter:
                if (Results.SelectedItem is FontChoice choice) Accept(choice);
                break;
            case Key.Escape:
                Dismiss();
                Picker.Focus();
                break;
            default: return; // Leave composing keys to the IME.
        }
        e.Handled = true;
    }

    private void ChooseResult(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(Results, source) is ListBoxItem { Content: FontChoice choice })
        {
            e.Handled = true;
            Accept(choice);
        }
    }

    private void Accept(FontChoice choice)
    {
        Dismiss();
        SelectedItem = choice;
        Picker.Focus();
    }
}
