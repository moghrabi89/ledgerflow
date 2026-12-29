using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class PayrollView : UserControl
{
    public PayrollView(PayrollViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
