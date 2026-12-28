using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class FinancialStatementsWorkspaceView : UserControl
{
    public FinancialStatementsWorkspaceView(FinancialStatementsWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
