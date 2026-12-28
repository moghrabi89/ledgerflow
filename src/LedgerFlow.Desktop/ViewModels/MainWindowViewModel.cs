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
    private HomeRoleProfile _homeRoleProfile = HomeRoleProfile.General;
    private AuthenticatedUserResponse? _authenticatedUser;
    private ServerConnectionState _connectionState = ServerConnectionState.NotChecked;
    private string _connectionStatusKey = "ShellConnectionNotChecked";
    private object?[] _connectionStatusArguments = [];

    public MainWindowViewModel(
        ServerHealthClient serverHealthClient,
        LocalizationService localizationService,
        HomeRoleProfileResolver? homeRoleProfileResolver = null)
    {
        _serverHealthClient = serverHealthClient;
        _localizationService = localizationService;
        _homeRoleProfileResolver = homeRoleProfileResolver ?? new HomeRoleProfileResolver();
        SetCultureCommand = new RelayCommand<string>(
            SetCulture,
            LocalizationService.IsSupportedCulture);
        NavigateCommand = new RelayCommand<string>(Navigate);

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

    public void ApplyAuthenticatedUser(AuthenticatedUserResponse? user)
    {
        _authenticatedUser = user;
        _homeRoleProfile = _homeRoleProfileResolver.Resolve(user);
        OnPropertyChanged(nameof(AuthenticatedDisplayName));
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

    private void Navigate(string? destination)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            return;
        }

        var normalized = destination.Trim();
        if ((string.Equals(normalized, "CustomerDocuments", StringComparison.Ordinal) && !CanViewCustomerDocuments) ||
            (string.Equals(normalized, "ReceivablesAging", StringComparison.Ordinal) && !CanViewReceivablesAging) ||
            (string.Equals(normalized, "EInvoicing", StringComparison.Ordinal) && !CanViewEInvoicing) ||
            (string.Equals(normalized, "Treasury", StringComparison.Ordinal) && !CanViewTreasury) ||
            (string.Equals(normalized, "Inventory", StringComparison.Ordinal) && !CanViewInventory) ||
            (string.Equals(normalized, "FixedAssets", StringComparison.Ordinal) && !CanViewFixedAssets) ||
            (string.Equals(normalized, "PeriodClose", StringComparison.Ordinal) && !CanViewPeriodClose) ||
            (string.Equals(normalized, "IfrsReadiness", StringComparison.Ordinal) && !CanViewIfrsReadiness) ||
            (string.Equals(normalized, "FinancialStatements", StringComparison.Ordinal) && !CanViewFinancialStatements))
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
        OnPropertyChanged(nameof(CanViewCustomerDocuments));
        OnPropertyChanged(nameof(CanViewReceivablesAging));
        OnPropertyChanged(nameof(CanViewEInvoicing));
        OnPropertyChanged(nameof(CanViewTreasury));
        OnPropertyChanged(nameof(CanViewInventory));
        OnPropertyChanged(nameof(CanViewFixedAssets));
        OnPropertyChanged(nameof(CanViewPeriodClose));
        OnPropertyChanged(nameof(CanViewIfrsReadiness));
        OnPropertyChanged(nameof(CanViewFinancialStatements));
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
