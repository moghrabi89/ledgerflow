using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class EnterpriseOperationsWorkspaceView : UserControl
{
    public EnterpriseOperationsWorkspaceView(EnterpriseOperationsWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
