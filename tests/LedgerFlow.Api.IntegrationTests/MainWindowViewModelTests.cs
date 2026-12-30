using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public async Task CompatibleReachableServerProducesConnectedState()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Connected / compatible", viewModel.ConnectionStatus);
    }

    [Fact]
    public async Task IncompatibleServerProducesExplicitIncompatibleState()
    {
        var viewModel = CreateViewModel(ServerMode.Incompatible);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.StartsWith(
            "Incompatible:",
            viewModel.ConnectionStatus,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnreachableServerProducesExplicitUnavailableState()
    {
        var viewModel = CreateViewModel(ServerMode.Unreachable);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.StartsWith(
            "Unavailable:",
            viewModel.ConnectionStatus,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeCultureChangeUpdatesShellDirection()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);

        viewModel.SetCultureCommand.Execute("ar-JO");

        Assert.Equal("ar-JO", viewModel.CurrentCultureName);
        Assert.Equal(FlowDirection.RightToLeft, viewModel.LayoutDirection);
        Assert.Equal(
            "ar-JO",
            viewModel.UiLanguage.IetfLanguageTag,
            ignoreCase: true);

        viewModel.SetCultureCommand.Execute("en-US");

        Assert.Equal("en-US", viewModel.CurrentCultureName);
        Assert.Equal(FlowDirection.LeftToRight, viewModel.LayoutDirection);
        Assert.Equal(
            "en-US",
            viewModel.UiLanguage.IetfLanguageTag,
            ignoreCase: true);
    }


    [Fact]
    public void AuthenticatedPermissionsDriveLocalizedHomePersonaWithoutGrantingAuthority()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);
        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                12,
                "accountant",
                "Accounting User",
                [PermissionKeys.JournalCreate]));

        Assert.Equal("Accounting User", viewModel.AuthenticatedDisplayName);
        Assert.Equal("Accountant", viewModel.HomeRoleName);
        Assert.Equal("Accounting operations home", viewModel.HomeTitle);
        Assert.NotEmpty(viewModel.HomeHighlights);

        viewModel.SetCultureCommand.Execute("ar-JO");

        Assert.Equal("محاسب", viewModel.HomeRoleName);
        Assert.Equal("الصفحة الرئيسية للعمليات المحاسبية", viewModel.HomeTitle);
        Assert.All(viewModel.HomeHighlights, value => Assert.NotEmpty(value));
    }

    [Fact]
    public async Task ConnectionStateTracksCompatibleIncompatibleAndUnreachableOutcomes()
    {
        var compatible = CreateViewModel(ServerMode.Compatible);
        Assert.Equal(ServerConnectionState.NotChecked, compatible.ConnectionState);
        await compatible.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ServerConnectionState.Compatible, compatible.ConnectionState);

        var incompatible = CreateViewModel(ServerMode.Incompatible);
        await incompatible.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ServerConnectionState.Incompatible, incompatible.ConnectionState);

        var unreachable = CreateViewModel(ServerMode.Unreachable);
        await unreachable.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ServerConnectionState.Unreachable, unreachable.ConnectionState);
    }

    [Fact]
    public void NavigateCommandUpdatesSelectedDestinationAndIgnoresBlankValues()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);
        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                10,
                "accountant",
                "Accountant User",
                [PermissionKeys.JournalView]));
        var changedDestinations = new List<string>();
        viewModel.DestinationChanged += (_, destination) => changedDestinations.Add(destination);

        Assert.Equal("Home", viewModel.SelectedDestination);

        viewModel.NavigateCommand.Execute("Journals");
        Assert.Equal("Journals", viewModel.SelectedDestination);
        Assert.Single(changedDestinations, "Journals");

        viewModel.NavigateCommand.Execute(null);
        viewModel.NavigateCommand.Execute(string.Empty);
        viewModel.NavigateCommand.Execute("   ");
        Assert.Equal("Journals", viewModel.SelectedDestination);
        Assert.Single(changedDestinations);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankDestinationIsRejectedWithoutChangingCurrentDestination(string? destination)
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);
        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                10,
                "accountant",
                "Accountant User",
                [PermissionKeys.JournalView]));
        viewModel.NavigateCommand.Execute("Journals");

        viewModel.NavigateCommand.Execute(destination);

        Assert.Equal("Journals", viewModel.SelectedDestination);
    }

    [Fact]
    public void UnknownDestinationIsRejectedWithoutChangingCurrentDestination()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);
        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                10,
                "accountant",
                "Accountant User",
                [PermissionKeys.JournalView]));

        viewModel.NavigateCommand.Execute("UnsupportedModule");

        Assert.Equal("Home", viewModel.SelectedDestination);
    }

    [Fact]
    public void UnauthenticatedStateFailsClosedAndBlocksProtectedDestinations()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);

        Assert.False(viewModel.IsAuthenticated);
        Assert.False(viewModel.CanViewJournals);
        Assert.False(viewModel.CanViewVouchers);
        Assert.False(viewModel.CanViewPurchasing);
        Assert.False(viewModel.CanViewChartOfAccounts);
        Assert.False(viewModel.CanViewParties);
        Assert.False(viewModel.CanViewDimensions);
        Assert.False(viewModel.CanViewTax);
        Assert.False(viewModel.CanViewFx);
        Assert.False(viewModel.CanViewApprovals);
        Assert.False(viewModel.CanViewFiscalPeriods);
        Assert.False(viewModel.CanViewAudit);
        Assert.False(viewModel.CanViewCompanySettings);
        Assert.False(viewModel.CanViewCustomerDocuments);
        Assert.False(viewModel.CanViewReceivablesAging);
        Assert.False(viewModel.CanViewEInvoicing);
        Assert.False(viewModel.CanViewTreasury);
        Assert.False(viewModel.CanViewInventory);
        Assert.False(viewModel.CanViewFixedAssets);
        Assert.False(viewModel.CanViewPeriodClose);
        Assert.False(viewModel.CanViewIfrsReadiness);
        Assert.False(viewModel.CanViewFinancialStatements);
        Assert.False(viewModel.CanViewBudgeting);
        Assert.False(viewModel.CanViewPayroll);
        Assert.False(viewModel.CanViewCompliance);
        Assert.False(viewModel.CanViewAnalytics);
        Assert.False(viewModel.CanViewOperations);
        Assert.False(viewModel.CanViewSecurityAdministration);
        Assert.False(viewModel.CanViewLedgerReports);
        Assert.False(viewModel.CanViewPrivacyGovernance);
        Assert.False(viewModel.CanViewIntegrationPlatform);

        var destinations = new[]
        {
            "Journals", "Receipts", "Payments", "SupplierDocuments", "PayablesAging",
            "ChartOfAccounts", "Parties", "Dimensions", "TaxAdministration", "FxAdministration",
            "Approvals", "FiscalPeriods", "Audit", "CompanySettings", "CustomerDocuments",
            "ReceivablesAging", "EInvoicing", "Treasury", "Inventory", "FixedAssets",
            "PeriodClose", "IfrsReadiness", "FinancialStatements", "Budgeting",
            "Payroll", "Compliance", "Analytics", "Operations",
            "SecurityAdministration", "LedgerReports", "PrivacyGovernance", "IntegrationPlatform"
        };

        foreach (var destination in destinations)
        {
            viewModel.NavigateCommand.Execute(destination);
            Assert.Equal("Home", viewModel.SelectedDestination);
        }

        // Home remains allowed even when unauthenticated.
        viewModel.NavigateCommand.Execute("Home");
        Assert.Equal("Home", viewModel.SelectedDestination);
    }

    [Theory]
    [InlineData("ChartOfAccounts", PermissionKeys.AccountsView)]
    [InlineData("Parties", PermissionKeys.PartiesView)]
    [InlineData("FiscalPeriods", PermissionKeys.ClosingView)]
    [InlineData("Audit", PermissionKeys.AuditView)]
    [InlineData("CompanySettings", PermissionKeys.SettingsManage)]
    [InlineData("Journals", PermissionKeys.JournalView)]
    [InlineData("Receipts", PermissionKeys.ReceiptCreate)]
    [InlineData("Payments", PermissionKeys.PaymentCreate)]
    [InlineData("SecurityAdministration", PermissionKeys.UsersManage)]
    [InlineData("SecurityAdministration", PermissionKeys.RolesManage)]
    [InlineData("LedgerReports", PermissionKeys.ReportsView)]
    [InlineData("PrivacyGovernance", PermissionKeys.PrivacyGovernanceView)]
    [InlineData("PrivacyGovernance", PermissionKeys.PrivacyRequestsView)]
    [InlineData("IntegrationPlatform", PermissionKeys.SettingsManage)]
    public void KnownPermittedDestinationUpdatesNavigationState(string destination, string permission)
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);
        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                10,
                "user",
                "Permitted User",
                [permission]));

        viewModel.NavigateCommand.Execute(destination);

        Assert.Equal(destination, viewModel.SelectedDestination);
    }

    [Fact]
    public async Task SignOutAndSessionExpiryResetDestinationToHomeAndRaiseSessionCleared()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new AuthSessionStore();
        var client = new HttpClient(new ServerHandler(ServerMode.Compatible))
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var viewModel = new MainWindowViewModel(
            new ServerHealthClient(client),
            new LocalizationService("en-US"),
            authSessionStore: store);

        var sessionClearedCount = 0;
        var changedDestinations = new List<string>();
        viewModel.SessionCleared += (_, _) => sessionClearedCount++;
        viewModel.DestinationChanged += (_, destination) => changedDestinations.Add(destination);

        var user = new AuthenticatedUserResponse(
            15,
            "accountant",
            "Accountant User",
            [PermissionKeys.JournalView]);

        // 1. Explicit sign-out resets destination to Home and raises SessionCleared.
        store.SetSession("token-1", DateTimeOffset.UtcNow.AddHours(1), user);
        viewModel.NavigateCommand.Execute("Journals");
        Assert.Equal("Journals", viewModel.SelectedDestination);

        await viewModel.SignOutAsync(cancellationToken);

        Assert.Equal("Home", viewModel.SelectedDestination);
        Assert.Equal(1, sessionClearedCount);
        Assert.Equal("Home", changedDestinations[^1]);
        Assert.False(viewModel.CanViewJournals);

        // 2. Session expiry resets destination to Home and raises SessionCleared.
        store.SetSession("token-2", DateTimeOffset.UtcNow.AddHours(1), user);
        viewModel.NavigateCommand.Execute("Journals");
        Assert.Equal("Journals", viewModel.SelectedDestination);

        store.ClearSession(expired: true);

        Assert.Equal("Home", viewModel.SelectedDestination);
        Assert.Equal(2, sessionClearedCount);
        Assert.Equal("Home", changedDestinations[^1]);
        Assert.False(viewModel.CanViewJournals);

        // 3. CompletePasswordChange resets destination to Home and raises SessionCleared.
        viewModel.ApplyAuthenticatedUser(user);
        viewModel.NavigateCommand.Execute("Journals");
        Assert.Equal("Journals", viewModel.SelectedDestination);

        viewModel.CompletePasswordChange();

        Assert.Equal("Home", viewModel.SelectedDestination);
        Assert.Equal(3, sessionClearedCount);
        Assert.Equal("Home", changedDestinations[^1]);
        Assert.False(viewModel.CanViewJournals);
    }

    [Fact]
    public void QuickActionVisibilityFollowsAuthenticatedHomePersona()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);

        Assert.True(viewModel.ShowAccountingQuickActions);
        Assert.False(viewModel.ShowApprovalQuickActions);
        Assert.False(viewModel.ShowAdminQuickActions);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                10,
                "accountant",
                "Accountant User",
                [PermissionKeys.JournalCreate]));
        Assert.True(viewModel.ShowAccountingQuickActions);
        Assert.False(viewModel.ShowApprovalQuickActions);
        Assert.False(viewModel.ShowAdminQuickActions);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                11,
                "reviewer",
                "Reviewer User",
                [PermissionKeys.WorkflowDecide]));
        Assert.False(viewModel.ShowAccountingQuickActions);
        Assert.True(viewModel.ShowApprovalQuickActions);
        Assert.False(viewModel.ShowAdminQuickActions);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                12,
                "admin",
                "Admin User",
                [PermissionKeys.SettingsManage]));
        Assert.True(viewModel.ShowAccountingQuickActions);
        Assert.True(viewModel.ShowApprovalQuickActions);
        Assert.True(viewModel.ShowAdminQuickActions);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                13,
                "support",
                "Support User",
                []));
        Assert.False(viewModel.ShowAccountingQuickActions);
        Assert.False(viewModel.ShowApprovalQuickActions);
        Assert.True(viewModel.ShowAdminQuickActions);
    }

    [Fact]
    public void SalesNavigationRespectsSalesDocumentAndAgingPermissions()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);
        Assert.False(viewModel.CanViewCustomerDocuments);
        Assert.False(viewModel.CanViewReceivablesAging);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                20,
                "ar-clerk",
                "AR Clerk",
                [PermissionKeys.SalesDocumentsView]));

        Assert.True(viewModel.CanViewCustomerDocuments);
        Assert.False(viewModel.CanViewReceivablesAging);

        viewModel.NavigateCommand.Execute("ReceivablesAging");
        Assert.Equal("Home", viewModel.SelectedDestination);

        viewModel.NavigateCommand.Execute("CustomerDocuments");
        Assert.Equal("CustomerDocuments", viewModel.SelectedDestination);
    }

    [Fact]
    public void Wave2EWorkspacePermissionsControlVisibilityAndNavigation()
    {
        var viewModel = CreateViewModel(ServerMode.Compatible);

        Assert.False(viewModel.CanViewSecurityAdministration);
        Assert.False(viewModel.CanViewLedgerReports);
        Assert.False(viewModel.CanViewPrivacyGovernance);
        Assert.False(viewModel.CanViewIntegrationPlatform);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                30,
                "sec-admin",
                "Security Admin",
                [PermissionKeys.UsersManage]));
        Assert.True(viewModel.CanViewSecurityAdministration);
        Assert.False(viewModel.CanViewLedgerReports);
        Assert.False(viewModel.CanViewPrivacyGovernance);
        Assert.False(viewModel.CanViewIntegrationPlatform);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                31,
                "role-admin",
                "Role Admin",
                [PermissionKeys.RolesManage]));
        Assert.True(viewModel.CanViewSecurityAdministration);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                32,
                "reporter",
                "Ledger Reporter",
                [PermissionKeys.ReportsView]));
        Assert.True(viewModel.CanViewLedgerReports);
        Assert.False(viewModel.CanViewSecurityAdministration);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                33,
                "privacy-officer",
                "Privacy Officer",
                [PermissionKeys.PrivacyGovernanceView]));
        Assert.True(viewModel.CanViewPrivacyGovernance);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                34,
                "privacy-reviewer",
                "Privacy Reviewer",
                [PermissionKeys.PrivacyRequestsView]));
        Assert.True(viewModel.CanViewPrivacyGovernance);

        viewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                35,
                "integrator",
                "Platform Admin",
                [PermissionKeys.SettingsManage]));
        Assert.True(viewModel.CanViewIntegrationPlatform);
    }

    [Fact]
    public async Task InitializeAsyncShowsAuthenticationRequiredWhenVersionEndpointRequiresSignIn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var viewModel = CreateViewModel(ServerMode.AuthenticationRequired);

        await viewModel.InitializeAsync(cancellationToken);

        Assert.Equal(ServerConnectionState.AuthenticationRequired, viewModel.ConnectionState);
        Assert.Equal("Connected / ready — sign in required", viewModel.ConnectionStatus);

        viewModel.SetCultureCommand.Execute("ar-JO");
        Assert.Equal("متصل وجاهز — يرجى تسجيل الدخول", viewModel.ConnectionStatus);
    }

    private static MainWindowViewModel CreateViewModel(ServerMode mode)
    {
        var client = new HttpClient(new ServerHandler(mode))
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        return new MainWindowViewModel(
            new ServerHealthClient(client),
            new LocalizationService("en-US"));
    }

    private enum ServerMode
    {
        Compatible,
        Incompatible,
        Unreachable,
        AuthenticationRequired
    }

    private sealed class ServerHandler(ServerMode mode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (mode == ServerMode.Unreachable)
            {
                throw new HttpRequestException("Synthetic connection failure.");
            }

            var path = request.RequestUri?.AbsolutePath;
            if (path is "/health/live" or "/health/ready")
            {
                return Task.FromResult(
                    Json(HttpStatusCode.OK, new HealthResponse("Healthy")));
            }

            if (path == "/api/v1/system/version")
            {
                if (mode == ServerMode.AuthenticationRequired)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
                }

                var apiVersion = mode == ServerMode.Incompatible ? "2.0" : "1.0";
                return Task.FromResult(
                    Json(
                        HttpStatusCode.OK,
                        new SystemVersionResponse(
                            "LedgerFlow",
                            apiVersion,
                            "0.1.0",
                            "0.1.0",
                            TestSystemReadinessProbe.SchemaVersion,
                            TestSystemReadinessProbe.SchemaVersion,
                            true,
                            false)));
            }

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(
            HttpStatusCode statusCode,
            T value) =>
            new(statusCode)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(value),
                    Encoding.UTF8,
                    "application/json")
            };
    }
}
