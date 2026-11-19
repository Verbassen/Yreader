using System.Windows;

namespace Yreader.App.Windows;

public partial class RenameBookWindow : Window
{
    public RenameBookWindow(string title)
    {
        InitializeComponent();
        TitleInput.Text = title;
        Loaded += (_, _) =>
        {
            TitleInput.Focus();
            TitleInput.SelectAll();
        };
    }

    public string BookTitle => TitleInput.Text.Trim();

    private void SaveButton_OnClick(object sender, RoutedEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(BookTitle))
        {
            MessageBox.Show(this, "书名不能为空。", "编辑书名", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs args) => DialogResult = false;
}
