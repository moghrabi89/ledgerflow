using System.Windows;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;
using LedgerFlow.Desktop.Views;

namespace LedgerFlow.Desktop;

public partial class MainWindow : Window
{
    public MainWindow(
        MainWindowViewModel viewModel,
        ChartOfAccountsViewModel chartOfAccountsViewModel,
        PartiesViewModel partiesViewModel,
        DimensionsViewModel dimensionsViewModel,
        FiscalPeriodsViewModel fiscalPeriodsViewModel,
        AuditViewerViewModel auditViewerViewModel,
        CompanySettingsViewModel companySettingsViewModel,
        FxAdministrationViewModel fxAdministrationViewModel,
        TaxAdministrationViewModel taxAdministrationViewModel,
        JournalWorkspaceViewModel journalWorkspaceViewModel,
        WorkflowInboxViewModel workflowInboxViewModel,
        ReceiptWorkspaceViewModel receiptWorkspaceViewModel,
        PaymentWorkspaceViewModel paymentWorkspaceViewModel,
        FinancialOutputPreviewService financialOutputPreviewService)
    {
        InitializeComponent();
        DataContext = viewModel;
        AccountsHost.Content = new ChartOfAccountsView(chartOfAccountsViewModel);
        PartiesHost.Content = new PartiesView(partiesViewModel);
        DimensionsHost.Content = new DimensionsView(dimensionsViewModel);
        FiscalPeriodsHost.Content = new FiscalPeriodsView(fiscalPeriodsViewModel);
        AuditHost.Content = new AuditViewerView(auditViewerViewModel);
        CompanySettingsHost.Content = new CompanySettingsView(companySettingsViewModel);
        FxAdministrationHost.Content = new FxAdministrationView(fxAdministrationViewModel);
        TaxAdministrationHost.Content = new TaxAdministrationView(taxAdministrationViewModel);
        JournalsHost.Content = new JournalWorkspaceView(
            journalWorkspaceViewModel,
            financialOutputPreviewService);
        ApprovalsHost.Content = new WorkflowInboxView(workflowInboxViewModel);
        ReceiptsHost.Content = new ReceiptWorkspaceView(
            receiptWorkspaceViewModel,
            financialOutputPreviewService);
        PaymentsHost.Content = new PaymentWorkspaceView(
            paymentWorkspaceViewModel,
            financialOutputPreviewService);
    }
}
