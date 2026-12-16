using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class PayablesAgingView : UserControl
{
    private readonly PayablesAgingViewModel _viewModel;

    public PayablesAgingView(PayablesAgingViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Load_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.LoadAsync();
}
