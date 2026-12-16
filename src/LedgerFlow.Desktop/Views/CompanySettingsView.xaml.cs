using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class CompanySettingsView : UserControl
{
    private readonly CompanySettingsViewModel _viewModel;

    public CompanySettingsView(CompanySettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.LoadAsync();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.SaveAsync();
    }
}
