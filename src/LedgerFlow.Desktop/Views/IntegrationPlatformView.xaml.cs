using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class IntegrationPlatformView : UserControl
{
    public IntegrationPlatformView(IntegrationPlatformViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
