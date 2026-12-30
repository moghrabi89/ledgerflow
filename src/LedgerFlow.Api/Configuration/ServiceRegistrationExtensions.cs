using System.Globalization;
using System.Threading.RateLimiting;
using LedgerFlow.Api.Administration;
using LedgerFlow.Api.EInvoicing;
using LedgerFlow.Api.Integrations;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Administration;
using LedgerFlow.Application.Analytics;
using LedgerFlow.Application.Audit;
using LedgerFlow.Application.Budgeting;
using LedgerFlow.Application.Closing;
using LedgerFlow.Application.Compliance;
using LedgerFlow.Application.Currencies;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.Documents;
using LedgerFlow.Application.EInvoicing;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FinancialStatements;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.FixedAssets;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Ifrs;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Application.Inventory;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Payroll;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Reporting;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Application.Treasury;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Administration;
using LedgerFlow.Infrastructure.Analytics;
using LedgerFlow.Infrastructure.Audit;
using LedgerFlow.Infrastructure.Budgeting;
using LedgerFlow.Infrastructure.Closing;
using LedgerFlow.Infrastructure.Compliance;
using LedgerFlow.Infrastructure.Currencies;
using LedgerFlow.Infrastructure.Dimensions;
using LedgerFlow.Infrastructure.Documents;
using LedgerFlow.Infrastructure.EInvoicing;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.FinancialStatements;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.FixedAssets;
using LedgerFlow.Infrastructure.Foundation;
using LedgerFlow.Infrastructure.Ifrs;
using LedgerFlow.Infrastructure.Integrations;
using LedgerFlow.Infrastructure.Inventory;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Operations;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Payroll;
using LedgerFlow.Infrastructure.Printing;
using LedgerFlow.Infrastructure.Privacy;
using LedgerFlow.Infrastructure.Purchasing;
using LedgerFlow.Infrastructure.Reporting;
using LedgerFlow.Infrastructure.Sales;
using LedgerFlow.Infrastructure.Security;
using LedgerFlow.Infrastructure.Taxes;
using LedgerFlow.Infrastructure.Treasury;
using LedgerFlow.Infrastructure.Vouchers;
using LedgerFlow.Infrastructure.Workflow;
using LedgerFlow.Reporting;
using Microsoft.AspNetCore.HttpOverrides;

namespace LedgerFlow.Api.Configuration;

public static class ServiceRegistrationExtensions
{
    public static IServiceCollection AddLedgerFlowServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var securityOptions = SecurityRuntimeOptions.FromConfiguration(configuration);
        var ledgerFlowConnectionString = configuration.GetConnectionString("LedgerFlow");
        var documentStorageOptions = ReadDocumentStorageOptions(configuration);
        var malwareScannerOptions = ReadMalwareScannerOptions(configuration);
        var documentGovernanceOptions = ReadDocumentGovernanceOptions(configuration);

        services.AddSingleton(securityOptions);
        services.AddSingleton(documentStorageOptions);
        services.AddSingleton(malwareScannerOptions);
        services.AddSingleton(documentGovernanceOptions);
        services.AddSingleton<TimeProvider>(TimeProvider.System);

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders =
                ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        });

        services.AddLedgerFlowRateLimiting(securityOptions);
        services.AddSingleton<ILoginUsernameRateLimiter, LoginUsernameRateLimiter>();

        services.AddSingleton<IPasswordHashService, AspNetPasswordHashService>();
        services.AddSingleton<OpaqueSessionStore>();
        services.AddSingleton<IOpaqueSessionStore>(serviceProvider =>
            serviceProvider.GetRequiredService<OpaqueSessionStore>());

        services.AddSingleton<IUserIdentityStore>(_ =>
            new EfSecurityIdentityStore(ledgerFlowConnectionString));
        services.AddSingleton<ISecurityAdministrationStore>(_ =>
            new EfSecurityAdministrationStore(ledgerFlowConnectionString));
        services.AddSingleton<SecurityAdministrationService>();
        services.AddHostedService<InitialTenantBootstrapHostedService>();
        services.AddHostedService<SecurityPermissionBootstrapHostedService>();
        services.AddSingleton<IAuditQueryStore>(_ =>
            new EfAuditQueryStore(ledgerFlowConnectionString));
        services.AddSingleton<AuditViewerService>();
        services.AddSingleton<IPrivacySubjectRequestStore>(_ =>
            new EfPrivacySubjectRequestStore(ledgerFlowConnectionString));
        services.AddSingleton<PrivacySubjectRequestService>();
        services.AddSingleton<IPrivacyGovernanceAdministrationStore>(_ =>
            new EfPrivacyGovernanceAdministrationStore(ledgerFlowConnectionString));
        services.AddSingleton<PrivacyGovernanceAdministrationService>();
        services.AddSingleton<IPrivacyIncidentStore>(_ =>
            new EfPrivacyIncidentStore(ledgerFlowConnectionString));
        services.AddSingleton<PrivacyIncidentService>();
        services.AddSingleton<IDocumentEvidenceStore>(_ =>
            new EfDocumentEvidenceStore(ledgerFlowConnectionString));
        services.AddSingleton<IDocumentEvidenceGovernanceProvisioner>(_ =>
            new EfDocumentEvidenceGovernanceProvisioner(
                ledgerFlowConnectionString,
                documentGovernanceOptions));
        services.AddSingleton<IDocumentEvidenceRecoveryStore>(_ =>
            new EfDocumentEvidenceRecoveryStore(ledgerFlowConnectionString));
        services.AddSingleton(_ =>
            new FileSystemDocumentBinaryStore(documentStorageOptions.RootPath));
        services.AddSingleton<IDocumentBinaryStore>(serviceProvider =>
            serviceProvider.GetRequiredService<FileSystemDocumentBinaryStore>());
        services.AddSingleton<IDocumentBinaryInventory>(serviceProvider =>
            serviceProvider.GetRequiredService<FileSystemDocumentBinaryStore>());
        services.AddSingleton<IDocumentMalwareScanner, ExternalProcessDocumentMalwareScanner>();
        services.AddSingleton<DocumentEvidenceService>();
        services.AddSingleton<DocumentEvidenceRecoveryService>();
        services.AddSingleton<ICompanySettingsStore>(_ =>
            new EfCompanySettingsStore(ledgerFlowConnectionString));
        services.AddSingleton<CompanySettingsService>();
        services.AddSingleton<ISystemReadinessProbe>(_ =>
            new EfSystemReadinessProbe(ledgerFlowConnectionString));
        services.AddSingleton<IApplicationReleaseStore>(_ =>
            new EfApplicationReleaseStore(ledgerFlowConnectionString));
        services.AddSingleton<ApplicationReleaseService>();
        services.AddSingleton<IMaintenanceModeState, ConfiguredMaintenanceModeState>();
        services.AddSingleton<IAccountStore>(_ =>
            new EfAccountStore(ledgerFlowConnectionString));
        services.AddSingleton<AccountMasterService>();
        services.AddSingleton(_ => new EfPartyStore(ledgerFlowConnectionString));
        services.AddSingleton<IPartyStore>(serviceProvider =>
            serviceProvider.GetRequiredService<EfPartyStore>());
        services.AddSingleton<IPartyApprovalStore>(serviceProvider =>
            serviceProvider.GetRequiredService<EfPartyStore>());
        services.AddSingleton<PartyMasterService>();
        services.AddSingleton<IOrganizationalDimensionStore>(_ =>
            new EfOrganizationalDimensionStore(ledgerFlowConnectionString));
        services.AddSingleton<OrganizationalDimensionService>();
        services.AddSingleton<IFiscalPeriodStore>(_ =>
            new EfFiscalPeriodStore(ledgerFlowConnectionString));
        services.AddSingleton<FiscalPeriodService>();
        services.AddSingleton<IJournalStore>(_ =>
            new EfJournalStore(ledgerFlowConnectionString));
        services.AddSingleton<JournalService>();
        services.AddSingleton(_ => new EfWorkflowStore(ledgerFlowConnectionString));
        services.AddSingleton<IWorkflowStore>(serviceProvider =>
            serviceProvider.GetRequiredService<EfWorkflowStore>());
        services.AddSingleton<IWorkflowAdministrationStore>(serviceProvider =>
            serviceProvider.GetRequiredService<EfWorkflowStore>());
        services.AddSingleton<WorkflowService>();
        services.AddSingleton<WorkflowApprovalGate>();
        services.AddSingleton<WorkflowAdministrationService>();
        services.AddSingleton<IPostedJournalReadStore>(_ =>
            new EfPostedJournalReadStore(ledgerFlowConnectionString));
        services.AddSingleton<LedgerReportingService>();
        services.AddSingleton<ReportPrintModelService>();
        services.AddSingleton<IFinancialCommandStore>(_ =>
            new EfFinancialCommandStore(ledgerFlowConnectionString));
        services.AddSingleton<FinancialCommandService>();
        services.AddSingleton<IFxRevaluationStore>(_ =>
            new EfFxRevaluationStore(ledgerFlowConnectionString));
        services.AddSingleton<FxRevaluationService>();
        services.AddSingleton<IFxAdministrationStore>(_ =>
            new EfFxAdministrationStore(ledgerFlowConnectionString));
        services.AddSingleton<FxAdministrationService>();
        services.AddSingleton<ITaxDocumentStore>(_ =>
            new EfTaxDocumentStore(ledgerFlowConnectionString));
        services.AddSingleton<TaxDocumentService>();
        services.AddSingleton<ITaxComplianceStore>(_ =>
            new EfTaxComplianceStore(ledgerFlowConnectionString));
        services.AddSingleton<TaxComplianceService>();
        services.AddSingleton<IWithholdingAndCorporateTaxStore>(_ =>
            new EfWithholdingAndCorporateTaxStore(ledgerFlowConnectionString));
        services.AddSingleton<IWithholdingAndCorporateTaxService, WithholdingAndCorporateTaxService>();
        services.AddSingleton<IPurchasingOperationsStore>(_ =>
            new EfPurchasingOperationsStore(ledgerFlowConnectionString));
        services.AddSingleton<IPurchaseOrderApprovalGate, WorkflowPurchaseOrderApprovalGate>();
        services.AddSingleton<PurchasingOperationsService>();
        services.AddSingleton<ISupplierDocumentStore>(_ =>
            new EfSupplierDocumentStore(ledgerFlowConnectionString));
        services.AddSingleton<ISupplierDocumentApprovalGate, WorkflowSupplierDocumentApprovalGate>();
        services.AddSingleton<SupplierDocumentService>();
        services.AddSingleton<ISupplierSettlementStore>(_ =>
            new EfSupplierSettlementStore(ledgerFlowConnectionString));
        services.AddSingleton<SupplierSettlementService>();
        services.AddSingleton<ISalesOperationsStore>(_ =>
            new EfSalesOperationsStore(ledgerFlowConnectionString));
        services.AddSingleton<ISalesOrderApprovalGate, WorkflowSalesOrderApprovalGate>();
        services.AddSingleton<SalesOperationsService>();
        services.AddSingleton<ICustomerDocumentStore>(_ =>
            new EfCustomerDocumentStore(ledgerFlowConnectionString));
        services.AddSingleton<ICustomerDocumentApprovalGate, WorkflowCustomerDocumentApprovalGate>();
        services.AddSingleton<CustomerDocumentService>();
        services.AddSingleton<ICustomerSettlementStore>(_ =>
            new EfCustomerSettlementStore(ledgerFlowConnectionString));
        services.AddSingleton<CustomerSettlementService>();

        services.AddSingleton(_ => new EfVoucherDraftStore(ledgerFlowConnectionString));
        services.AddSingleton<IVoucherDraftStore>(serviceProvider =>
            serviceProvider.GetRequiredService<EfVoucherDraftStore>());
        services.AddSingleton<IVoucherReversalStore>(serviceProvider =>
            serviceProvider.GetRequiredService<EfVoucherDraftStore>());
        services.AddSingleton<VoucherDraftService>();
        services.AddSingleton<VoucherReversalService>();

        services.AddSingleton<IAccountingDocumentPrintSource, AccountingDocumentPrintSource>();
        services.AddSingleton<IOutputDeliveryAuditStore>(_ =>
            new EfOutputDeliveryAuditStore(ledgerFlowConnectionString));
        services.AddSingleton<OutputDeliveryAuditService>();
        services.AddSingleton<AccountingDocumentPrintModelService>();
        services.AddSingleton<IntegrationRuntimeEnvironmentContext>();
        services.AddSingleton<IIntegrationEndpointResolver, ConfiguredIntegrationEndpointResolver>();
        services.AddSingleton<IIntegrationCredentialProvider, ConfiguredIntegrationCredentialProvider>();
        services.AddSingleton<IIntegrationWebhookDefinitionResolver, ConfiguredIntegrationWebhookDefinitionResolver>();
        services.AddSingleton<IIntegrationStateStore>(_ =>
            new EfIntegrationStateStore(ledgerFlowConnectionString));
        services.AddSingleton<IIntegrationConnectorResolver>(serviceProvider =>
            new IntegrationConnectorRegistry(
                serviceProvider.GetServices<IExternalSystemConnector>()));
        services.AddSingleton<IIntegrationContractCompatibilityPolicy, ExactIntegrationContractCompatibilityPolicy>();
        services.AddSingleton(
            new IntegrationRetryPolicy(
                5,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromMinutes(1),
                2));
        services.AddSingleton<IntegrationExecutionService>();
        services.AddSingleton<IntegrationOperationsService>();
        services.AddSingleton<IntegrationWebhookReceiverService>();

        services.AddSingleton<IEInvoicingStore>(_ =>
            new EfEInvoicingStore(ledgerFlowConnectionString));
        services.AddHttpClient<IJoFotaraGatewayClient, JoFotaraHttpGatewayClient>();
        services.AddScoped<IEInvoicingService, EInvoicingService>();
        services.AddSingleton<IExternalSystemConnector, JoFotaraExternalSystemConnector>();
        services.AddHostedService<EInvoicingOfflineQueueWorker>();

        services.AddSingleton<ITreasuryStore>(_ =>
            new EfTreasuryStore(ledgerFlowConnectionString));
        services.AddScoped<ITreasuryService, TreasuryService>();

        services.AddSingleton<IInventoryStore>(_ =>
            new EfInventoryStore(ledgerFlowConnectionString));
        services.AddScoped<IInventoryService, InventoryService>();

        services.AddSingleton<IInventoryNrvStore>(_ =>
            new EfInventoryNrvStore(ledgerFlowConnectionString));
        services.AddScoped<IInventoryNrvService, InventoryNrvService>();

        services.AddSingleton<IFixedAssetsStore>(_ =>
            new EfFixedAssetsStore(ledgerFlowConnectionString));
        services.AddScoped<IFixedAssetsService, FixedAssetsService>();

        services.AddSingleton<IFixedAssetsRevaluationStore>(_ =>
            new EfFixedAssetsRevaluationStore(ledgerFlowConnectionString));
        services.AddScoped<IFixedAssetsRevaluationService, FixedAssetsRevaluationService>();

        services.AddSingleton<IDeferredRevenueStore>(_ =>
            new EfDeferredRevenueStore(ledgerFlowConnectionString));
        services.AddScoped<IDeferredRevenueService, DeferredRevenueService>();

        services.AddSingleton<IPeriodCloseStore>(_ =>
            new EfPeriodCloseStore(ledgerFlowConnectionString));
        services.AddScoped<IPeriodCloseService, PeriodCloseService>();

        services.AddSingleton<IIfrsReadinessStore>(_ =>
            new EfIfrsReadinessStore(ledgerFlowConnectionString));
        services.AddScoped<IIfrsReadinessService, IfrsReadinessService>();

        services.AddSingleton<IFinancialStatementStore>(_ =>
            new EfFinancialStatementStore(ledgerFlowConnectionString));
        services.AddScoped<IFinancialStatementService, FinancialStatementService>();
        services.AddScoped<FinancialStatementPrintModelService>();

        services.AddSingleton<IBudgetingStore>(_ =>
            new EfBudgetingStore(ledgerFlowConnectionString));
        services.AddScoped<IBudgetingService, BudgetingService>();
        services.AddScoped<BudgetingPrintModelService>();

        services.AddSingleton<IPayrollStore>(_ =>
            new EfPayrollStore(ledgerFlowConnectionString));
        services.AddScoped<IPayrollService, PayrollService>();
        services.AddScoped<PayrollPrintModelService>();

        services.AddSingleton<IAuditComplianceStore>(_ =>
            new EfAuditComplianceStore(ledgerFlowConnectionString));
        services.AddScoped<IAuditComplianceService, AuditComplianceService>();
        services.AddScoped<CompliancePrintModelService>();

        services.AddSingleton<IAnalyticsStore>(_ =>
            new EfAnalyticsStore(ledgerFlowConnectionString));
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        services.AddScoped<AnalyticsPrintModelService>();

        services.AddSingleton<IEnterpriseOperationsStore>(serviceProvider =>
            new EfEnterpriseOperationsStore(
                ledgerFlowConnectionString,
                serviceProvider.GetRequiredService<ISystemReadinessProbe>(),
                serviceProvider.GetRequiredService<IMaintenanceModeState>()));
        services.AddScoped<IEnterpriseOperationsService, EnterpriseOperationsService>();
        services.AddScoped<OperationsPrintModelService>();

        return services;
    }

    private static IServiceCollection AddLedgerFlowRateLimiting(
        this IServiceCollection services,
        SecurityRuntimeOptions securityOptions)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers["Retry-After"] =
                        Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                            .ToString(CultureInfo.InvariantCulture);
                }

                var webhookRequest = context.HttpContext.Request.Path
                    .StartsWithSegments(
                        "/api/v1/integrations/webhooks",
                        StringComparison.Ordinal);

                await ApiProblemResults.Create(
                        context.HttpContext,
                        StatusCodes.Status429TooManyRequests,
                        webhookRequest
                            ? "INTEGRATION_WEBHOOK_RATE_LIMITED"
                            : "AUTH_RATE_LIMITED",
                        webhookRequest
                            ? "Too many webhook requests"
                            : "Too many authentication attempts",
                        webhookRequest
                            ? "Integration webhook requests are temporarily limited. Retry later."
                            : "Authentication attempts are temporarily limited. Retry later.")
                    .ExecuteAsync(context.HttpContext);
            };

            options.AddPolicy(
                SecurityRateLimitPolicies.Login,
                httpContext => RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown-client",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = securityOptions.LoginRateLimitPermitLimit,
                        Window = securityOptions.LoginRateLimitWindow,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(
                SecurityRateLimitPolicies.IntegrationWebhook,
                httpContext => RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: string.Concat(
                        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown-client",
                        "|",
                        httpContext.Request.RouteValues["systemKey"]?.ToString() ?? "unknown-system"),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });

        return services;
    }

    private static DocumentStorageOptions ReadDocumentStorageOptions(IConfiguration configuration)
    {
        var rootPath = configuration["DocumentStorage:RootPath"] ?? "document-storage";
        var maximumFileBytes = long.TryParse(
                configuration["DocumentStorage:MaximumFileBytes"],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var configuredMaximumFileBytes) &&
            configuredMaximumFileBytes > 0
                ? configuredMaximumFileBytes
                : 25L * 1024 * 1024;

        return new DocumentStorageOptions(rootPath, maximumFileBytes);
    }

    private static DocumentMalwareScannerOptions ReadMalwareScannerOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection("DocumentSecurity:MalwareScanner");
        var arguments = section
            .GetSection("Arguments")
            .GetChildren()
            .Select(child => child.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();
        var cleanExitCode = int.TryParse(
                section["CleanExitCode"],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var configuredCleanExitCode)
            ? configuredCleanExitCode
            : 0;
        var threatExitCode = int.TryParse(
                section["ThreatExitCode"],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var configuredThreatExitCode)
            ? configuredThreatExitCode
            : 1;
        var timeoutSeconds = int.TryParse(
                section["TimeoutSeconds"],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var configuredTimeoutSeconds) &&
            configuredTimeoutSeconds > 0
                ? configuredTimeoutSeconds
                : 60;

        return new DocumentMalwareScannerOptions(
            section["ExecutablePath"],
            arguments,
            cleanExitCode,
            threatExitCode,
            TimeSpan.FromSeconds(timeoutSeconds));
    }

    private static DocumentEvidenceGovernanceOptions ReadDocumentGovernanceOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection("DocumentGovernance");
        var retentionPolicyKey = section["RetentionPolicyKey"] ?? "ACCOUNTING-EVIDENCE";
        var baselineClassification =
            Enum.TryParse<DataClassification>(
                section["BaselineClassification"],
                true,
                out var configuredBaselineClassification) &&
            Enum.IsDefined(configuredBaselineClassification)
                ? configuredBaselineClassification
                : DataClassification.Confidential;
        var partyLinkedClassification =
            Enum.TryParse<DataClassification>(
                section["PartyLinkedClassification"],
                true,
                out var configuredPartyLinkedClassification) &&
            Enum.IsDefined(configuredPartyLinkedClassification)
                ? configuredPartyLinkedClassification
                : DataClassification.SensitivePersonal;

        return new DocumentEvidenceGovernanceOptions(
            retentionPolicyKey,
            baselineClassification,
            partyLinkedClassification);
    }
}
