using System.Globalization;
using System.Net.Http;
using System.Windows;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;
using LedgerFlow.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LedgerFlow.Desktop;

public partial class App : System.Windows.Application
{
    private IHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var builder = Host.CreateApplicationBuilder();
        var rawBaseUrl = builder.Configuration["Server:BaseUrl"] ?? ServerBaseUrlPolicy.DefaultBaseUrl;
        var allowInsecureHttp = ServerBaseUrlPolicy.IsInsecureHttpAllowed(
            builder.Configuration,
            builder.Environment.EnvironmentName);
        var baseUri = ServerBaseUrlPolicy.Validate(rawBaseUrl, allowInsecureHttp);
        var defaultCulture =
            builder.Configuration["Localization:DefaultCulture"] ??
            LocalizationService.DefaultCultureName;
        var localizationService = new LocalizationService(defaultCulture);

        ApplyLocalizationResources(localizationService);
        localizationService.CultureChanged += (_, _) =>
            ApplyLocalizationResources(localizationService);

        builder.Services.AddSingleton(localizationService);
        builder.Services.AddSingleton<IAuthSessionStore, AuthSessionStore>();
        builder.Services.AddSingleton(sp =>
        {
            var sessionStore = sp.GetRequiredService<IAuthSessionStore>();
            var handler = new BearerSessionDelegatingHandler(
                sessionStore,
                new HttpClientHandler());
            return new HttpClient(handler, disposeHandler: true)
            {
                BaseAddress = baseUri
            };
        });
        builder.Services.AddSingleton<IAuthenticationApiClient, AuthenticationApiClient>();
        builder.Services.AddSingleton<ServerHealthClient>();
        builder.Services.AddSingleton<HomeRoleProfileResolver>();
        builder.Services.AddTransient<IPrintDialogAdapter, WpfPrintDialogAdapter>();
        builder.Services.AddTransient<PhysicalPrinterService>();
        builder.Services.AddSingleton<IFixedDocumentPdfExporter, FixedDocumentPdfExporter>();
        builder.Services.AddSingleton<IOutputDeliveryAuditApiClient, OutputDeliveryAuditApiClient>();
        builder.Services.AddTransient<OutputDeliveryWorkflow>();
        builder.Services.AddSingleton<IAccountsApiClient, AccountsApiClient>();
        builder.Services.AddTransient<ChartOfAccountsViewModel>();
        builder.Services.AddTransient<ChartOfAccountsView>();
        builder.Services.AddSingleton<IPartiesApiClient, PartiesApiClient>();
        builder.Services.AddTransient<PartiesViewModel>();
        builder.Services.AddTransient<PartiesView>();
        builder.Services.AddSingleton<IOrganizationalDimensionsApiClient, OrganizationalDimensionsApiClient>();
        builder.Services.AddTransient<DimensionsViewModel>();
        builder.Services.AddTransient<DimensionsView>();
        builder.Services.AddSingleton<IFiscalPeriodsApiClient, FiscalPeriodsApiClient>();
        builder.Services.AddTransient<FiscalPeriodsViewModel>();
        builder.Services.AddTransient<FiscalPeriodsView>();
        builder.Services.AddSingleton<IAuditViewerApiClient, AuditViewerApiClient>();
        builder.Services.AddTransient<AuditViewerViewModel>();
        builder.Services.AddTransient<AuditViewerView>();
        builder.Services.AddSingleton<ICompanySettingsApiClient, CompanySettingsApiClient>();
        builder.Services.AddTransient<CompanySettingsViewModel>();
        builder.Services.AddTransient<CompanySettingsView>();
        builder.Services.AddSingleton<IFxAdministrationApiClient, FxAdministrationApiClient>();
        builder.Services.AddTransient<FxAdministrationViewModel>();
        builder.Services.AddTransient<FxAdministrationView>();
        builder.Services.AddSingleton<ITaxAdministrationApiClient, TaxAdministrationApiClient>();
        builder.Services.AddTransient<TaxAdministrationViewModel>();
        builder.Services.AddTransient<TaxAdministrationView>();
        builder.Services.AddSingleton<IPurchasingApiClient, PurchasingApiClient>();
        builder.Services.AddTransient<PayablesAgingViewModel>();
        builder.Services.AddTransient<PayablesAgingView>();
        builder.Services.AddSingleton<ISalesApiClient, SalesApiClient>();
        builder.Services.AddTransient<CustomerDocumentWorkspaceViewModel>();
        builder.Services.AddTransient<CustomerDocumentWorkspaceView>();
        builder.Services.AddTransient<ReceivablesAgingViewModel>();
        builder.Services.AddTransient<ReceivablesAgingView>();
        builder.Services.AddSingleton<IJournalsApiClient, JournalsApiClient>();
        builder.Services.AddSingleton<IDocumentEvidenceApiClient, DocumentEvidenceApiClient>();
        builder.Services.AddTransient<JournalWorkspaceViewModel>();
        builder.Services.AddTransient<JournalWorkspaceView>();
        builder.Services.AddTransient<SupplierDocumentWorkspaceViewModel>();
        builder.Services.AddTransient<SupplierDocumentWorkspaceView>();
        builder.Services.AddSingleton<IWorkflowApiClient, WorkflowApiClient>();
        builder.Services.AddTransient<WorkflowInboxViewModel>();
        builder.Services.AddTransient<WorkflowInboxView>();
        builder.Services.AddSingleton<IReceiptsApiClient, ReceiptsApiClient>();
        builder.Services.AddTransient<ReceiptWorkspaceViewModel>();
        builder.Services.AddTransient<ReceiptWorkspaceView>();
        builder.Services.AddSingleton<IPaymentsApiClient, PaymentsApiClient>();
        builder.Services.AddTransient<PaymentWorkspaceViewModel>();
        builder.Services.AddTransient<PaymentWorkspaceView>();
        builder.Services.AddSingleton<ITreasuryApiClient, TreasuryApiClient>();
        builder.Services.AddTransient<TreasuryWorkspaceViewModel>();
        builder.Services.AddTransient<TreasuryWorkspaceView>();
        builder.Services.AddSingleton<IInventoryApiClient, InventoryApiClient>();
        builder.Services.AddTransient<InventoryWorkspaceViewModel>();
        builder.Services.AddTransient<InventoryWorkspaceView>();
        builder.Services.AddSingleton<IFixedAssetsApiClient, FixedAssetsApiClient>();
        builder.Services.AddTransient<FixedAssetsWorkspaceViewModel>();
        builder.Services.AddTransient<FixedAssetsWorkspaceView>();
        builder.Services.AddSingleton<IPeriodCloseApiClient, PeriodCloseApiClient>();
        builder.Services.AddTransient<PeriodCloseWorkspaceViewModel>();
        builder.Services.AddTransient<PeriodCloseWorkspaceView>();
        builder.Services.AddSingleton<IIfrsReadinessApiClient, IfrsReadinessApiClient>();
        builder.Services.AddTransient<IfrsReadinessWorkspaceViewModel>();
        builder.Services.AddTransient<IfrsReadinessWorkspaceView>();
        builder.Services.AddSingleton<IFinancialStatementsApiClient, FinancialStatementsApiClient>();
        builder.Services.AddTransient<FinancialStatementsWorkspaceViewModel>();
        builder.Services.AddTransient<FinancialStatementsWorkspaceView>();
        builder.Services.AddSingleton<IBudgetingApiClient, BudgetingApiClient>();
        builder.Services.AddTransient<BudgetingWorkspaceViewModel>();
        builder.Services.AddTransient<BudgetingWorkspaceView>();
        builder.Services.AddSingleton<IPayrollApiClient, PayrollApiClient>();
        builder.Services.AddTransient<PayrollViewModel>();
        builder.Services.AddTransient<PayrollView>();
        builder.Services.AddSingleton<IComplianceApiClient, ComplianceApiClient>();
        builder.Services.AddTransient<ComplianceViewModel>();
        builder.Services.AddTransient<ComplianceView>();
        builder.Services.AddSingleton<IAnalyticsApiClient, AnalyticsApiClient>();
        builder.Services.AddTransient<AnalyticsWorkspaceViewModel>();
        builder.Services.AddTransient<AnalyticsWorkspaceView>();
        builder.Services.AddSingleton<IEnterpriseOperationsApiClient, EnterpriseOperationsApiClient>();
        builder.Services.AddTransient<EnterpriseOperationsWorkspaceViewModel>();
        builder.Services.AddTransient<EnterpriseOperationsWorkspaceView>();
        builder.Services.AddSingleton<IEInvoicingApiClient, EInvoicingApiClient>();
        builder.Services.AddTransient<EInvoicingDashboardViewModel>();
        builder.Services.AddTransient<EInvoicingDashboardView>();
        builder.Services.AddSingleton<ISecurityAdministrationApiClient, SecurityAdministrationApiClient>();
        builder.Services.AddTransient<SecurityAdministrationViewModel>();
        builder.Services.AddTransient<SecurityAdministrationView>();
        builder.Services.AddSingleton<ILedgerReportsApiClient, LedgerReportsApiClient>();
        builder.Services.AddTransient<LedgerReportsViewModel>();
        builder.Services.AddTransient<LedgerReportsView>();
        builder.Services.AddSingleton<IPrivacyGovernanceApiClient, PrivacyGovernanceApiClient>();
        builder.Services.AddTransient<PrivacyGovernanceViewModel>();
        builder.Services.AddTransient<PrivacyGovernanceView>();
        builder.Services.AddSingleton<IIntegrationPlatformApiClient, IntegrationPlatformApiClient>();
        builder.Services.AddTransient<IntegrationPlatformViewModel>();
        builder.Services.AddTransient<IntegrationPlatformView>();
        builder.Services.AddSingleton<FinancialOutputPreviewService>();
        builder.Services.AddSingleton<MainWindowViewModel>();
        builder.Services.AddSingleton<MainWindow>();

        _host = builder.Build();
        _host.StartAsync().GetAwaiter().GetResult();

        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();

        var viewModel = _host.Services.GetRequiredService<MainWindowViewModel>();
        _ = InitializeShellAsync(viewModel);
    }

    private static async Task InitializeShellAsync(MainWindowViewModel viewModel)
    {
        try
        {
            await viewModel.InitializeAsync();
        }
        catch (OperationCanceledException)
        {
            // Application is shutting down.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(
                "Desktop shell startup initialization failed: {0}",
                ex);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            _host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            _host.Dispose();
        }

        base.OnExit(e);
    }

    private void ApplyLocalizationResources(LocalizationService localizationService)
    {
        var culture = CultureInfo.GetCultureInfo(localizationService.CurrentCultureName);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        var replacement = new ResourceDictionary
        {
            Source = new Uri(
                localizationService.ResourceDictionaryPath,
                UriKind.RelativeOrAbsolute)
        };

        var dictionaries = Resources.MergedDictionaries;
        for (var index = 0; index < dictionaries.Count; index++)
        {
            if (!IsLocalizationDictionary(dictionaries[index].Source))
            {
                continue;
            }

            dictionaries[index] = replacement;
            return;
        }

        dictionaries.Insert(0, replacement);
    }

    private static bool IsLocalizationDictionary(Uri? source)
    {
        return source is not null &&
               source.OriginalString.Contains(
                   "/Resources/Strings.",
                   StringComparison.Ordinal);
    }
}
