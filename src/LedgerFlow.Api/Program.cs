using System.Diagnostics;
using System.Globalization;
using System.Threading.RateLimiting;
using LedgerFlow.Api.Accounting;
using LedgerFlow.Api.Administration;
using LedgerFlow.Api.Audit;
using LedgerFlow.Api.Currencies;
using LedgerFlow.Api.Dimensions;
using LedgerFlow.Api.Documents;
using LedgerFlow.Api.FinancialCommands;
using LedgerFlow.Api.FiscalPeriods;
using LedgerFlow.Api.Foundation;
using LedgerFlow.Api.Integrations;
using LedgerFlow.Api.Journals;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Parties;
using LedgerFlow.Api.Printing;
using LedgerFlow.Api.Privacy;
using LedgerFlow.Api.Purchasing;
using LedgerFlow.Api.Reporting;
using LedgerFlow.Api.Security;
using LedgerFlow.Api.Taxes;
using LedgerFlow.Api.Vouchers;
using LedgerFlow.Api.Workflow;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Administration;
using LedgerFlow.Application.Audit;
using LedgerFlow.Application.Currencies;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.Documents;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Reporting;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Administration;
using LedgerFlow.Infrastructure.Audit;
using LedgerFlow.Infrastructure.Currencies;
using LedgerFlow.Infrastructure.Dimensions;
using LedgerFlow.Infrastructure.Documents;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Foundation;
using LedgerFlow.Infrastructure.Integrations;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Operations;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Printing;
using LedgerFlow.Infrastructure.Privacy;
using LedgerFlow.Infrastructure.Purchasing;
using LedgerFlow.Infrastructure.Reporting;
using LedgerFlow.Infrastructure.Security;
using LedgerFlow.Infrastructure.Taxes;
using LedgerFlow.Infrastructure.Vouchers;
using LedgerFlow.Infrastructure.Workflow;
using LedgerFlow.Reporting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(options => options.ServiceName = "LedgerFlow.Api");

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Extensions["traceId"] =
            Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
        context.ProblemDetails.Extensions.TryAdd(
            "code",
            $"HTTP_{context.ProblemDetails.Status ?? context.HttpContext.Response.StatusCode}");
    };
});

builder.Services.AddOpenApi("v1", options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_2;
});

var securityOptions = SecurityRuntimeOptions.FromConfiguration(builder.Configuration);
var ledgerFlowConnectionString = builder.Configuration.GetConnectionString("LedgerFlow");
var documentStorageRootPath =
    builder.Configuration["DocumentStorage:RootPath"] ?? "document-storage";
var documentMaximumFileBytes = long.TryParse(
        builder.Configuration["DocumentStorage:MaximumFileBytes"],
        NumberStyles.Integer,
        CultureInfo.InvariantCulture,
        out var configuredMaximumFileBytes) &&
    configuredMaximumFileBytes > 0
        ? configuredMaximumFileBytes
        : 25L * 1024 * 1024;
var documentStorageOptions = new DocumentStorageOptions(
    documentStorageRootPath,
    documentMaximumFileBytes);
var malwareScannerSection =
    builder.Configuration.GetSection("DocumentSecurity:MalwareScanner");
var malwareScannerArguments = malwareScannerSection
    .GetSection("Arguments")
    .GetChildren()
    .Select(child => child.Value)
    .Where(value => !string.IsNullOrWhiteSpace(value))
    .Select(value => value!)
    .ToArray();
var malwareScannerCleanExitCode = int.TryParse(
        malwareScannerSection["CleanExitCode"],
        NumberStyles.Integer,
        CultureInfo.InvariantCulture,
        out var configuredCleanExitCode)
    ? configuredCleanExitCode
    : 0;
var malwareScannerThreatExitCode = int.TryParse(
        malwareScannerSection["ThreatExitCode"],
        NumberStyles.Integer,
        CultureInfo.InvariantCulture,
        out var configuredThreatExitCode)
    ? configuredThreatExitCode
    : 1;
var malwareScannerTimeoutSeconds = int.TryParse(
        malwareScannerSection["TimeoutSeconds"],
        NumberStyles.Integer,
        CultureInfo.InvariantCulture,
        out var configuredTimeoutSeconds) &&
    configuredTimeoutSeconds > 0
        ? configuredTimeoutSeconds
        : 60;
var malwareScannerOptions = new DocumentMalwareScannerOptions(
    malwareScannerSection["ExecutablePath"],
    malwareScannerArguments,
    malwareScannerCleanExitCode,
    malwareScannerThreatExitCode,
    TimeSpan.FromSeconds(malwareScannerTimeoutSeconds));
var documentGovernanceSection =
    builder.Configuration.GetSection("DocumentGovernance");
var documentGovernanceRetentionPolicyKey =
    documentGovernanceSection["RetentionPolicyKey"] ?? "ACCOUNTING-EVIDENCE";
var documentGovernanceBaselineClassification =
    Enum.TryParse<DataClassification>(
        documentGovernanceSection["BaselineClassification"],
        true,
        out var configuredBaselineClassification) &&
    Enum.IsDefined(configuredBaselineClassification)
        ? configuredBaselineClassification
        : DataClassification.Confidential;
var documentGovernancePartyLinkedClassification =
    Enum.TryParse<DataClassification>(
        documentGovernanceSection["PartyLinkedClassification"],
        true,
        out var configuredPartyLinkedClassification) &&
    Enum.IsDefined(configuredPartyLinkedClassification)
        ? configuredPartyLinkedClassification
        : DataClassification.SensitivePersonal;
var documentGovernanceOptions = new DocumentEvidenceGovernanceOptions(
    documentGovernanceRetentionPolicyKey,
    documentGovernanceBaselineClassification,
    documentGovernancePartyLinkedClassification);

builder.Services.AddSingleton(securityOptions);
builder.Services.AddSingleton(documentStorageOptions);
builder.Services.AddSingleton(malwareScannerOptions);
builder.Services.AddSingleton(documentGovernanceOptions);
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddRateLimiter(options =>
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
        await Results.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: webhookRequest
                    ? "Too many webhook requests"
                    : "Too many authentication attempts",
                detail: webhookRequest
                    ? "Integration webhook requests are temporarily limited. Retry later."
                    : "Authentication attempts are temporarily limited. Retry later.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = webhookRequest
                        ? "INTEGRATION_WEBHOOK_RATE_LIMITED"
                        : "AUTH_RATE_LIMITED",
                    ["traceId"] = context.HttpContext.TraceIdentifier
                })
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
builder.Services.AddSingleton<IPasswordHashService, AspNetPasswordHashService>();
builder.Services.AddSingleton<OpaqueSessionStore>();
builder.Services.AddSingleton<IUserIdentityStore>(_ =>
    new EfSecurityIdentityStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<ISecurityAdministrationStore>(_ =>
    new EfSecurityAdministrationStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<SecurityAdministrationService>();
builder.Services.AddSingleton<IAuditQueryStore>(_ =>
    new EfAuditQueryStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<AuditViewerService>();
builder.Services.AddSingleton<IPrivacySubjectRequestStore>(_ =>
    new EfPrivacySubjectRequestStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<PrivacySubjectRequestService>();
builder.Services.AddSingleton<IPrivacyGovernanceAdministrationStore>(_ =>
    new EfPrivacyGovernanceAdministrationStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<PrivacyGovernanceAdministrationService>();
builder.Services.AddSingleton<IPrivacyIncidentStore>(_ =>
    new EfPrivacyIncidentStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<PrivacyIncidentService>();
builder.Services.AddSingleton<IDocumentEvidenceStore>(_ =>
    new EfDocumentEvidenceStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<IDocumentEvidenceGovernanceProvisioner>(_ =>
    new EfDocumentEvidenceGovernanceProvisioner(
        ledgerFlowConnectionString,
        documentGovernanceOptions));
builder.Services.AddSingleton<IDocumentEvidenceRecoveryStore>(_ =>
    new EfDocumentEvidenceRecoveryStore(ledgerFlowConnectionString));
builder.Services.AddSingleton(_ =>
    new FileSystemDocumentBinaryStore(documentStorageOptions.RootPath));
builder.Services.AddSingleton<IDocumentBinaryStore>(serviceProvider =>
    serviceProvider.GetRequiredService<FileSystemDocumentBinaryStore>());
builder.Services.AddSingleton<IDocumentBinaryInventory>(serviceProvider =>
    serviceProvider.GetRequiredService<FileSystemDocumentBinaryStore>());
builder.Services.AddSingleton<IDocumentMalwareScanner, ExternalProcessDocumentMalwareScanner>();
builder.Services.AddSingleton<DocumentEvidenceService>();
builder.Services.AddSingleton<DocumentEvidenceRecoveryService>();
builder.Services.AddSingleton<ICompanySettingsStore>(_ =>
    new EfCompanySettingsStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<CompanySettingsService>();
builder.Services.AddSingleton<ISystemReadinessProbe>(_ =>
    new EfSystemReadinessProbe(ledgerFlowConnectionString));
builder.Services.AddSingleton<IApplicationReleaseStore>(_ =>
    new EfApplicationReleaseStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<ApplicationReleaseService>();
builder.Services.AddSingleton<IMaintenanceModeState, ConfiguredMaintenanceModeState>();
builder.Services.AddSingleton<IAccountStore>(_ =>
    new EfAccountStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<AccountMasterService>();
builder.Services.AddSingleton(_ => new EfPartyStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<IPartyStore>(serviceProvider =>
    serviceProvider.GetRequiredService<EfPartyStore>());
builder.Services.AddSingleton<IPartyApprovalStore>(serviceProvider =>
    serviceProvider.GetRequiredService<EfPartyStore>());
builder.Services.AddSingleton<PartyMasterService>();
builder.Services.AddSingleton<IOrganizationalDimensionStore>(_ =>
    new EfOrganizationalDimensionStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<OrganizationalDimensionService>();
builder.Services.AddSingleton<IFiscalPeriodStore>(_ =>
    new EfFiscalPeriodStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<FiscalPeriodService>();
builder.Services.AddSingleton<IJournalStore>(_ =>
    new EfJournalStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<JournalService>();
builder.Services.AddSingleton(_ => new EfWorkflowStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<IWorkflowStore>(serviceProvider =>
    serviceProvider.GetRequiredService<EfWorkflowStore>());
builder.Services.AddSingleton<IWorkflowAdministrationStore>(serviceProvider =>
    serviceProvider.GetRequiredService<EfWorkflowStore>());
builder.Services.AddSingleton<WorkflowService>();
builder.Services.AddSingleton<WorkflowApprovalGate>();
builder.Services.AddSingleton<WorkflowAdministrationService>();
builder.Services.AddSingleton<IPostedJournalReadStore>(_ =>
    new EfPostedJournalReadStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<LedgerReportingService>();
builder.Services.AddSingleton<ReportPrintModelService>();
builder.Services.AddSingleton<IFinancialCommandStore>(_ =>
    new EfFinancialCommandStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<FinancialCommandService>();
builder.Services.AddSingleton<IFxRevaluationStore>(_ =>
    new EfFxRevaluationStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<FxRevaluationService>();
builder.Services.AddSingleton<IFxAdministrationStore>(_ =>
    new EfFxAdministrationStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<FxAdministrationService>();
builder.Services.AddSingleton<ITaxDocumentStore>(_ =>
    new EfTaxDocumentStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<TaxDocumentService>();
builder.Services.AddSingleton<ITaxComplianceStore>(_ =>
    new EfTaxComplianceStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<TaxComplianceService>();
builder.Services.AddSingleton<IPurchasingOperationsStore>(_ =>
    new EfPurchasingOperationsStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<IPurchaseOrderApprovalGate, WorkflowPurchaseOrderApprovalGate>();
builder.Services.AddSingleton<PurchasingOperationsService>();
builder.Services.AddSingleton<ISupplierDocumentStore>(_ =>
    new EfSupplierDocumentStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<ISupplierDocumentApprovalGate, WorkflowSupplierDocumentApprovalGate>();
builder.Services.AddSingleton<SupplierDocumentService>();
builder.Services.AddSingleton<ISupplierSettlementStore>(_ =>
    new EfSupplierSettlementStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<SupplierSettlementService>();
builder.Services.AddSingleton<IVoucherDraftStore>(_ =>
    new EfVoucherDraftStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<IVoucherReversalStore>(_ =>
    new EfVoucherDraftStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<VoucherDraftService>();
builder.Services.AddSingleton<VoucherReversalService>();
builder.Services.AddSingleton<IAccountingDocumentPrintSource, AccountingDocumentPrintSource>();
builder.Services.AddSingleton<IOutputDeliveryAuditStore>(_ =>
    new EfOutputDeliveryAuditStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<OutputDeliveryAuditService>();
builder.Services.AddSingleton<AccountingDocumentPrintModelService>();
builder.Services.AddSingleton<IntegrationRuntimeEnvironmentContext>();
builder.Services.AddSingleton<IIntegrationEndpointResolver, ConfiguredIntegrationEndpointResolver>();
builder.Services.AddSingleton<IIntegrationCredentialProvider, ConfiguredIntegrationCredentialProvider>();
builder.Services.AddSingleton<IIntegrationWebhookDefinitionResolver, ConfiguredIntegrationWebhookDefinitionResolver>();
builder.Services.AddSingleton<IIntegrationStateStore>(_ =>
    new EfIntegrationStateStore(ledgerFlowConnectionString));
builder.Services.AddSingleton<IIntegrationConnectorResolver>(serviceProvider =>
    new IntegrationConnectorRegistry(
        serviceProvider.GetServices<IExternalSystemConnector>()));
builder.Services.AddSingleton<IIntegrationContractCompatibilityPolicy, ExactIntegrationContractCompatibilityPolicy>();
builder.Services.AddSingleton(
    new IntegrationRetryPolicy(
        5,
        TimeSpan.FromSeconds(1),
        TimeSpan.FromMinutes(1),
        2));
builder.Services.AddSingleton<IntegrationExecutionService>();
builder.Services.AddSingleton<IntegrationOperationsService>();
builder.Services.AddSingleton<IntegrationWebhookReceiverService>();

builder.Services
    .AddAuthentication(OpaqueBearerAuthenticationDefaults.Scheme)
    .AddScheme<AuthenticationSchemeOptions, OpaqueBearerAuthenticationHandler>(
        OpaqueBearerAuthenticationDefaults.Scheme,
        _ => { })
    .AddScheme<AuthenticationSchemeOptions, IntegrationWebhookAuthenticationHandler>(
        IntegrationWebhookAuthenticationDefaults.Scheme,
        _ => { });

var fallbackPolicy = new AuthorizationPolicyBuilder()
    .RequireAuthenticatedUser()
    .Build();

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(fallbackPolicy)
    .AddPolicy(
        IntegrationWebhookAuthenticationDefaults.Policy,
        policy =>
        {
            policy.AuthenticationSchemes.Add(
                IntegrationWebhookAuthenticationDefaults.Scheme);
            policy.RequireAuthenticatedUser();
        })
    .AddPolicy(
        PermissionKeys.SettingsManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.SettingsManage)))
    .AddPolicy(
        PermissionKeys.CurrenciesView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.CurrenciesView)))
    .AddPolicy(
        PermissionKeys.CurrenciesManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.CurrenciesManage)))
    .AddPolicy(
        PermissionKeys.FxRevaluationView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.FxRevaluationView)))
    .AddPolicy(
        PermissionKeys.FxRevaluationPost,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.FxRevaluationPost)))
    .AddPolicy(
        PermissionKeys.FxRevaluationReverse,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.FxRevaluationReverse)))
    .AddPolicy(
        PermissionKeys.TaxDocumentsPost,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.TaxDocumentsPost)))
    .AddPolicy(
        PermissionKeys.TaxDocumentsReverse,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.TaxDocumentsReverse)))
    .AddPolicy(
        PermissionKeys.TaxPeriodsManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.TaxPeriodsManage)))
    .AddPolicy(
        PermissionKeys.TaxActivationManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.TaxActivationManage)))
    .AddPolicy(
        PermissionKeys.TaxReportsView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.TaxReportsView)))
    .AddPolicy(
        PermissionKeys.PurchasingView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PurchasingView)))
    .AddPolicy(
        PermissionKeys.PurchasingProfilesManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PurchasingProfilesManage)))
    .AddPolicy(
        PermissionKeys.PurchasingRequisitionsManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PurchasingRequisitionsManage)))
    .AddPolicy(
        PermissionKeys.PurchasingRequisitionsApprove,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PurchasingRequisitionsApprove)))
    .AddPolicy(
        PermissionKeys.PurchasingOrdersManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PurchasingOrdersManage)))
    .AddPolicy(
        PermissionKeys.PurchasingOrdersApprove,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PurchasingOrdersApprove)))
    .AddPolicy(
        PermissionKeys.PurchasingReceiptsRecord,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PurchasingReceiptsRecord)))
    .AddPolicy(
        PermissionKeys.SupplierDocumentsManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.SupplierDocumentsManage)))
    .AddPolicy(
        PermissionKeys.SupplierDocumentsPost,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.SupplierDocumentsPost)))
    .AddPolicy(
        PermissionKeys.SupplierDocumentsReverse,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.SupplierDocumentsReverse)))
    .AddPolicy(
        PermissionKeys.SupplierSettlementsManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.SupplierSettlementsManage)))
    .AddPolicy(
        PermissionKeys.PayablesReportsView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PayablesReportsView)))
    .AddPolicy(
        PermissionKeys.UsersManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.UsersManage)))
    .AddPolicy(
        PermissionKeys.RolesManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.RolesManage)))
    .AddPolicy(
        PermissionKeys.AuditView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.AuditView)))
    .AddPolicy(
        PermissionKeys.PrivacyRequestsView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PrivacyRequestsView)))
    .AddPolicy(
        PermissionKeys.PrivacyRequestsManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PrivacyRequestsManage)))
    .AddPolicy(
        PermissionKeys.PrivacyGovernanceView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PrivacyGovernanceView)))
    .AddPolicy(
        PermissionKeys.PrivacyGovernanceManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PrivacyGovernanceManage)))
    .AddPolicy(
        PermissionKeys.DocumentsView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.DocumentsView)))
    .AddPolicy(
        PermissionKeys.DocumentsDownload,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.DocumentsDownload)))
    .AddPolicy(
        PermissionKeys.DocumentsManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.DocumentsManage)))
    .AddPolicy(
        PermissionKeys.DocumentsDelete,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.DocumentsDelete)))
    .AddPolicy(
        PermissionKeys.DocumentsRestricted,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.DocumentsRestricted)))
    .AddPolicy(
        PermissionPolicyNames.UserRoleAdministration,
        policy =>
        {
            policy.AddRequirements(new PermissionRequirement(PermissionKeys.UsersManage));
            policy.AddRequirements(new PermissionRequirement(PermissionKeys.RolesManage));
        })
    .AddPolicy(
        PermissionKeys.AccountsView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.AccountsView)))
    .AddPolicy(
        PermissionKeys.AccountsCreate,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.AccountsCreate)))
    .AddPolicy(
        PermissionKeys.AccountsEdit,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.AccountsEdit)))
    .AddPolicy(
        PermissionKeys.PartiesView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PartiesView)))
    .AddPolicy(
        PermissionKeys.PartiesCreate,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PartiesCreate)))
    .AddPolicy(
        PermissionKeys.PartiesEdit,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PartiesEdit)))
    .AddPolicy(
        PermissionKeys.PartiesDeactivate,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PartiesDeactivate)))
    .AddPolicy(
        PermissionKeys.DimensionsView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.DimensionsView)))
    .AddPolicy(
        PermissionKeys.DimensionsManage,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.DimensionsManage)))
    .AddPolicy(
        PermissionKeys.PeriodsLock,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PeriodsLock)))
    .AddPolicy(
        PermissionKeys.PeriodsReopen,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PeriodsReopen)))
    .AddPolicy(
        PermissionKeys.JournalView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.JournalView)))
    .AddPolicy(
        PermissionKeys.JournalCreate,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.JournalCreate)))
    .AddPolicy(
        PermissionKeys.JournalEditDraft,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.JournalEditDraft)))
    .AddPolicy(
        PermissionKeys.JournalPost,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.JournalPost)))
    .AddPolicy(
        PermissionKeys.ReportsView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.ReportsView)))
    .AddPolicy(
        PermissionKeys.ReportsPrint,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.ReportsPrint)))
    .AddPolicy(
        PermissionKeys.ReportsExport,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.ReportsExport)))
    .AddPolicy(
        PermissionKeys.ReceiptCreate,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.ReceiptCreate)))
    .AddPolicy(
        PermissionKeys.ReceiptPost,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.ReceiptPost)))
    .AddPolicy(
        PermissionKeys.ReceiptPrint,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.ReceiptPrint)))
    .AddPolicy(
        PermissionKeys.PaymentCreate,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PaymentCreate)))
    .AddPolicy(
        PermissionKeys.PaymentPost,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PaymentPost)))
    .AddPolicy(
        PermissionKeys.PaymentPrint,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.PaymentPrint)))
    .AddPolicy(
        PermissionKeys.WorkflowView,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.WorkflowView)))
    .AddPolicy(
        PermissionKeys.WorkflowSubmit,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.WorkflowSubmit)))
    .AddPolicy(
        PermissionKeys.WorkflowDecide,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.WorkflowDecide)))
    .AddPolicy(
        PermissionKeys.WorkflowOverride,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.WorkflowOverride)))
    .AddPolicy(
        PermissionKeys.WorkflowDelegate,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.WorkflowDelegate)))
    .AddPolicy(
        PermissionKeys.WorkflowManagePolicies,
        policy => policy.AddRequirements(new PermissionRequirement(PermissionKeys.WorkflowManagePolicies)))
    .AddPolicy(
        PermissionPolicyNames.VoucherDraftMutation,
        policy => policy.AddRequirements(new AnyPermissionRequirement(
            PermissionKeys.ReceiptCreate,
            PermissionKeys.PaymentCreate)))
    .AddPolicy(
        PermissionPolicyNames.VoucherPost,
        policy => policy.AddRequirements(new AnyPermissionRequirement(
            PermissionKeys.ReceiptPost,
            PermissionKeys.PaymentPost)))
    .AddPolicy(
        PermissionPolicyNames.VoucherOutput,
        policy => policy.AddRequirements(new AnyPermissionRequirement(
            PermissionKeys.ReceiptPrint,
            PermissionKeys.PaymentPrint)));
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, AnyPermissionAuthorizationHandler>();

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<MaintenanceModeMiddleware>();

app.MapGet("/health/live", () => Results.Ok(new HealthResponse("Live")))
    .AllowAnonymous()
    .WithName("LiveHealth")
    .Produces<HealthResponse>(StatusCodes.Status200OK);

app.MapGet(
        "/health/ready",
        async (
            ISystemReadinessProbe readinessProbe,
            IMaintenanceModeState maintenanceMode,
            CancellationToken cancellationToken) =>
        {
            var readiness = await readinessProbe.CheckAsync(cancellationToken);
            var isReady = readiness.IsReady && !maintenanceMode.IsEnabled;
            var response = new HealthResponse(isReady ? "Ready" : "NotReady");

            IResult result = isReady
                ? Results.Ok(response)
                : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
            return result;
        })
    .AllowAnonymous()
    .WithName("ReadyHealth")
    .Produces<HealthResponse>(StatusCodes.Status200OK)
    .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable);

app.MapGet(
        "/api/v1/system/version",
        async (
            ISystemReadinessProbe readinessProbe,
            IMaintenanceModeState maintenanceMode,
            CancellationToken cancellationToken) =>
        {
            var readiness = await readinessProbe.CheckAsync(cancellationToken);
            var assemblyVersion = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.1.0.0";

            return Results.Ok(new SystemVersionResponse(
                "LedgerFlow",
                "1.0",
                assemblyVersion,
                "0.1.0",
                readiness.ExpectedSchemaVersion,
                readiness.AppliedSchemaVersion,
                readiness.SchemaCompatible,
                maintenanceMode.IsEnabled));
        })
    .WithName("SystemVersion")
    .Produces<SystemVersionResponse>(StatusCodes.Status200OK)
    .ProducesProblem(StatusCodes.Status401Unauthorized);

app.MapAuthenticationEndpoints();
app.MapSecurityAdministrationEndpoints();
app.MapAuditViewerEndpoints();
app.MapPrivacySubjectRequestEndpoints();
app.MapPrivacyGovernanceAdministrationEndpoints();
app.MapPrivacyIncidentEndpoints();
app.MapDocumentEvidenceEndpoints();
app.MapCompanyEndpoints();
app.MapCurrencyFxEndpoints();
app.MapTaxEndpoints();
app.MapPurchasingEndpoints();
app.MapAccountEndpoints();
app.MapPartyEndpoints();
app.MapOrganizationalDimensionEndpoints();
app.MapFiscalPeriodEndpoints();
app.MapJournalEndpoints();
app.MapIntegrationEndpoints();
app.MapReportEndpoints();
app.MapFinancialCommandEndpoints();
app.MapVoucherEndpoints();
app.MapOutputDeliveryAuditEndpoints();
app.MapApplicationReleaseEndpoints();
app.MapWorkflowEndpoints();
app.MapOpenApi().AllowAnonymous();

app.Run();

public partial class Program
{
}
