using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class ReceivablesAgingView : UserControl
{
    private readonly ReceivablesAgingViewModel _viewModel;

    public ReceivablesAgingView(ReceivablesAgingViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Load_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.LoadAsync();
}
