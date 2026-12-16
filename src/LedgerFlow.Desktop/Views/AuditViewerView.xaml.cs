using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class AuditViewerView : UserControl
{
    private readonly AuditViewerViewModel _viewModel;

    public AuditViewerView(AuditViewerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.LoadAsync();
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.LoadNextAsync();
    }
}
