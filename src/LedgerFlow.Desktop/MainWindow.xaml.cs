using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;
using LedgerFlow.Desktop.Views;

namespace LedgerFlow.Desktop;

public partial class MainWindow : Window
{
    private const double ExpandedSidebarWidth = 200;
    private const double CollapsedSidebarWidth = 56;
    private const double AutoCollapseWindowWidthThreshold = 1440;

    private readonly MainWindowViewModel _viewModel;
    private readonly IAuthenticationApiClient _authenticationApiClient;
    private readonly LocalizationService _localizationService;
    private readonly Dictionary<string, (UIElement Host, RadioButton NavButton)> _destinations;
    private UIElement _activeHost;
    private bool _isSidebarCollapsed;
    private bool _sidebarManualOverride;
    private bool _isAuthDialogOpen;

    public MainWindow(
        MainWindowViewModel viewModel,
        IAuthenticationApiClient authenticationApiClient,
        LocalizationService localizationService,
        ChartOfAccountsViewModel chartOfAccountsViewModel,
        PartiesViewModel partiesViewModel,
        DimensionsViewModel dimensionsViewModel,
        FiscalPeriodsViewModel fiscalPeriodsViewModel,
        AuditViewerViewModel auditViewerViewModel,
        CompanySettingsViewModel companySettingsViewModel,
        FxAdministrationViewModel fxAdministrationViewModel,
        TaxAdministrationViewModel taxAdministrationViewModel,
        PayablesAgingViewModel payablesAgingViewModel,
        CustomerDocumentWorkspaceViewModel customerDocumentWorkspaceViewModel,
        ReceivablesAgingViewModel receivablesAgingViewModel,
        JournalWorkspaceViewModel journalWorkspaceViewModel,
        SupplierDocumentWorkspaceViewModel supplierDocumentWorkspaceViewModel,
        WorkflowInboxViewModel workflowInboxViewModel,
        ReceiptWorkspaceViewModel receiptWorkspaceViewModel,
        PaymentWorkspaceViewModel paymentWorkspaceViewModel,
        TreasuryWorkspaceViewModel treasuryWorkspaceViewModel,
        InventoryWorkspaceViewModel inventoryWorkspaceViewModel,
        FixedAssetsWorkspaceViewModel fixedAssetsWorkspaceViewModel,
        PeriodCloseWorkspaceViewModel periodCloseWorkspaceViewModel,
        IfrsReadinessWorkspaceViewModel ifrsReadinessWorkspaceViewModel,
        FinancialStatementsWorkspaceViewModel financialStatementsWorkspaceViewModel,
        BudgetingWorkspaceViewModel budgetingWorkspaceViewModel,
        PayrollViewModel payrollViewModel,
        ComplianceViewModel complianceViewModel,
        AnalyticsWorkspaceViewModel analyticsWorkspaceViewModel,
        EnterpriseOperationsWorkspaceViewModel enterpriseOperationsWorkspaceViewModel,
        EInvoicingDashboardViewModel eInvoicingDashboardViewModel,
        FinancialOutputPreviewService financialOutputPreviewService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _authenticationApiClient = authenticationApiClient;
        _localizationService = localizationService;
        DataContext = viewModel;

        AccountsHost.Content = new ChartOfAccountsView(chartOfAccountsViewModel);
        PartiesHost.Content = new PartiesView(partiesViewModel);
        DimensionsHost.Content = new DimensionsView(dimensionsViewModel);
        FiscalPeriodsHost.Content = new FiscalPeriodsView(fiscalPeriodsViewModel);
        AuditHost.Content = new AuditViewerView(auditViewerViewModel);
        CompanySettingsHost.Content = new CompanySettingsView(companySettingsViewModel);
        FxAdministrationHost.Content = new FxAdministrationView(fxAdministrationViewModel);
        TaxAdministrationHost.Content = new TaxAdministrationView(taxAdministrationViewModel);
        PayablesAgingHost.Content = new PayablesAgingView(payablesAgingViewModel);
        SupplierDocumentsHost.Content = new SupplierDocumentWorkspaceView(
            supplierDocumentWorkspaceViewModel);
        CustomerDocumentsHost.Content = new CustomerDocumentWorkspaceView(
            customerDocumentWorkspaceViewModel);
        ReceivablesAgingHost.Content = new ReceivablesAgingView(
            receivablesAgingViewModel);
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
        TreasuryHost.Content = new TreasuryWorkspaceView(
            treasuryWorkspaceViewModel);
        InventoryHost.Content = new InventoryWorkspaceView(
            inventoryWorkspaceViewModel);
        FixedAssetsHost.Content = new FixedAssetsWorkspaceView(
            fixedAssetsWorkspaceViewModel);
        PeriodCloseHost.Content = new PeriodCloseWorkspaceView(
            periodCloseWorkspaceViewModel);
        IfrsReadinessHost.Content = new IfrsReadinessWorkspaceView(
            ifrsReadinessWorkspaceViewModel);
        FinancialStatementsHost.Content = new FinancialStatementsWorkspaceView(
            financialStatementsWorkspaceViewModel);
        BudgetingHost.Content = new BudgetingWorkspaceView(
            budgetingWorkspaceViewModel);
        PayrollHost.Content = new PayrollView(
            payrollViewModel);
        ComplianceHost.Content = new ComplianceView(
            complianceViewModel);
        AnalyticsHost.Content = new AnalyticsWorkspaceView(
            analyticsWorkspaceViewModel);
        OperationsHost.Content = new EnterpriseOperationsWorkspaceView(
            enterpriseOperationsWorkspaceViewModel);
        EInvoicingHost.Content = new EInvoicingDashboardView(
            eInvoicingDashboardViewModel);

        _destinations = new Dictionary<string, (UIElement Host, RadioButton NavButton)>(StringComparer.Ordinal)
        {
            ["Home"] = (HomePanel, NavHomeButton),
            ["Journals"] = (JournalsHost, NavJournalsButton),
            ["Receipts"] = (ReceiptsHost, NavReceiptsButton),
            ["Payments"] = (PaymentsHost, NavPaymentsButton),
            ["Treasury"] = (TreasuryHost, NavTreasuryButton),
            ["Inventory"] = (InventoryHost, NavInventoryButton),
            ["FixedAssets"] = (FixedAssetsHost, NavFixedAssetsButton),
            ["SupplierDocuments"] = (SupplierDocumentsHost, NavSupplierDocumentsButton),
            ["PayablesAging"] = (PayablesAgingHost, NavPayablesAgingButton),
            ["CustomerDocuments"] = (CustomerDocumentsHost, NavCustomerDocumentsButton),
            ["ReceivablesAging"] = (ReceivablesAgingHost, NavReceivablesAgingButton),
            ["ChartOfAccounts"] = (AccountsHost, NavChartOfAccountsButton),
            ["Parties"] = (PartiesHost, NavPartiesButton),
            ["Dimensions"] = (DimensionsHost, NavDimensionsButton),
            ["TaxAdministration"] = (TaxAdministrationHost, NavTaxAdministrationButton),
            ["FxAdministration"] = (FxAdministrationHost, NavFxAdministrationButton),
            ["EInvoicing"] = (EInvoicingHost, NavEInvoicingButton),
            ["Approvals"] = (ApprovalsHost, NavApprovalsButton),
            ["FiscalPeriods"] = (FiscalPeriodsHost, NavFiscalPeriodsButton),
            ["PeriodClose"] = (PeriodCloseHost, NavPeriodCloseButton),
            ["IfrsReadiness"] = (IfrsReadinessHost, NavIfrsReadinessButton),
            ["FinancialStatements"] = (FinancialStatementsHost, NavFinancialStatementsButton),
            ["Budgeting"] = (BudgetingHost, NavBudgetingButton),
            ["Payroll"] = (PayrollHost, NavPayrollButton),
            ["Compliance"] = (ComplianceHost, NavComplianceButton),
            ["Analytics"] = (AnalyticsHost, NavAnalyticsButton),
            ["Operations"] = (OperationsHost, NavOperationsButton),
            ["Audit"] = (AuditHost, NavAuditButton),
            ["CompanySettings"] = (CompanySettingsHost, NavCompanySettingsButton)
        };

        _activeHost = HomePanel;
        ApplyDestination(_viewModel.SelectedDestination);
        _viewModel.DestinationChanged += OnDestinationChanged;
        _viewModel.LoginRequested += OnLoginRequested;
        _viewModel.ChangePasswordRequested += OnChangePasswordRequested;
        Closed += (_, _) =>
        {
            _viewModel.DestinationChanged -= OnDestinationChanged;
            _viewModel.LoginRequested -= OnLoginRequested;
            _viewModel.ChangePasswordRequested -= OnChangePasswordRequested;
        };
    }

    private void OnDestinationChanged(object? sender, string destination) =>
        ApplyDestination(destination);

    private void OnLoginRequested(object? sender, bool sessionExpired)
    {
        _ = Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            new Action(() => _ = ShowLoginDialogAsync(sessionExpired)));
    }

    private void OnChangePasswordRequested(object? sender, EventArgs e)
    {
        _ = Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Normal,
            new Action(ShowChangePasswordDialog));
    }

    private async Task ShowLoginDialogAsync(bool sessionExpired)
    {
        if (_isAuthDialogOpen || !IsLoaded)
        {
            return;
        }

        _isAuthDialogOpen = true;
        try
        {
            var dialogViewModel = new LoginDialogViewModel(
                _authenticationApiClient,
                _localizationService,
                sessionExpired);
            var dialog = new LoginDialog(dialogViewModel)
            {
                Owner = this
            };

            if (dialog.ShowDialog() == true && dialog.AuthenticatedSession is { } session)
            {
                await _viewModel.CompleteLoginAsync(session.User);
            }
        }
        finally
        {
            _isAuthDialogOpen = false;
        }
    }

    private void ShowChangePasswordDialog()
    {
        if (_isAuthDialogOpen || !IsLoaded)
        {
            return;
        }

        _isAuthDialogOpen = true;
        try
        {
            var dialogViewModel = new ChangePasswordDialogViewModel(
                _authenticationApiClient,
                _localizationService);
            var dialog = new ChangePasswordDialog(dialogViewModel)
            {
                Owner = this
            };

            if (dialog.ShowDialog() == true)
            {
                _viewModel.CompletePasswordChange();
            }
        }
        finally
        {
            _isAuthDialogOpen = false;
        }
    }

    private void ApplyDestination(string destination)
    {
        if (!_destinations.TryGetValue(destination, out var target))
        {
            target = _destinations["Home"];
        }

        foreach (var entry in _destinations.Values)
        {
            entry.Host.Visibility = ReferenceEquals(entry.Host, target.Host)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        target.NavButton.IsChecked = true;
        _activeHost = target.Host;
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        _sidebarManualOverride = true;
        SetSidebarCollapsed(!_isSidebarCollapsed);
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_sidebarManualOverride)
        {
            SetSidebarCollapsed(ActualWidth < AutoCollapseWindowWidthThreshold);
        }
    }

    private void SetSidebarCollapsed(bool collapsed)
    {
        _isSidebarCollapsed = collapsed;
        SidebarBorder.Width = collapsed ? CollapsedSidebarWidth : ExpandedSidebarWidth;

        foreach (UIElement child in SidebarNavPanel.Children)
        {
            if (child is TextBlock groupHeader)
            {
                groupHeader.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            }
            else if (child is RadioButton navButton)
            {
                navButton.HorizontalContentAlignment = collapsed
                    ? HorizontalAlignment.Center
                    : HorizontalAlignment.Stretch;
                navButton.Padding = collapsed
                    ? new Thickness(0)
                    : new Thickness(10, 0, 10, 0);

                if (navButton.Content is StackPanel panel && panel.Children.Count > 1)
                {
                    panel.Children[1].Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
                }
            }
        }
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var isF6 = e.Key == Key.F6 && Keyboard.Modifiers == ModifierKeys.None;
        var isAltM = Keyboard.Modifiers == ModifierKeys.Alt &&
                     (e.Key == Key.M || e.SystemKey == Key.M);
        if (!isF6 && !isAltM)
        {
            return;
        }

        if (_activeHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
        {
            e.Handled = true;
        }
    }
}
