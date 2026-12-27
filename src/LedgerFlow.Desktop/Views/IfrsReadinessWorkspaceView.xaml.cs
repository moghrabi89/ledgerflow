using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class IfrsReadinessWorkspaceView : UserControl
{
    public IfrsReadinessWorkspaceView(IfrsReadinessWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
