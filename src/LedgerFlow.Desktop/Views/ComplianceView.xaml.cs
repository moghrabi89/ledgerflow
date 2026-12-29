using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class ComplianceView : UserControl
{
    public ComplianceView(ComplianceViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
