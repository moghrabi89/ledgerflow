using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class EInvoicingDashboardView : UserControl
{
    public EInvoicingDashboardView(EInvoicingDashboardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
