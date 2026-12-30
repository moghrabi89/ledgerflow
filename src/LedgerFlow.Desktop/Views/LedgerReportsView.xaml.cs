using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class LedgerReportsView : UserControl
{
    public LedgerReportsView(LedgerReportsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
