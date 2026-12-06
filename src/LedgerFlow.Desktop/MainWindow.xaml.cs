using System.Windows;
using LedgerFlow.Desktop.ViewModels;
using LedgerFlow.Desktop.Views;

namespace LedgerFlow.Desktop;

public partial class MainWindow : Window
{
    public MainWindow(
        MainWindowViewModel viewModel,
        ChartOfAccountsViewModel chartOfAccountsViewModel,
        PartiesViewModel partiesViewModel,
        FiscalPeriodsViewModel fiscalPeriodsViewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        AccountsHost.Content = new ChartOfAccountsView(chartOfAccountsViewModel);
        PartiesHost.Content = new PartiesView(partiesViewModel);
        FiscalPeriodsHost.Content = new FiscalPeriodsView(fiscalPeriodsViewModel);
    }
}
