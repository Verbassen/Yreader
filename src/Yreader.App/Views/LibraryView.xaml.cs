using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using Yreader.App.ViewModels;
using Yreader.Core.Models;

namespace Yreader.App.Views;

public partial class LibraryView : System.Windows.Controls.UserControl
{
    public LibraryView()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty ShelfColumnsProperty = DependencyProperty.Register(
        nameof(ShelfColumns), typeof(int), typeof(LibraryView), new PropertyMetadata(4));

    public int ShelfColumns
    {
        get => (int)GetValue(ShelfColumnsProperty);
        private set => SetValue(ShelfColumnsProperty, value);
    }

    public static readonly DependencyProperty HasArtSpaceProperty = DependencyProperty.Register(
        nameof(HasArtSpace), typeof(bool), typeof(LibraryView), new PropertyMetadata(false));

    public bool HasArtSpace
    {
        get => (bool)GetValue(HasArtSpaceProperty);
        private set => SetValue(HasArtSpaceProperty, value);
    }

    private void Shelf_OnSizeChanged(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        HasArtSpace = width >= 720 && args.NewSize.Height >= 550;
        var inset = Math.Clamp((width - 340) / 15, 8, 52);
        Interior.Margin = new Thickness(inset, 0, inset, 0);
        ShelfColumns = Math.Clamp((int)((width - 2 * inset + 25) / 214), 2, 5);
        var compact = width < 675;
        Grid.SetRow(Actions, compact ? 1 : 0);
        Grid.SetColumn(Actions, compact ? 0 : 1);
        Grid.SetColumnSpan(Actions, compact ? 2 : 1);
        Actions.Margin = new Thickness(0, compact ? 4 : 0, 0, 0);
        Actions.Width = compact ? double.NaN : Math.Min(480, width - 2 * inset - 250);
        Actions.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        ShelfTools.Margin = args.NewSize.Height < 440 ? new Thickness(2, 3, 4, 4) : new Thickness(2, 14, 4, 12);
    }

    private void MoreButton_OnClick(object sender, System.Windows.RoutedEventArgs args)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private void BookList_OnMouseDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton == MouseButton.Left && args.OriginalSource is DependencyObject target &&
            ItemsControl.ContainerFromElement(BookList, target) is ListBoxItem { Content: BookRecord book })
        {
            // Buttons already own their click. A second click must not activate the row.
            for (var visual = target as Visual; visual is not null && visual is not ListBoxItem;
                 visual = VisualTreeHelper.GetParent(visual) as Visual)
            {
                if (visual is ButtonBase) return;
            }
            ActivateBook(book);
            args.Handled = true;
        }
    }

    private void BookList_OnKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter && args.OriginalSource is ListBoxItem { Content: BookRecord book })
        {
            ActivateBook(book);
            args.Handled = true;
        }
    }

    private void ActivateBook(BookRecord book)
    {
        if (DataContext is not WorkspaceViewModel workspace) return;
        var command = book.SourceAvailable ? workspace.OpenBookCommand : workspace.RelinkBookCommand;
        if (command.CanExecute(book)) command.Execute(book);
    }

    private void ClearTitle_OnClick(object sender, RoutedEventArgs args)
    {
        TitleSearch.Clear();
        TitleSearch.Focus();
    }

    private void ClearLibrarySearch_OnClick(object sender, System.Windows.RoutedEventArgs args)
    {
        if (DataContext is WorkspaceViewModel viewModel)
        {
            viewModel.LibraryQuery = string.Empty;
            viewModel.LibraryFilter = "全部";
        }
    }

    private void RenameBookMenuItem_OnClick(object sender, System.Windows.RoutedEventArgs args) => ExecuteBookCommand(sender, "Rename");
    private void RelinkBookMenuItem_OnClick(object sender, System.Windows.RoutedEventArgs args) => ExecuteBookCommand(sender, "Relink");
    private void ClearHistoryMenuItem_OnClick(object sender, System.Windows.RoutedEventArgs args) => ExecuteBookCommand(sender, "Clear");
    private void RemoveBookMenuItem_OnClick(object sender, System.Windows.RoutedEventArgs args) => ExecuteBookCommand(sender, "Remove");

    private void ExecuteBookCommand(object sender, string action)
    {
        if (sender is not MenuItem { Tag: BookRecord book } || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        switch (action)
        {
            case "Rename": viewModel.RenameBookCommand.Execute(book); break;
            case "Relink": viewModel.RelinkBookCommand.Execute(book); break;
            case "Clear": viewModel.ClearHistoryCommand.Execute(book); break;
            case "Remove": viewModel.RemoveBookCommand.Execute(book); break;
        }
    }
}
