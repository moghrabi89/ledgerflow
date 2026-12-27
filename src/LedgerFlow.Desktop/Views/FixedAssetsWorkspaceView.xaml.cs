using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class FixedAssetsWorkspaceView : UserControl
{
    public FixedAssetsWorkspaceView(FixedAssetsWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
