using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class DimensionsView : UserControl
{
    private readonly DimensionsViewModel _viewModel;

    public DimensionsView(DimensionsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += LoadedAsync;
    }

    private async void LoadedAsync(
        object sender,
        RoutedEventArgs e) =>
        await _viewModel.LoadAsync();

    private async void Search_Click(
        object sender,
        RoutedEventArgs e) =>
        await _viewModel.LoadAsync();

    private void New_Click(
        object sender,
        RoutedEventArgs e) =>
        _viewModel.BeginNew();

    private async void Save_Click(
        object sender,
        RoutedEventArgs e) =>
        await _viewModel.SaveAsync();

    private async void Deactivate_Click(
        object sender,
        RoutedEventArgs e) =>
        await _viewModel.DeactivateSelectedAsync();

    private async void Reactivate_Click(
        object sender,
        RoutedEventArgs e) =>
        await _viewModel.ReactivateSelectedAsync();
}
