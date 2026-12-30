using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;
using LedgerFlow.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerFlow.Desktop;

public partial class MainWindow : Window
{
    private const double ExpandedSidebarWidth = 200;
    private const double CollapsedSidebarWidth = 56;
    private const double AutoCollapseWindowWidthThreshold = 1440;

    private static readonly Dictionary<string, Type> WorkspaceViewTypes =
        new(StringComparer.Ordinal)
        {
            ["Journals"] = typeof(JournalWorkspaceView),
            ["Receipts"] = typeof(ReceiptWorkspaceView),
            ["Payments"] = typeof(PaymentWorkspaceView),
            ["Treasury"] = typeof(TreasuryWorkspaceView),
            ["Inventory"] = typeof(InventoryWorkspaceView),
            ["FixedAssets"] = typeof(FixedAssetsWorkspaceView),
            ["SupplierDocuments"] = typeof(SupplierDocumentWorkspaceView),
            ["PayablesAging"] = typeof(PayablesAgingView),
            ["CustomerDocuments"] = typeof(CustomerDocumentWorkspaceView),
            ["ReceivablesAging"] = typeof(ReceivablesAgingView),
            ["ChartOfAccounts"] = typeof(ChartOfAccountsView),
            ["Parties"] = typeof(PartiesView),
            ["Dimensions"] = typeof(DimensionsView),
            ["TaxAdministration"] = typeof(TaxAdministrationView),
            ["FxAdministration"] = typeof(FxAdministrationView),
            ["EInvoicing"] = typeof(EInvoicingDashboardView),
            ["Approvals"] = typeof(WorkflowInboxView),
            ["FiscalPeriods"] = typeof(FiscalPeriodsView),
            ["PeriodClose"] = typeof(PeriodCloseWorkspaceView),
            ["IfrsReadiness"] = typeof(IfrsReadinessWorkspaceView),
            ["FinancialStatements"] = typeof(FinancialStatementsWorkspaceView),
            ["Budgeting"] = typeof(BudgetingWorkspaceView),
            ["Payroll"] = typeof(PayrollView),
            ["Compliance"] = typeof(ComplianceView),
            ["Analytics"] = typeof(AnalyticsWorkspaceView),
            ["Operations"] = typeof(EnterpriseOperationsWorkspaceView),
            ["Audit"] = typeof(AuditViewerView),
            ["CompanySettings"] = typeof(CompanySettingsView),
            ["LedgerReports"] = typeof(LedgerReportsView),
            ["SecurityAdministration"] = typeof(SecurityAdministrationView),
            ["PrivacyGovernance"] = typeof(PrivacyGovernanceView),
            ["IntegrationPlatform"] = typeof(IntegrationPlatformView)
        };

    private readonly MainWindowViewModel _viewModel;
    private readonly IAuthenticationApiClient _authenticationApiClient;
    private readonly LocalizationService _localizationService;
    private readonly IServiceProvider _serviceProvider;
    private readonly Dictionary<string, RadioButton> _navButtons;
    private readonly Dictionary<string, UserControl> _cachedViews = new(StringComparer.Ordinal);
    private UIElement _activeHost;
    private bool _isSidebarCollapsed;
    private bool _sidebarManualOverride;
    private bool _isAuthDialogOpen;

    public MainWindow(
        MainWindowViewModel viewModel,
        IAuthenticationApiClient authenticationApiClient,
        LocalizationService localizationService,
        IServiceProvider serviceProvider)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _authenticationApiClient = authenticationApiClient;
        _localizationService = localizationService;
        _serviceProvider = serviceProvider;
        DataContext = viewModel;

        _navButtons = new Dictionary<string, RadioButton>(StringComparer.Ordinal)
        {
            ["Home"] = NavHomeButton,
            ["Journals"] = NavJournalsButton,
            ["Receipts"] = NavReceiptsButton,
            ["Payments"] = NavPaymentsButton,
            ["Treasury"] = NavTreasuryButton,
            ["Inventory"] = NavInventoryButton,
            ["FixedAssets"] = NavFixedAssetsButton,
            ["SupplierDocuments"] = NavSupplierDocumentsButton,
            ["PayablesAging"] = NavPayablesAgingButton,
            ["CustomerDocuments"] = NavCustomerDocumentsButton,
            ["ReceivablesAging"] = NavReceivablesAgingButton,
            ["ChartOfAccounts"] = NavChartOfAccountsButton,
            ["Parties"] = NavPartiesButton,
            ["Dimensions"] = NavDimensionsButton,
            ["TaxAdministration"] = NavTaxAdministrationButton,
            ["FxAdministration"] = NavFxAdministrationButton,
            ["EInvoicing"] = NavEInvoicingButton,
            ["Approvals"] = NavApprovalsButton,
            ["FiscalPeriods"] = NavFiscalPeriodsButton,
            ["PeriodClose"] = NavPeriodCloseButton,
            ["IfrsReadiness"] = NavIfrsReadinessButton,
            ["FinancialStatements"] = NavFinancialStatementsButton,
            ["Budgeting"] = NavBudgetingButton,
            ["Payroll"] = NavPayrollButton,
            ["Compliance"] = NavComplianceButton,
            ["Analytics"] = NavAnalyticsButton,
            ["Operations"] = NavOperationsButton,
            ["Audit"] = NavAuditButton,
            ["CompanySettings"] = NavCompanySettingsButton,
            ["LedgerReports"] = NavLedgerReportsButton,
            ["SecurityAdministration"] = NavSecurityAdministrationButton,
            ["PrivacyGovernance"] = NavPrivacyGovernanceButton,
            ["IntegrationPlatform"] = NavIntegrationPlatformButton
        };

        _activeHost = HomePanel;
        ApplyDestination(_viewModel.SelectedDestination);
        _viewModel.DestinationChanged += OnDestinationChanged;
        _viewModel.SessionCleared += OnSessionCleared;
        _viewModel.LoginRequested += OnLoginRequested;
        _viewModel.ChangePasswordRequested += OnChangePasswordRequested;
        Closed += (_, _) =>
        {
            _viewModel.DestinationChanged -= OnDestinationChanged;
            _viewModel.SessionCleared -= OnSessionCleared;
            _viewModel.LoginRequested -= OnLoginRequested;
            _viewModel.ChangePasswordRequested -= OnChangePasswordRequested;
        };
    }

    private void OnDestinationChanged(object? sender, string destination)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => ApplyDestination(destination)));
            return;
        }

        ApplyDestination(destination);
    }

    private void OnSessionCleared(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(ResetWorkspaceCacheToHome));
            return;
        }

        ResetWorkspaceCacheToHome();
    }

    private void ResetWorkspaceCacheToHome()
    {
        _cachedViews.Clear();
        WorkspaceHost.Content = null;
        ApplyDestination("Home");
    }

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
        if (string.Equals(destination, "Home", StringComparison.Ordinal) ||
            !WorkspaceViewTypes.TryGetValue(destination, out var viewType))
        {
            WorkspaceHost.Visibility = Visibility.Collapsed;
            HomePanel.Visibility = Visibility.Visible;
            _navButtons["Home"].IsChecked = true;
            _activeHost = HomePanel;
            return;
        }

        if (!_cachedViews.TryGetValue(destination, out var view))
        {
            view = (UserControl)_serviceProvider.GetRequiredService(viewType);
            _cachedViews[destination] = view;
        }

        HomePanel.Visibility = Visibility.Collapsed;
        WorkspaceHost.Content = view;
        WorkspaceHost.Visibility = Visibility.Visible;
        if (_navButtons.TryGetValue(destination, out var navButton))
        {
            navButton.IsChecked = true;
        }

        _activeHost = WorkspaceHost;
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
