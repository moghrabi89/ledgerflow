using System.Globalization;
using System.Net.Http;
using System.Windows;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;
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
        builder.Services.AddSingleton<NavigationService>();
        builder.Services.AddSingleton<HomeRoleProfileResolver>();
        builder.Services.AddTransient<IPrintDialogAdapter, WpfPrintDialogAdapter>();
        builder.Services.AddTransient<PhysicalPrinterService>();
        builder.Services.AddSingleton<IFixedDocumentPdfExporter, FixedDocumentPdfExporter>();
        builder.Services.AddSingleton<IOutputDeliveryAuditApiClient, OutputDeliveryAuditApiClient>();
        builder.Services.AddTransient<OutputDeliveryWorkflow>();
        builder.Services.AddSingleton<IAccountsApiClient, AccountsApiClient>();
        builder.Services.AddSingleton<ChartOfAccountsViewModel>();
        builder.Services.AddSingleton<IPartiesApiClient, PartiesApiClient>();
        builder.Services.AddSingleton<PartiesViewModel>();
        builder.Services.AddSingleton<IOrganizationalDimensionsApiClient, OrganizationalDimensionsApiClient>();
        builder.Services.AddSingleton<DimensionsViewModel>();
        builder.Services.AddSingleton<IFiscalPeriodsApiClient, FiscalPeriodsApiClient>();
        builder.Services.AddSingleton<FiscalPeriodsViewModel>();
        builder.Services.AddSingleton<IAuditViewerApiClient, AuditViewerApiClient>();
        builder.Services.AddSingleton<AuditViewerViewModel>();
        builder.Services.AddSingleton<ICompanySettingsApiClient, CompanySettingsApiClient>();
        builder.Services.AddSingleton<CompanySettingsViewModel>();
        builder.Services.AddSingleton<IFxAdministrationApiClient, FxAdministrationApiClient>();
        builder.Services.AddSingleton<FxAdministrationViewModel>();
        builder.Services.AddSingleton<ITaxAdministrationApiClient, TaxAdministrationApiClient>();
        builder.Services.AddSingleton<TaxAdministrationViewModel>();
        builder.Services.AddSingleton<IPurchasingApiClient, PurchasingApiClient>();
        builder.Services.AddSingleton<PayablesAgingViewModel>();
        builder.Services.AddSingleton<ISalesApiClient, SalesApiClient>();
        builder.Services.AddSingleton<CustomerDocumentWorkspaceViewModel>();
        builder.Services.AddSingleton<ReceivablesAgingViewModel>();
        builder.Services.AddSingleton<IJournalsApiClient, JournalsApiClient>();
        builder.Services.AddSingleton<IDocumentEvidenceApiClient, DocumentEvidenceApiClient>();
        builder.Services.AddSingleton<JournalWorkspaceViewModel>();
        builder.Services.AddSingleton<SupplierDocumentWorkspaceViewModel>();
        builder.Services.AddSingleton<IWorkflowApiClient, WorkflowApiClient>();
        builder.Services.AddSingleton<WorkflowInboxViewModel>();
        builder.Services.AddSingleton<IReceiptsApiClient, ReceiptsApiClient>();
        builder.Services.AddSingleton<ReceiptWorkspaceViewModel>();
        builder.Services.AddSingleton<IPaymentsApiClient, PaymentsApiClient>();
        builder.Services.AddSingleton<PaymentWorkspaceViewModel>();
        builder.Services.AddSingleton<ITreasuryApiClient, TreasuryApiClient>();
        builder.Services.AddSingleton<TreasuryWorkspaceViewModel>();
        builder.Services.AddSingleton<IInventoryApiClient, InventoryApiClient>();
        builder.Services.AddSingleton<InventoryWorkspaceViewModel>();
        builder.Services.AddSingleton<IFixedAssetsApiClient, FixedAssetsApiClient>();
        builder.Services.AddSingleton<FixedAssetsWorkspaceViewModel>();
        builder.Services.AddSingleton<IPeriodCloseApiClient, PeriodCloseApiClient>();
        builder.Services.AddSingleton<PeriodCloseWorkspaceViewModel>();
        builder.Services.AddSingleton<IIfrsReadinessApiClient, IfrsReadinessApiClient>();
        builder.Services.AddSingleton<IfrsReadinessWorkspaceViewModel>();
        builder.Services.AddSingleton<IFinancialStatementsApiClient, FinancialStatementsApiClient>();
        builder.Services.AddSingleton<FinancialStatementsWorkspaceViewModel>();
        builder.Services.AddSingleton<IBudgetingApiClient, BudgetingApiClient>();
        builder.Services.AddSingleton<BudgetingWorkspaceViewModel>();
        builder.Services.AddSingleton<IPayrollApiClient, PayrollApiClient>();
        builder.Services.AddSingleton<PayrollViewModel>();
        builder.Services.AddSingleton<IComplianceApiClient, ComplianceApiClient>();
        builder.Services.AddSingleton<ComplianceViewModel>();
        builder.Services.AddSingleton<IAnalyticsApiClient, AnalyticsApiClient>();
        builder.Services.AddSingleton<AnalyticsWorkspaceViewModel>();
        builder.Services.AddSingleton<IEnterpriseOperationsApiClient, EnterpriseOperationsApiClient>();
        builder.Services.AddSingleton<EnterpriseOperationsWorkspaceViewModel>();
        builder.Services.AddSingleton<IEInvoicingApiClient, EInvoicingApiClient>();
        builder.Services.AddSingleton<EInvoicingDashboardViewModel>();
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
