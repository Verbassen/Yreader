using System.Windows.Controls;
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
        if (sender is ListBox { SelectedItem: BookRecord book } && DataContext is WorkspaceViewModel viewModel)
        {
            viewModel.OpenBookCommand.Execute(book);
        }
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
