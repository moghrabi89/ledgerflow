using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class PrivacyGovernanceView : UserControl
{
    public PrivacyGovernanceView(PrivacyGovernanceViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
