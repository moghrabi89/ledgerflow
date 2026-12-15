using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class TaxAdministrationView : UserControl
{
    private readonly TaxAdministrationViewModel _viewModel;

    public TaxAdministrationView(TaxAdministrationViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Reload_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.LoadAsync();

    private async void CreatePeriod_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.CreatePeriodAsync();

    private async void ClosePeriod_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.CloseSelectedPeriodAsync();

    private async void ReopenPeriod_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.ReopenSelectedPeriodAsync();

    private async void FilePeriod_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.FileSelectedPeriodAsync();

    private async void SaveActivation_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.SaveActivationAsync();

    private async void LoadSubledger_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.LoadSubledgerAsync();

    private async void Reconcile_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.ReconcileAsync();

    private async void ReverseSelected_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.ReverseSelectedDocumentAsync();
}
