using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class SupplierDocumentWorkspaceView : UserControl
{
    private readonly SupplierDocumentWorkspaceViewModel _viewModel;

    public SupplierDocumentWorkspaceView(SupplierDocumentWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Load_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.LoadAsync();

    private async void Post_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.PostAsync();

    private async void Reverse_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.ReverseAsync();

    private async void DocumentsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0)
        {
            await _viewModel.LoadSelectedDocumentAsync();
        }
    }
}
