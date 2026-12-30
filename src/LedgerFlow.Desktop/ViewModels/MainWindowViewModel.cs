using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public enum ServerConnectionState
{
    NotChecked = 0,
    Compatible = 1,
    Incompatible = 2,
    Unreachable = 3,
    AuthenticationRequired = 4
}

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly LocalizationService _localizationService;
    private readonly ServerHealthClient _serverHealthClient;
    private readonly HomeRoleProfileResolver _homeRoleProfileResolver;
    private readonly IAuthSessionStore? _authSessionStore;
    private readonly IAuthenticationApiClient? _authenticationApiClient;
    private readonly RelayCommand _changePasswordCommand;
    private readonly AsyncRelayCommand _signOutCommand;
    private HomeRoleProfile _homeRoleProfile = HomeRoleProfile.General;
    private AuthenticatedUserResponse? _authenticatedUser;
    private ServerConnectionState _connectionState = ServerConnectionState.NotChecked;
    private string _connectionStatusKey = "ShellConnectionNotChecked";
    private object?[] _connectionStatusArguments = [];

    public MainWindowViewModel(
        ServerHealthClient serverHealthClient,
        LocalizationService localizationService,
        HomeRoleProfileResolver? homeRoleProfileResolver = null,
        IAuthSessionStore? authSessionStore = null,
        IAuthenticationApiClient? authenticationApiClient = null)
    {
        _serverHealthClient = serverHealthClient;
        _localizationService = localizationService;
        _homeRoleProfileResolver = homeRoleProfileResolver ?? new HomeRoleProfileResolver();
        _authSessionStore = authSessionStore;
        _authenticationApiClient = authenticationApiClient;
        SetCultureCommand = new RelayCommand<string>(
            SetCulture,
            LocalizationService.IsSupportedCulture);
        NavigateCommand = new RelayCommand<string>(Navigate);
        SignInCommand = new RelayCommand(RequestSignIn);
        _changePasswordCommand = new RelayCommand(RequestChangePassword, () => CanChangePassword);
        _signOutCommand = new AsyncRelayCommand(() => SignOutAsync(), () => CanSignOut);

        if (_authSessionStore is not null)
        {
            _authSessionStore.SessionChanged += OnSessionChanged;
            _authSessionStore.SessionExpired += OnSessionExpired;
            if (_authSessionStore.CurrentUser is { } existingUser)
            {
                ApplyAuthenticatedUser(existingUser);
            }
        }

        _localizationService.CultureChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CurrentCultureName));
            OnPropertyChanged(nameof(LayoutDirection));
            OnPropertyChanged(nameof(UiLanguage));
            OnPropertyChanged(nameof(ConnectionStatus));
            RaiseHomeProfileChanged();
        };
    }

    public event EventHandler<string>? DestinationChanged;

    public event EventHandler<bool>? LoginRequested;

    public event EventHandler? ChangePasswordRequested;

    public ServerConnectionState ConnectionState => _connectionState;

    public string ConnectionStatus =>
        _localizationService.Format(
            _connectionStatusKey,
            _connectionStatusArguments);

    public string CurrentCultureName => _localizationService.CurrentCultureName;

    public FlowDirection LayoutDirection => _localizationService.FlowDirection;

    public XmlLanguage UiLanguage =>
        XmlLanguage.GetLanguage(_localizationService.CurrentCultureName);

    public ICommand SetCultureCommand { get; }

    public string SelectedDestination { get; private set; } = "Home";

    public ICommand NavigateCommand { get; }

    public ICommand SignInCommand { get; }

    public ICommand ChangePasswordCommand => _changePasswordCommand;

    public IAsyncRelayCommand SignOutCommand => _signOutCommand;

    public bool IsAuthenticated => _authenticatedUser is not null;

    public bool CanSignIn => !IsAuthenticated;

    public bool CanSignOut => IsAuthenticated;

    public bool CanChangePassword
    {
        get => IsAuthenticated;
    }

    public string HomeRoleName =>
        _localizationService.GetString(_homeRoleProfile.RoleResourceKey);

    public string HomeTitle =>
        _localizationService.GetString(_homeRoleProfile.TitleResourceKey);

    public string HomeDescription =>
        _localizationService.GetString(_homeRoleProfile.DescriptionResourceKey);

    public IReadOnlyList<string> HomeHighlights =>
        _homeRoleProfile.HighlightResourceKeys
            .Select(_localizationService.GetString)
            .ToArray();

    public string AuthenticatedDisplayName =>
        _authenticatedUser?.DisplayName ?? _localizationService.GetString("ShellHomeUnauthenticatedDisplay");

    public bool ShowAccountingQuickActions =>
        _homeRoleProfile.Persona is HomePersona.Accountant or HomePersona.Administrator or HomePersona.General;

    public bool ShowApprovalQuickActions =>
        _homeRoleProfile.Persona is HomePersona.ReviewerAuditor or HomePersona.Administrator;

    public bool ShowAdminQuickActions =>
        _homeRoleProfile.Persona is HomePersona.Administrator or HomePersona.Support;

    public bool CanViewJournals =>
        HasAnyPermission(
            PermissionKeys.JournalView,
            PermissionKeys.JournalCreate,
            PermissionKeys.JournalEditDraft,
            PermissionKeys.JournalPost);

    public bool CanViewVouchers =>
        HasAnyPermission(
            PermissionKeys.ReceiptCreate,
            PermissionKeys.ReceiptPost,
            PermissionKeys.ReceiptPrint,
            PermissionKeys.PaymentCreate,
            PermissionKeys.PaymentPost,
            PermissionKeys.PaymentPrint);

    public bool CanViewPurchasing =>
        HasAnyPermission(
            PermissionKeys.PurchasingView,
            PermissionKeys.SupplierDocumentsManage,
            PermissionKeys.SupplierDocumentsPost,
            PermissionKeys.PayablesReportsView);

    public bool CanViewChartOfAccounts =>
        HasAnyPermission(
            PermissionKeys.AccountsView,
            PermissionKeys.AccountsCreate,
            PermissionKeys.AccountsEdit);

    public bool CanViewParties =>
        HasAnyPermission(
            PermissionKeys.PartiesView,
            PermissionKeys.PartiesCreate,
            PermissionKeys.PartiesEdit);

    public bool CanViewDimensions =>
        HasAnyPermission(
            PermissionKeys.DimensionsView,
            PermissionKeys.DimensionsManage);

    public bool CanViewTax =>
        HasAnyPermission(
            PermissionKeys.TaxReportsView,
            PermissionKeys.TaxPeriodsManage,
            PermissionKeys.TaxActivationManage,
            PermissionKeys.TaxDocumentsPost);

    public bool CanViewFx =>
        HasAnyPermission(
            PermissionKeys.CurrenciesView,
            PermissionKeys.CurrenciesManage,
            PermissionKeys.FxRevaluationView,
            PermissionKeys.FxRevaluationPost);

    public bool CanViewApprovals =>
        HasAnyPermission(
            PermissionKeys.WorkflowView,
            PermissionKeys.WorkflowSubmit,
            PermissionKeys.WorkflowDecide,
            PermissionKeys.WorkflowApproveSupervisor,
            PermissionKeys.WorkflowApproveManager,
            PermissionKeys.WorkflowOverride,
            PermissionKeys.WorkflowDelegate,
            PermissionKeys.WorkflowManagePolicies);

    public bool CanViewFiscalPeriods =>
        HasAnyPermission(
            PermissionKeys.PeriodsLock,
            PermissionKeys.PeriodsReopen,
            PermissionKeys.ClosingView,
            PermissionKeys.SettingsManage);

    public bool CanViewAudit =>
        HasAnyPermission(PermissionKeys.AuditView);

    public bool CanViewCompanySettings =>
        HasAnyPermission(PermissionKeys.SettingsManage);

    public bool CanViewCustomerDocuments =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.SalesDocumentsView, StringComparer.Ordinal);

    public bool CanViewReceivablesAging =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.SalesAgingView, StringComparer.Ordinal);

    public bool CanViewEInvoicing =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.EInvoicingView, StringComparer.Ordinal);

    public bool CanViewTreasury =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.TreasuryView, StringComparer.Ordinal);

    public bool CanViewInventory =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.InventoryView, StringComparer.Ordinal);

    public bool CanViewFixedAssets =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.FixedAssetsView, StringComparer.Ordinal);

    public bool CanViewPeriodClose =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.ClosingView, StringComparer.Ordinal);

    public bool CanViewIfrsReadiness =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.IfrsView, StringComparer.Ordinal);

    public bool CanViewFinancialStatements =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.ReportsView, StringComparer.Ordinal);

    public bool CanViewBudgeting =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.BudgetingView, StringComparer.Ordinal);

    public bool CanViewPayroll =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.PayrollView, StringComparer.Ordinal);

    public bool CanViewCompliance =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.ComplianceView, StringComparer.Ordinal) ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.AuditView, StringComparer.Ordinal);

    public bool CanViewAnalytics =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.AnalyticsView, StringComparer.Ordinal) ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.ReportsView, StringComparer.Ordinal);

    public bool CanViewOperations =>
        _authenticatedUser is null ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.OperationsView, StringComparer.Ordinal) ||
        _authenticatedUser.Permissions.Contains(PermissionKeys.SettingsManage, StringComparer.Ordinal);

    public void ApplyAuthenticatedUser(AuthenticatedUserResponse? user)
    {
        _authenticatedUser = user;
        _homeRoleProfile = _homeRoleProfileResolver.Resolve(user);
        OnPropertyChanged(nameof(IsAuthenticated));
        OnPropertyChanged(nameof(CanSignIn));
        OnPropertyChanged(nameof(CanSignOut));
        OnPropertyChanged(nameof(CanChangePassword));
        OnPropertyChanged(nameof(AuthenticatedDisplayName));
        _changePasswordCommand.NotifyCanExecuteChanged();
        _signOutCommand.NotifyCanExecuteChanged();
        RaiseHomeProfileChanged();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var result = await _serverHealthClient.ProbeAsync(cancellationToken);
        if (result.IsReachable && result.Compatibility.IsCompatible)
        {
            SetConnectionStatus(
                ServerConnectionState.Compatible,
                "ShellConnectionCompatible");
        }
        else if (result.IsReachable && result.RequiresAuthentication)
        {
            SetConnectionStatus(
                ServerConnectionState.AuthenticationRequired,
                "ShellConnectionAuthenticationRequired");
            if (!IsAuthenticated)
            {
                LoginRequested?.Invoke(this, false);
            }
        }
        else if (result.IsReachable)
        {
            SetConnectionStatus(
                ServerConnectionState.Incompatible,
                "ShellConnectionIncompatible",
                result.Compatibility.Message);
        }
        else
        {
            SetConnectionStatus(
                ServerConnectionState.Unreachable,
                "ShellConnectionUnavailable");
        }
    }

    public async Task CompleteLoginAsync(
        AuthenticatedUserResponse user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ApplyAuthenticatedUser(user);
        await InitializeAsync(cancellationToken);
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        if (_authenticationApiClient is not null)
        {
            try
            {
                await _authenticationApiClient.LogoutAsync(cancellationToken);
            }
            catch (AuthenticationApiException)
            {
                // Local session is already cleared in AuthenticationApiClient.
            }
            catch (HttpRequestException)
            {
                // Local session is already cleared in AuthenticationApiClient.
            }
        }
        else
        {
            _authSessionStore?.ClearSession(expired: false);
        }

        ApplyAuthenticatedUser(null);
        SetConnectionStatus(
            ServerConnectionState.AuthenticationRequired,
            "ShellConnectionSignedOut");
    }

    public void CompletePasswordChange()
    {
        ApplyAuthenticatedUser(null);
        SetConnectionStatus(
            ServerConnectionState.AuthenticationRequired,
            "ShellConnectionPasswordChangedSignInRequired");
        LoginRequested?.Invoke(this, false);
    }

    private void RequestSignIn() =>
        LoginRequested?.Invoke(this, false);

    private void RequestChangePassword()
    {
        if (CanChangePassword)
        {
            ChangePasswordRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        var currentUser = _authSessionStore?.CurrentUser;
        if (!Equals(_authenticatedUser, currentUser))
        {
            ApplyAuthenticatedUser(currentUser);
        }
    }

    private void OnSessionExpired(object? sender, EventArgs e)
    {
        ApplyAuthenticatedUser(null);
        SetConnectionStatus(
            ServerConnectionState.AuthenticationRequired,
            "ShellConnectionSessionExpired");
        LoginRequested?.Invoke(this, true);
    }

    private void Navigate(string? destination)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            return;
        }

        var normalized = destination.Trim();
        if ((string.Equals(normalized, "Journals", StringComparison.Ordinal) && !CanViewJournals) ||
            (string.Equals(normalized, "Receipts", StringComparison.Ordinal) && !CanViewVouchers) ||
            (string.Equals(normalized, "Payments", StringComparison.Ordinal) && !CanViewVouchers) ||
            (string.Equals(normalized, "SupplierDocuments", StringComparison.Ordinal) && !CanViewPurchasing) ||
            (string.Equals(normalized, "PayablesAging", StringComparison.Ordinal) && !CanViewPurchasing) ||
            (string.Equals(normalized, "ChartOfAccounts", StringComparison.Ordinal) && !CanViewChartOfAccounts) ||
            (string.Equals(normalized, "Parties", StringComparison.Ordinal) && !CanViewParties) ||
            (string.Equals(normalized, "Dimensions", StringComparison.Ordinal) && !CanViewDimensions) ||
            (string.Equals(normalized, "TaxAdministration", StringComparison.Ordinal) && !CanViewTax) ||
            (string.Equals(normalized, "FxAdministration", StringComparison.Ordinal) && !CanViewFx) ||
            (string.Equals(normalized, "Approvals", StringComparison.Ordinal) && !CanViewApprovals) ||
            (string.Equals(normalized, "FiscalPeriods", StringComparison.Ordinal) && !CanViewFiscalPeriods) ||
            (string.Equals(normalized, "Audit", StringComparison.Ordinal) && !CanViewAudit) ||
            (string.Equals(normalized, "CompanySettings", StringComparison.Ordinal) && !CanViewCompanySettings) ||
            (string.Equals(normalized, "CustomerDocuments", StringComparison.Ordinal) && !CanViewCustomerDocuments) ||
            (string.Equals(normalized, "ReceivablesAging", StringComparison.Ordinal) && !CanViewReceivablesAging) ||
            (string.Equals(normalized, "EInvoicing", StringComparison.Ordinal) && !CanViewEInvoicing) ||
            (string.Equals(normalized, "Treasury", StringComparison.Ordinal) && !CanViewTreasury) ||
            (string.Equals(normalized, "Inventory", StringComparison.Ordinal) && !CanViewInventory) ||
            (string.Equals(normalized, "FixedAssets", StringComparison.Ordinal) && !CanViewFixedAssets) ||
            (string.Equals(normalized, "PeriodClose", StringComparison.Ordinal) && !CanViewPeriodClose) ||
            (string.Equals(normalized, "IfrsReadiness", StringComparison.Ordinal) && !CanViewIfrsReadiness) ||
            (string.Equals(normalized, "FinancialStatements", StringComparison.Ordinal) && !CanViewFinancialStatements) ||
            (string.Equals(normalized, "Budgeting", StringComparison.Ordinal) && !CanViewBudgeting) ||
            (string.Equals(normalized, "Payroll", StringComparison.Ordinal) && !CanViewPayroll) ||
            (string.Equals(normalized, "Compliance", StringComparison.Ordinal) && !CanViewCompliance) ||
            (string.Equals(normalized, "Analytics", StringComparison.Ordinal) && !CanViewAnalytics) ||
            (string.Equals(normalized, "Operations", StringComparison.Ordinal) && !CanViewOperations))
        {
            return;
        }

        if (string.Equals(SelectedDestination, normalized, StringComparison.Ordinal))
        {
            return;
        }

        SelectedDestination = normalized;
        OnPropertyChanged(nameof(SelectedDestination));
        DestinationChanged?.Invoke(this, normalized);
    }

    private void SetConnectionStatus(
        ServerConnectionState state,
        string key,
        params object?[] arguments)
    {
        var stateChanged = _connectionState != state;
        _connectionState = state;
        _connectionStatusKey = key;
        _connectionStatusArguments = arguments;
        if (stateChanged)
        {
            OnPropertyChanged(nameof(ConnectionState));
        }

        OnPropertyChanged(nameof(ConnectionStatus));
    }

    private void RaiseHomeProfileChanged()
    {
        OnPropertyChanged(nameof(HomeRoleName));
        OnPropertyChanged(nameof(HomeTitle));
        OnPropertyChanged(nameof(HomeDescription));
        OnPropertyChanged(nameof(HomeHighlights));
        OnPropertyChanged(nameof(AuthenticatedDisplayName));
        OnPropertyChanged(nameof(ShowAccountingQuickActions));
        OnPropertyChanged(nameof(ShowApprovalQuickActions));
        OnPropertyChanged(nameof(ShowAdminQuickActions));
        OnPropertyChanged(nameof(CanViewJournals));
        OnPropertyChanged(nameof(CanViewVouchers));
        OnPropertyChanged(nameof(CanViewPurchasing));
        OnPropertyChanged(nameof(CanViewChartOfAccounts));
        OnPropertyChanged(nameof(CanViewParties));
        OnPropertyChanged(nameof(CanViewDimensions));
        OnPropertyChanged(nameof(CanViewTax));
        OnPropertyChanged(nameof(CanViewFx));
        OnPropertyChanged(nameof(CanViewApprovals));
        OnPropertyChanged(nameof(CanViewFiscalPeriods));
        OnPropertyChanged(nameof(CanViewAudit));
        OnPropertyChanged(nameof(CanViewCompanySettings));
        OnPropertyChanged(nameof(CanViewCustomerDocuments));
        OnPropertyChanged(nameof(CanViewReceivablesAging));
        OnPropertyChanged(nameof(CanViewEInvoicing));
        OnPropertyChanged(nameof(CanViewTreasury));
        OnPropertyChanged(nameof(CanViewInventory));
        OnPropertyChanged(nameof(CanViewFixedAssets));
        OnPropertyChanged(nameof(CanViewPeriodClose));
        OnPropertyChanged(nameof(CanViewIfrsReadiness));
        OnPropertyChanged(nameof(CanViewFinancialStatements));
        OnPropertyChanged(nameof(CanViewBudgeting));
        OnPropertyChanged(nameof(CanViewPayroll));
        OnPropertyChanged(nameof(CanViewCompliance));
        OnPropertyChanged(nameof(CanViewAnalytics));
        OnPropertyChanged(nameof(CanViewOperations));
    }

    private bool HasAnyPermission(params string[] permissions)
    {
        if (_authenticatedUser is null)
        {
            return true;
        }

        foreach (var permission in permissions)
        {
            if (_authenticatedUser.Permissions.Contains(permission, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private void SetCulture(string? cultureName)
    {
        if (cultureName is null)
        {
            return;
        }

        _localizationService.SetCulture(cultureName);
    }
}
