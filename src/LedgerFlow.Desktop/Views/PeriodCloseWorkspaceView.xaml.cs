using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class PeriodCloseWorkspaceView : UserControl
{
    public PeriodCloseWorkspaceView(PeriodCloseWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
