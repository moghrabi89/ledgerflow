using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class FxAdministrationView : UserControl
{
    private readonly FxAdministrationViewModel _viewModel;

    public FxAdministrationView(FxAdministrationViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Reload_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.LoadAsync();

    private async void CreateCurrency_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.CreateCurrencyAsync();

    private async void DeactivateCurrency_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.SetSelectedCurrencyStateAsync(false);

    private async void ReactivateCurrency_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.SetSelectedCurrencyStateAsync(true);

    private async void RecordRate_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.RecordRateAsync();

    private async void ReverseSelected_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.ReverseSelectedAsync();
}
