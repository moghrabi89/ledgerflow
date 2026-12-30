using System.Diagnostics;
using System.Globalization;
using System.Security.Authentication;
using LedgerFlow.Api.Accounting;
using LedgerFlow.Api.Administration;
using LedgerFlow.Api.Analytics;
using LedgerFlow.Api.Audit;
using LedgerFlow.Api.Budgeting;
using LedgerFlow.Api.Closing;
using LedgerFlow.Api.Compliance;
using LedgerFlow.Api.Configuration;
using LedgerFlow.Api.Currencies;
using LedgerFlow.Api.Dimensions;
using LedgerFlow.Api.Documents;
using LedgerFlow.Api.EInvoicing;
using LedgerFlow.Api.FinancialCommands;
using LedgerFlow.Api.FinancialStatements;
using LedgerFlow.Api.FiscalPeriods;
using LedgerFlow.Api.FixedAssets;
using LedgerFlow.Api.Foundation;
using LedgerFlow.Api.Ifrs;
using LedgerFlow.Api.Integrations;
using LedgerFlow.Api.Inventory;
using LedgerFlow.Api.Journals;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Parties;
using LedgerFlow.Api.Payroll;
using LedgerFlow.Api.Printing;
using LedgerFlow.Api.Privacy;
using LedgerFlow.Api.Purchasing;
using LedgerFlow.Api.Reporting;
using LedgerFlow.Api.Sales;
using LedgerFlow.Api.Security;
using LedgerFlow.Api.Taxes;
using LedgerFlow.Api.Treasury;
using LedgerFlow.Api.Vouchers;
using LedgerFlow.Api.Workflow;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using Microsoft.OpenApi;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(options => options.ServiceName = "LedgerFlow.Api");
builder.Host.UseSerilog((context, _, loggerConfiguration) =>
{
    loggerConfiguration
        .ReadFrom.Configuration(context.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture);

    var logDirectory = context.Configuration["Logging:File:Directory"];
    if (!string.IsNullOrWhiteSpace(logDirectory))
    {
        loggerConfiguration.WriteTo.Sink(new RollingJsonFileLogEventSink(logDirectory));
    }
});

builder.WebHost.ConfigureKestrel(options =>
{
    options.ConfigureHttpsDefaults(https =>
    {
        https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
    });
});

builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        var statusCode = context.ProblemDetails.Status ?? context.HttpContext.Response.StatusCode;
        var code = context.ProblemDetails.Extensions.TryGetValue("code", out var existingCode) &&
                   existingCode is string existingCodeText &&
                   !string.IsNullOrWhiteSpace(existingCodeText)
            ? existingCodeText
            : $"HTTP_{statusCode}";

        context.ProblemDetails.Type ??= $"urn:ledgerflow:problem:{code}";
        context.ProblemDetails.Instance ??= context.HttpContext.Request.Path.Value;
        context.ProblemDetails.Extensions["code"] = code;
        context.ProblemDetails.Extensions["traceId"] =
            Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
        context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
    };
});

builder.Services.AddOpenApi("v1", options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_2;
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info ??= new OpenApiInfo();
        document.Info.Title = "LedgerFlow API";
        document.Info.Version = "1.0";

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "Opaque Bearer session token issued by /api/v1/auth/login."
        };
        document.Components.SecuritySchemes["IntegrationWebhook"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = "X-LedgerFlow-Signature",
            Description = "HMAC-SHA256 signature header for integration webhook requests."
        };

        return Task.CompletedTask;
    });
});

builder.Services.AddLedgerFlowServices(builder.Configuration);
builder.Services.AddLedgerFlowAuthenticationAndAuthorization();

var app = builder.Build();

if (args.Any(arg => string.Equals(arg, "--bootstrap-initial-tenant", StringComparison.OrdinalIgnoreCase)))
{
    var bootstrapLogger = app.Services.GetRequiredService<ILogger<InitialTenantBootstrapHostedService>>();
    var passwordHashService = app.Services.GetRequiredService<IPasswordHashService>();
    Environment.ExitCode = await InitialTenantBootstrapHostedService.RunCliAsync(
        app.Configuration,
        passwordHashService,
        bootstrapLogger);
    return;
}

app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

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
            var assemblyVersion = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.15.1.0";

            return Results.Ok(new SystemVersionResponse(
                "LedgerFlow",
                "1.0",
                assemblyVersion,
                "0.15.1",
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
app.MapWithholdingAndCorporateTaxEndpoints();
app.MapPurchasingEndpoints();
app.MapSalesEndpoints();
app.MapDeferredRevenueEndpoints();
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
app.MapEInvoicingEndpoints();
app.MapTreasuryEndpoints();
app.MapInventoryEndpoints();
app.MapInventoryNrvEndpoints();
app.MapFixedAssetsEndpoints();
app.MapFixedAssetRevaluationEndpoints();
app.MapPeriodCloseEndpoints();
app.MapIfrsReadinessEndpoints();
app.MapFinancialStatementEndpoints();
app.MapBudgetingEndpoints();
app.MapPayrollEndpoints();
app.MapComplianceEndpoints();
app.MapAnalyticsEndpoints();
app.MapEnterpriseOperationsEndpoints();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("OpenApi:Enabled"))
{
    app.MapOpenApi().AllowAnonymous();
}

app.Run();

public partial class Program
{
}
