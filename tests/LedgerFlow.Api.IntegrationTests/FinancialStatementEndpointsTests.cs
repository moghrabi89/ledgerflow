using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.FinancialStatements;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Journals;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FinancialStatementEndpointsTests
{
    [Fact]
    public async Task FinancialStatementRoutesRequireAuthenticationAndIndependentPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FinancialStatementTestWebApplicationFactory(seedPublishedPackage: true);

        using var anonymous = factory.CreateClient();
        using var noPerms = await AuthenticatedAsync(factory, "fs-none", "Fs-None-2026!", cancellationToken);
        using var viewerOnly = await AuthenticatedAsync(factory, "fs-viewer", "Fs-Viewer-2026!", cancellationToken);
        using var printerOnly = await AuthenticatedAsync(factory, "fs-printer", "Fs-Printer-2026!", cancellationToken);
        using var exporterOnly = await AuthenticatedAsync(factory, "fs-exporter", "Fs-Exporter-2026!", cancellationToken);
        using var publisherOnly = await AuthenticatedAsync(factory, "fs-publisher", "Fs-Publisher-2026!", cancellationToken);

        var unauthenticatedResponses = await SendAllFinancialStatementRoutesAsync(anonymous, cancellationToken);
        try
        {
            Assert.Equal(10, unauthenticatedResponses.Count);
            Assert.All(unauthenticatedResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in unauthenticatedResponses)
            {
                response.Dispose();
            }
        }

        var forbiddenAllResponses = await SendAllFinancialStatementRoutesAsync(noPerms, cancellationToken);
        try
        {
            Assert.Equal(10, forbiddenAllResponses.Count);
            Assert.All(forbiddenAllResponses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in forbiddenAllResponses)
            {
                response.Dispose();
            }
        }

        // Reports.View alone allows read endpoints, but denies Print, Export, and Publish
        using (var pkg = await viewerOnly.GetAsync("/api/v1/financial-statements/package?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, pkg.StatusCode);
        }

        using (var printDenied = await viewerOnly.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(printDenied, HttpStatusCode.Forbidden, FinancialStatementService.PermissionDeniedErrorCode, cancellationToken);
        }

        using (var exportDenied = await viewerOnly.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Export", cancellationToken))
        {
            await AssertProblemAsync(exportDenied, HttpStatusCode.Forbidden, FinancialStatementService.PermissionDeniedErrorCode, cancellationToken);
        }

        using (var publishDenied = await viewerOnly.PostAsJsonAsync(
                   "/api/v1/financial-statements/packages/publish",
                   BuildSamplePublishRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, publishDenied.StatusCode);
        }

        // Reports.View + Reports.Print allows purpose=Print, denies purpose=Export and Publish
        using (var printAllowed = await printerOnly.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, printAllowed.StatusCode);
        }

        using (var exportDeniedForPrinter = await printerOnly.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Export", cancellationToken))
        {
            await AssertProblemAsync(exportDeniedForPrinter, HttpStatusCode.Forbidden, FinancialStatementService.PermissionDeniedErrorCode, cancellationToken);
        }

        // Reports.View + Reports.Export allows purpose=Export, denies purpose=Print and Publish
        using (var exportAllowed = await exporterOnly.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, exportAllowed.StatusCode);
        }

        using (var printDeniedForExporter = await exporterOnly.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(printDeniedForExporter, HttpStatusCode.Forbidden, FinancialStatementService.PermissionDeniedErrorCode, cancellationToken);
        }

        // FinancialStatements.Publish alone allows publish, denies read endpoints
        using (var publishAllowed = await publisherOnly.PostAsJsonAsync(
                   "/api/v1/financial-statements/packages/publish",
                   BuildSamplePublishRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, publishAllowed.StatusCode);
        }

        using (var readDeniedForPublisher = await publisherOnly.GetAsync("/api/v1/financial-statements/package?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, readDeniedForPublisher.StatusCode);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksPackagePublishWith503WhileKeepingReadsAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FinancialStatementTestWebApplicationFactory(
            maintenanceModeEnabled: true,
            seedPublishedPackage: true);
        using var admin = await AuthenticatedAsync(factory, "fs-admin", "Fs-Admin-2026!", cancellationToken);

        using (var blockedPublish = await admin.PostAsJsonAsync(
                   "/api/v1/financial-statements/packages/publish",
                   BuildSamplePublishRequest(),
                   cancellationToken))
        {
            await AssertProblemAsync(
                blockedPublish,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        var allowedReads = new List<HttpResponseMessage>
        {
            await admin.GetAsync("/api/v1/financial-statements/package?fiscalYearId=1", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/sofp?fiscalYearId=1", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/sopl?fiscalYearId=1", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/soce?fiscalYearId=1", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/cash-flow?fiscalYearId=1", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/drilldown?reportMappingVersionId=1&lineCode=BS-CASH-01&fromDate=2026-01-01&toDate=2026-12-31", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Print", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Export", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/packages", cancellationToken),
            await admin.GetAsync("/api/v1/financial-statements/packages/1", cancellationToken)
        };

        try
        {
            Assert.All(allowedReads, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        }
        finally
        {
            foreach (var response in allowedReads)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task EndToEndFinancialStatementsWorkflowAndDisclaimerWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FinancialStatementTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "fs-admin", "Fs-Admin-2026!", cancellationToken);

        // 400 on invalid dimensionKind and invalid print-model purpose
        using (var invalidDim = await admin.GetAsync(
                   "/api/v1/financial-statements/package?fiscalYearId=1&dimensionKind=NotADimension",
                   cancellationToken))
        {
            await AssertProblemAsync(invalidDim, HttpStatusCode.BadRequest, FinancialStatementRules.InvalidInputErrorCode, cancellationToken);
        }

        using (var invalidPurpose = await admin.GetAsync(
                   "/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Fax",
                   cancellationToken))
        {
            await AssertProblemAsync(invalidPurpose, HttpStatusCode.BadRequest, FinancialStatementRules.InvalidInputErrorCode, cancellationToken);
        }

        // 1. GET full 4-statement package with comparative & notes
        FinancialStatementPackageResponse package;
        using (var packageResp = await admin.GetAsync(
                   "/api/v1/financial-statements/package?fiscalYearId=1&comparativeFiscalYearId=2&includeNotes=true",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, packageResp.StatusCode);
            package = await packageResp.Content.ReadFromJsonAsync<FinancialStatementPackageResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Package response was empty.");
        }

        Assert.Equal("FY2026", package.FiscalYearCode);
        Assert.True(package.HasComparative);
        Assert.True(package.Sofp.IsBalanced);
        Assert.Equal(0m, package.Sofp.AccountingEquationDifference);
        Assert.True(package.Soce.IsReconciled);
        Assert.True(package.CashFlows.IsReconciled);
        Assert.False(string.IsNullOrWhiteSpace(package.ContentSha256));
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, package.LegalClaimDisclaimer);
        Assert.Contains("PR-IFRS", package.LegalClaimDisclaimer, StringComparison.Ordinal);
        Assert.Contains("PR-MARKET", package.LegalClaimDisclaimer, StringComparison.Ordinal);
        Assert.NotNull(package.Notes);
        Assert.Single(package.Notes.ActivePolicies);

        // 2. GET individual statements (SOFP, SOPL, SOCE, Cash Flow)
        using (var sofpResp = await admin.GetAsync("/api/v1/financial-statements/sofp?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, sofpResp.StatusCode);
            var sofp = await sofpResp.Content.ReadFromJsonAsync<StatementOfFinancialPositionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(sofp);
            Assert.True(sofp.IsBalanced);
            Assert.Equal(package.Sofp.TotalAssets, sofp.TotalAssets);
        }

        using (var soplResp = await admin.GetAsync("/api/v1/financial-statements/sopl?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, soplResp.StatusCode);
            var sopl = await soplResp.Content.ReadFromJsonAsync<StatementOfProfitOrLossResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(sopl);
            Assert.Equal(package.Sopl.NetIncome, sopl.NetIncome);
        }

        using (var soceResp = await admin.GetAsync("/api/v1/financial-statements/soce?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, soceResp.StatusCode);
            var soce = await soceResp.Content.ReadFromJsonAsync<StatementOfChangesInEquityResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(soce);
            Assert.True(soce.IsReconciled);
            Assert.Equal(package.Soce.ClosingEquity, soce.ClosingEquity);
        }

        using (var cfResp = await admin.GetAsync("/api/v1/financial-statements/cash-flow?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, cfResp.StatusCode);
            var cf = await cfResp.Content.ReadFromJsonAsync<StatementOfCashFlowsResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(cf);
            Assert.True(cf.IsReconciled);
            Assert.Equal(package.CashFlows.ClosingCash, cf.ClosingCash);
        }

        // 3. GET line-to-GL drilldown
        using (var drilldownResp = await admin.GetAsync(
                   "/api/v1/financial-statements/drilldown?reportMappingVersionId=1&lineCode=BS-CASH-01&fromDate=2026-01-01&toDate=2026-12-31",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, drilldownResp.StatusCode);
            var drilldown = await drilldownResp.Content.ReadFromJsonAsync<FinancialStatementDrilldownResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(drilldown);
            Assert.Equal("BS-CASH-01", drilldown.LineCode);
            Assert.Single(drilldown.Entries);
            Assert.Equal("JV-2026-0001", drilldown.Entries[0].JournalEntryNumber);
        }

        // 4. GET package print-model for both Print and Export
        foreach (var purpose in new[] { "Print", "Export" })
        {
            using var printModelResp = await admin.GetAsync(
                $"/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose={purpose}",
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, printModelResp.StatusCode);
            var printModel = await printModelResp.Content.ReadFromJsonAsync<FinancialStatementPrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(printModel);
            Assert.Equal("LFT", printModel.Context.CompanyCode);
            Assert.Equal("JOD", printModel.Context.BaseCurrencyCode);
            Assert.Equal(purpose, printModel.Purpose);
            Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, printModel.LegalClaimDisclaimer);
            Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, printModel.Package.LegalClaimDisclaimer);
            Assert.True(printModel.Package.Sofp.IsBalanced);
        }

        // 5. POST publish immutable package
        var publishCommandId = Guid.NewGuid();
        PublishedFinancialStatementPackageDetailResponse published;
        using (var publishResp = await admin.PostAsJsonAsync(
                   "/api/v1/financial-statements/packages/publish",
                   BuildSamplePublishRequest(commandId: publishCommandId),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, publishResp.StatusCode);
            published = await publishResp.Content.ReadFromJsonAsync<PublishedFinancialStatementPackageDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Publish response was empty.");
        }

        Assert.Equal("FS-FY2026-ANNUAL", published.Summary.PackageCode);
        Assert.Equal("Published", published.Summary.Status);
        Assert.Equal(publishCommandId, published.Summary.CommandId);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, published.Summary.LegalClaimDisclaimer);
        Assert.NotEmpty(published.Lines);

        // 6. GET list published packages
        using (var listResp = await admin.GetAsync(
                   "/api/v1/financial-statements/packages?fiscalYearId=1",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var list = await listResp.Content.ReadFromJsonAsync<IReadOnlyList<PublishedFinancialStatementPackageSummaryResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(list);
            var summary = Assert.Single(list);
            Assert.Equal(published.Summary.Id, summary.Id);
            Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, summary.LegalClaimDisclaimer);
        }

        // 7. GET published package detail
        using (var detailResp = await admin.GetAsync(
                   $"/api/v1/financial-statements/packages/{published.Summary.Id}",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
            var detail = await detailResp.Content.ReadFromJsonAsync<PublishedFinancialStatementPackageDetailResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(detail);
            Assert.Equal(published.Summary.Id, detail.Summary.Id);
            Assert.Equal(published.Summary.ContentSha256, detail.Summary.ContentSha256);
            Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, detail.Summary.LegalClaimDisclaimer);
        }

        // 404 for unknown published package ID
        using (var missingResp = await admin.GetAsync(
                   "/api/v1/financial-statements/packages/999999",
                   cancellationToken))
        {
            await AssertProblemAsync(missingResp, HttpStatusCode.NotFound, FinancialStatementService.ResourceNotFoundErrorCode, cancellationToken);
        }
    }

    [Fact]
    public async Task OpenApiDocumentPublishesAllFinancialStatementRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FinancialStatementTestWebApplicationFactory(enableOpenApi: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        (string Path, string Method)[] expectedOperations =
        [
            ("/api/v1/financial-statements/package", "get"),
            ("/api/v1/financial-statements/sofp", "get"),
            ("/api/v1/financial-statements/sopl", "get"),
            ("/api/v1/financial-statements/soce", "get"),
            ("/api/v1/financial-statements/cash-flow", "get"),
            ("/api/v1/financial-statements/drilldown", "get"),
            ("/api/v1/financial-statements/package/print-model", "get"),
            ("/api/v1/financial-statements/packages", "get"),
            ("/api/v1/financial-statements/packages/{packageId}", "get"),
            ("/api/v1/financial-statements/packages/publish", "post")
        ];

        Assert.Equal(10, expectedOperations.Length);
        foreach (var (path, method) in expectedOperations)
        {
            Assert.True(paths.TryGetProperty(path, out var pathItem), $"OpenAPI document is missing path '{path}'.");
            Assert.True(pathItem.TryGetProperty(method, out _), $"OpenAPI document is missing '{method.ToUpperInvariant()} {path}'.");
        }
    }

    private static async Task<List<HttpResponseMessage>> SendAllFinancialStatementRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken) =>
    [
        await client.GetAsync("/api/v1/financial-statements/package?fiscalYearId=1", cancellationToken),
        await client.GetAsync("/api/v1/financial-statements/sofp?fiscalYearId=1", cancellationToken),
        await client.GetAsync("/api/v1/financial-statements/sopl?fiscalYearId=1", cancellationToken),
        await client.GetAsync("/api/v1/financial-statements/soce?fiscalYearId=1", cancellationToken),
        await client.GetAsync("/api/v1/financial-statements/cash-flow?fiscalYearId=1", cancellationToken),
        await client.GetAsync("/api/v1/financial-statements/drilldown?reportMappingVersionId=1&lineCode=BS-CASH-01&fromDate=2026-01-01&toDate=2026-12-31", cancellationToken),
        await client.GetAsync("/api/v1/financial-statements/package/print-model?fiscalYearId=1&purpose=Print", cancellationToken),
        await client.GetAsync("/api/v1/financial-statements/packages", cancellationToken),
        await client.GetAsync("/api/v1/financial-statements/packages/1", cancellationToken),
        await client.PostAsJsonAsync("/api/v1/financial-statements/packages/publish", BuildSamplePublishRequest(), cancellationToken)
    ];

    private static PublishFinancialStatementPackageRequest BuildSamplePublishRequest(Guid? commandId = null) =>
        new(
            CommandId: commandId ?? Guid.NewGuid(),
            PackageCode: "FS-FY2026-ANNUAL",
            FiscalYearId: 1,
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            ComparativeFiscalYearId: 2,
            ComparativeFromDate: new DateOnly(2025, 1, 1),
            ComparativeToDate: new DateOnly(2025, 12, 31),
            ReportMappingVersionId: 1,
            WorkflowApprovalRequestId: null);

    private static async Task<HttpClient> AuthenticatedAsync(
        FinancialStatementTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "fs-integration-test"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.AccessToken);
        return client;
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        Assert.Equal(expectedCode, document.RootElement.GetProperty("code").GetString());
    }

    private sealed class FinancialStatementTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;
        private readonly bool _enableOpenApi;

        public FinancialStatementTestWebApplicationFactory(
            bool maintenanceModeEnabled = false,
            bool enableOpenApi = false,
            bool seedPublishedPackage = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            _enableOpenApi = enableOpenApi;
            var passwordHasher = new AspNetPasswordHashService();
            IdentityStore = new FinancialStatementTestIdentityStore(Store, passwordHasher);
            StatementStore = new InMemoryFinancialStatementStore(seedPublishedPackage);
            CompanyStore = new TestReportCompanySettingsStore();
        }

        public FinancialStatementTestIdentityStore IdentityStore { get; }

        public InMemoryFinancialStatementStore StatementStore { get; }

        public TestReportCompanySettingsStore CompanyStore { get; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            if (_enableOpenApi)
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["OpenApi:Enabled"] = "true"
                    });
                });
            }

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserIdentityStore>();
                services.AddSingleton<IUserIdentityStore>(IdentityStore);
                services.RemoveAll<ICompanySettingsStore>();
                services.AddSingleton<ICompanySettingsStore>(CompanyStore);
                services.RemoveAll<IFinancialStatementStore>();
                services.AddSingleton<IFinancialStatementStore>(StatementStore);
                services.RemoveAll<IFinancialStatementService>();
                services.AddScoped<IFinancialStatementService>(sp =>
                    new FinancialStatementService(StatementStore, workflowApprovalGate: null, sp.GetService<TimeProvider>()));

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class FinancialStatementTestIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public FinancialStatementTestIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [801] = new(
                    801,
                    1,
                    "fs-admin",
                    "Financial Statements Administrator",
                    passwordHasher.HashPassword("Fs-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.ReportsView,
                        PermissionKeys.ReportsPrint,
                        PermissionKeys.ReportsExport,
                        PermissionKeys.FinancialStatementsPublish
                    ]),
                [802] = new(
                    802,
                    1,
                    "fs-none",
                    "No Financial Statement Permissions",
                    passwordHasher.HashPassword("Fs-None-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AccountsView]),
                [803] = new(
                    803,
                    1,
                    "fs-viewer",
                    "Financial Statements Viewer",
                    passwordHasher.HashPassword("Fs-Viewer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.ReportsView]),
                [804] = new(
                    804,
                    1,
                    "fs-printer",
                    "Financial Statements Printer",
                    passwordHasher.HashPassword("Fs-Printer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.ReportsView, PermissionKeys.ReportsPrint]),
                [805] = new(
                    805,
                    1,
                    "fs-exporter",
                    "Financial Statements Exporter",
                    passwordHasher.HashPassword("Fs-Exporter-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.ReportsView, PermissionKeys.ReportsExport]),
                [806] = new(
                    806,
                    1,
                    "fs-publisher",
                    "Financial Statements Publisher",
                    passwordHasher.HashPassword("Fs-Publisher-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.FinancialStatementsPublish])
            };
        }

        public Task<SecurityUser?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
        {
            var local = _users.Values.SingleOrDefault(
                user => string.Equals(user.Username, username, StringComparison.Ordinal));
            return local is not null
                ? Task.FromResult<SecurityUser?>(local)
                : _inner.FindByUsernameAsync(username, cancellationToken);
        }

        public Task<SecurityUser?> FindByIdAsync(long userId, CancellationToken cancellationToken) =>
            _users.TryGetValue(userId, out var user)
                ? Task.FromResult<SecurityUser?>(user)
                : _inner.FindByIdAsync(userId, cancellationToken);

        public Task<AuthenticationFailureState> RecordFailedLoginAsync(
            long userId,
            int maxFailedAccessAttempts,
            TimeSpan lockoutDuration,
            DateTime nowUtc,
            CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.FromResult(new AuthenticationFailureState(1, null, false))
                : _inner.RecordFailedLoginAsync(userId, maxFailedAccessAttempts, lockoutDuration, nowUtc, cancellationToken);

        public Task RecordSuccessfulLoginAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.CompletedTask
                : _inner.RecordSuccessfulLoginAsync(userId, nowUtc, cancellationToken);

        public Task UpdatePasswordHashAsync(long userId, string passwordHash, CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.CompletedTask
                : _inner.UpdatePasswordHashAsync(userId, passwordHash, cancellationToken);

        public Task WriteSecurityAuditAsync(SecurityAuditEntry auditEntry, CancellationToken cancellationToken) =>
            _inner.WriteSecurityAuditAsync(auditEntry, cancellationToken);
    }

    private sealed class InMemoryFinancialStatementStore : IFinancialStatementStore
    {
        private readonly object _gate = new();
        private readonly List<PublishedFinancialStatementPackageDetailDto> _published = [];
        private long _nextPackageId = 1;
        private long _nextLineId = 100;

        public InMemoryFinancialStatementStore(bool seedPublishedPackage)
        {
            if (seedPublishedPackage)
            {
                var seeded = PublishInternal(
                    companyId: 1,
                    new PublishFinancialStatementPackageCommand(
                        CommandId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
                        PackageCode: "FS-FY2026-SEED",
                        FiscalYearId: 1,
                        FromDate: new DateOnly(2026, 1, 1),
                        ToDate: new DateOnly(2026, 12, 31),
                        ReportMappingVersionId: 1),
                    resolvedWorkflowRequestId: null,
                    userId: 801,
                    occurredAtUtc: new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
                _published.Add(seeded);
            }
        }

        public Task<FinancialStatementPackageDto> GeneratePackageAsync(
            long companyId,
            GenerateFinancialStatementQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(BuildSamplePackage(companyId, query));
            }
        }

        public Task<FinancialStatementNotesDto> GetNotesAsync(
            long companyId,
            long? fiscalYearId,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(BuildSampleNotes(asOfDate, fiscalYearId ?? 1));
            }
        }

        public Task<FinancialStatementDrilldownDto> GetLineDrilldownAsync(
            long companyId,
            FinancialStatementDrilldownQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var drilldown = new FinancialStatementDrilldownDto(
                    ReportMappingVersionId: query.ReportMappingVersionId,
                    MappingCode: "IFRS-CORE-2026",
                    StatementKind: ReportStatementKind.StatementOfFinancialPosition,
                    SectionCode: "CURRENT_ASSETS",
                    LineCode: query.LineCode,
                    NameEn: "Cash and Cash Equivalents",
                    NameAr: "النقد وما في حكمه",
                    FromDate: query.FromDate,
                    ToDate: query.ToDate,
                    DimensionKind: query.DimensionKind,
                    DimensionId: query.DimensionId,
                    DimensionLabel: null,
                    TotalDebit: 15000.000m,
                    TotalCredit: 0m,
                    SignedLineAmount: 15000.000m,
                    Entries:
                    [
                        new FinancialStatementDrilldownEntryDto(
                            JournalEntryId: 501,
                            JournalEntryNumber: "JV-2026-0001",
                            PostingDate: new DateOnly(2026, 3, 15),
                            JournalType: JournalType.General,
                            JournalStatus: JournalStatus.Posted,
                            JournalEntryLineId: 5001,
                            LineNo: 1,
                            AccountId: 1010,
                            AccountCode: "1010",
                            AccountNameEn: "Main Cash",
                            AccountNameAr: "الصندوق الرئيسي",
                            Debit: 15000.000m,
                            Credit: 0m,
                            Description: "Customer cash collection",
                            ReferenceNo: "RCPT-2026-001")
                    ]);
                return Task.FromResult(drilldown);
            }
        }

        public Task<PublishedFinancialStatementPackageDetailDto> PublishPackageAsync(
            long companyId,
            PublishFinancialStatementPackageCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            string? expectedContentSha256 = null)
        {
            lock (_gate)
            {
                var existing = _published.FirstOrDefault(
                    item => item.Summary.CompanyId == companyId && item.Summary.CommandId == command.CommandId);
                if (existing is not null)
                {
                    return Task.FromResult(existing);
                }

                var created = PublishInternal(companyId, command, resolvedWorkflowRequestId, userId, occurredAtUtc);
                _published.Add(created);
                return Task.FromResult(created);
            }
        }

        public Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryDto>> ListPublishedPackagesAsync(
            long companyId,
            string? packageCode,
            long? fiscalYearId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var matches = _published
                    .Where(item => item.Summary.CompanyId == companyId)
                    .Where(item => string.IsNullOrWhiteSpace(packageCode) ||
                                   string.Equals(item.Summary.PackageCode, packageCode, StringComparison.OrdinalIgnoreCase))
                    .Where(item => !fiscalYearId.HasValue || item.Summary.FiscalYearId == fiscalYearId.Value)
                    .Select(item => item.Summary)
                    .ToArray();
                return Task.FromResult<IReadOnlyList<PublishedFinancialStatementPackageSummaryDto>>(matches);
            }
        }

        public Task<PublishedFinancialStatementPackageDetailDto?> GetPublishedPackageAsync(
            long companyId,
            long packageId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var match = _published.FirstOrDefault(
                    item => item.Summary.CompanyId == companyId && item.Summary.Id == packageId);
                return Task.FromResult(match);
            }
        }

        private PublishedFinancialStatementPackageDetailDto PublishInternal(
            long companyId,
            PublishFinancialStatementPackageCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc)
        {
            var package = BuildSamplePackage(
                companyId,
                new GenerateFinancialStatementQuery(
                    FiscalYearId: command.FiscalYearId ?? 1,
                    FromDate: command.FromDate,
                    ToDate: command.ToDate,
                    ComparativeFiscalYearId: command.ComparativeFiscalYearId,
                    ComparativeFromDate: command.ComparativeFromDate,
                    ComparativeToDate: command.ComparativeToDate,
                    ReportMappingVersionId: command.ReportMappingVersionId ?? 1,
                    IncludeNotes: true));

            var id = _nextPackageId++;
            var version = _published.Count(p =>
                p.Summary.CompanyId == companyId &&
                string.Equals(p.Summary.PackageCode, command.PackageCode.Trim(), StringComparison.OrdinalIgnoreCase)) + 1;

            var summary = new PublishedFinancialStatementPackageSummaryDto(
                Id: id,
                CompanyId: companyId,
                PackageCode: command.PackageCode.Trim(),
                VersionNumber: version,
                FiscalYearId: package.FiscalYearId,
                FiscalYearCode: package.FiscalYearCode,
                ComparativeFiscalYearId: package.ComparativeFiscalYearId,
                ComparativeFiscalYearCode: package.ComparativeFiscalYearCode,
                FromDate: package.FromDate,
                ToDate: package.ToDate,
                ComparativeFromDate: package.ComparativeFromDate,
                ComparativeToDate: package.ComparativeToDate,
                ReportMappingVersionId: package.ReportMappingVersionId,
                MappingCompletenessSha256: package.MappingCompletenessSha256,
                EntityProfile: package.EntityProfile,
                DimensionKind: package.DimensionKind,
                DimensionId: package.DimensionId,
                Status: FinancialStatementPackageStatus.Published,
                IsYearClosed: package.IsYearClosed,
                TotalAssets: package.Sofp.TotalAssets,
                TotalLiabilities: package.Sofp.TotalLiabilities,
                TotalEquity: package.Sofp.TotalEquity,
                NetIncome: package.Sopl.NetIncome,
                ClosingCash: package.CashFlows.ClosingCash,
                ContentSha256: package.ContentSha256,
                LegalClaimDisclaimer: package.LegalClaimDisclaimer,
                WorkflowApprovalRequestId: resolvedWorkflowRequestId,
                CommandId: command.CommandId,
                PublishedByUserId: userId,
                PublishedAtUtc: occurredAtUtc,
                SupersededAtUtc: null,
                RowVersion: Convert.ToBase64String(BitConverter.GetBytes(id)));

            var lines = package.Sofp.Lines
                .Concat(package.Sopl.Lines)
                .Select(line => new PublishedFinancialStatementPackageLineDto(
                    Id: _nextLineId++,
                    StatementKind: line.StatementKind,
                    SectionCode: line.SectionCode,
                    LineCode: line.LineCode,
                    DisplayOrder: line.DisplayOrder,
                    NameEn: line.NameEn,
                    NameAr: line.NameAr ?? string.Empty,
                    LinkedPolicyCode: line.LinkedPolicyCode,
                    CurrentAmount: line.CurrentAmount,
                    ComparativeAmount: line.ComparativeAmount,
                    VarianceAmount: line.VarianceAmount,
                    VariancePercent: line.VariancePercent,
                    IsComputedTotal: line.IsComputedTotal))
                .ToArray();

            return new PublishedFinancialStatementPackageDetailDto(
                Summary: summary,
                Lines: lines,
                Package: package,
                PayloadJson: JsonSerializer.Serialize(package));
        }

        private static FinancialStatementPackageDto BuildSamplePackage(
            long companyId,
            GenerateFinancialStatementQuery query)
        {
            var hasComparative = query.ComparativeFiscalYearId.HasValue ||
                                 (query.ComparativeFromDate.HasValue && query.ComparativeToDate.HasValue);

            var lines = new List<ReportMappingLineSpec>
            {
                new("BS-CASH-01", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 10, "Cash and Cash Equivalents", "النقد وما في حكمه", AccountClass.Asset, false, "IAS-7-CF"),
                new("EQ-CAP-01", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 20, "Share Capital", "رأس المال", AccountClass.Equity, false, null),
                new("PL-REV-01", ReportStatementKind.StatementOfProfitOrLossAndOci, "REVENUE", 30, "Revenue", "الإيرادات", AccountClass.Revenue, false, "IFRS-15-REV"),
                new("PL-EXP-01", ReportStatementKind.StatementOfProfitOrLossAndOci, "EXPENSES", 40, "Operating Expenses", "المصاريف التشغيلية", AccountClass.Expense, false, null)
            };

            var mappings = new List<StatementAccountMappingEntry>
            {
                new(1010, "BS-CASH-01"),
                new(3100, "EQ-CAP-01"),
                new(4100, "PL-REV-01"),
                new(5100, "PL-EXP-01")
            };

            var currentPeriod = new StatementPeriodInput(
                Label: "FY2026",
                FromDate: query.FromDate ?? new DateOnly(2026, 1, 1),
                ToDate: query.ToDate ?? new DateOnly(2026, 12, 31),
                IsYearClosed: false,
                Accounts:
                [
                    new AccountStatementInput(1010, "1010", "Main Cash", "الصندوق الرئيسي", AccountClass.Asset, true, true, false, 15000m, 0m, 10000m, 0m, 5000m, 0m, 5000m, 0m),
                    new AccountStatementInput(3100, "3100", "Share Capital", "رأس المال", AccountClass.Equity, true, false, false, 0m, 10000m, 0m, 10000m, 0m, 0m, 0m, 0m),
                    new AccountStatementInput(4100, "4100", "Sales Revenue", "إيرادات المبيعات", AccountClass.Revenue, true, false, false, 0m, 8000m, 0m, 0m, 0m, 8000m, 0m, 8000m),
                    new AccountStatementInput(5100, "5100", "Operating Expense", "مصروف تشغيلي", AccountClass.Expense, true, false, false, 3000m, 0m, 0m, 0m, 3000m, 0m, 3000m, 0m)
                ]);

            StatementPeriodInput? comparativePeriod = hasComparative
                ? new StatementPeriodInput(
                    Label: "FY2025",
                    FromDate: query.ComparativeFromDate ?? new DateOnly(2025, 1, 1),
                    ToDate: query.ComparativeToDate ?? new DateOnly(2025, 12, 31),
                    IsYearClosed: true,
                    Accounts:
                    [
                        new AccountStatementInput(1010, "1010", "Main Cash", "الصندوق الرئيسي", AccountClass.Asset, true, true, false, 10000m, 0m, 10000m, 0m, 0m, 0m, 0m, 0m),
                        new AccountStatementInput(3100, "3100", "Share Capital", "رأس المال", AccountClass.Equity, true, false, false, 0m, 10000m, 0m, 10000m, 0m, 0m, 0m, 0m)
                    ])
                : null;

            var built = FinancialStatementRules.BuildPackage(new FinancialStatementBuildRequest(
                MappingVersionId: query.ReportMappingVersionId ?? 1,
                MappingCode: "IFRS-CORE-2026",
                MappingVersionNumber: 1,
                MappingCompletenessSha256: "mapping-completeness-sha256",
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                Lines: lines,
                AccountMappings: mappings,
                CurrentPeriod: currentPeriod,
                ComparativePeriod: comparativePeriod,
                DimensionKind: query.DimensionKind,
                DimensionId: query.DimensionId,
                DimensionLabel: null,
                IsDimensionalSubset: query.DimensionKind != FinancialStatementDimensionKind.None,
                ComparativeMappingDrifted: false));

            return new FinancialStatementPackageDto(
                CompanyId: companyId,
                FiscalYearId: query.FiscalYearId ?? 1,
                FiscalYearCode: "FY2026",
                FromDate: currentPeriod.FromDate,
                ToDate: currentPeriod.ToDate,
                IsYearClosed: false,
                ComparativeFiscalYearId: hasComparative ? (query.ComparativeFiscalYearId ?? 2) : null,
                ComparativeFiscalYearCode: hasComparative ? "FY2025" : null,
                ComparativeFromDate: comparativePeriod?.FromDate,
                ComparativeToDate: comparativePeriod?.ToDate,
                ComparativeIsYearClosed: comparativePeriod?.IsYearClosed,
                ReportMappingVersionId: query.ReportMappingVersionId ?? 1,
                MappingCode: "IFRS-CORE-2026",
                MappingVersionNumber: 1,
                MappingCompletenessSha256: "mapping-completeness-sha256",
                ComparativeReportMappingVersionId: hasComparative ? 1 : null,
                ComparativeMappingCode: hasComparative ? "IFRS-CORE-2026" : null,
                ComparativeMappingVersionNumber: hasComparative ? 1 : null,
                ComparativeMappingDrifted: false,
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                DimensionKind: query.DimensionKind,
                DimensionId: query.DimensionId,
                DimensionLabel: null,
                IsDimensionalSubset: built.IsDimensionalSubset,
                BaseCurrencyCode: "JOD",
                BaseCurrencyScale: 3,
                Sofp: built.Sofp,
                Sopl: built.Sopl,
                Soce: built.Soce,
                CashFlows: built.CashFlows,
                HasComparative: built.HasComparative,
                Warnings: built.Warnings,
                ContentSha256: built.ContentSha256,
                LegalClaimDisclaimer: built.LegalClaimDisclaimer,
                Notes: query.IncludeNotes ? BuildSampleNotes(currentPeriod.ToDate, query.FiscalYearId ?? 1) : null);
        }

        private static FinancialStatementNotesDto BuildSampleNotes(DateOnly asOfDate, long fiscalYearId) =>
            new(
                AsOfDate: asOfDate,
                ActivePolicies:
                [
                    new FinancialStatementPolicyNoteDto(
                        PolicyVersionId: 1,
                        PolicyCode: "IFRS-15-REV",
                        Title: "Revenue Recognition Policy",
                        Scope: AccountingPolicyScope.RevenueFromContracts,
                        EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                        StandardReference: "IFRS 15",
                        StandardVersion: "2026",
                        VersionNumber: 1,
                        EffectiveFrom: new DateOnly(2026, 1, 1),
                        EffectiveTo: new DateOnly(2026, 12, 31),
                        ApprovedTreatment: "Point-in-time recognition upon transfer of control.",
                        ReportMappingImpact: "Maps revenue accounts to PL-REV-01.")
                ],
                ProductionActivationGate: new ProductionActivationEvaluation(
                    Status: ProductionActivationGateStatus.Blocked,
                    HasPrIfrsSignOff: false,
                    StaleOrMissingAuthorities: ["IFRS-2026", "IFRS-JORDAN", "JO-JSC-IFRS18"],
                    BlockingReasons: ["External PR-IFRS sign-off is required."]),
                PropertyPlantAndEquipment: new FinancialStatementPpeDisclosureDto(0, 0m, 0m, 0m),
                Inventory: new FinancialStatementInventoryDisclosureDto(0, 0m, InventoryValuationMethod.WeightedAverage, new DateOnly(2026, 1, 1), false),
                CashAndBankAccounts:
                [
                    new FinancialStatementCashBankAccountDisclosureDto(1010, "1010", "Main Cash", "الصندوق الرئيسي", true, false, 15000.000m)
                ],
                PeriodCloseStatus: new FinancialStatementPeriodCloseStatusDto(
                    FiscalYearId: fiscalYearId,
                    FiscalYearCode: "FY2026",
                    IsYearClosed: false,
                    LatestYearEndCloseStatus: null,
                    ClosedAtUtc: null,
                    OpenPeriodCount: 12,
                    SoftClosedPeriodCount: 0,
                    HardClosedPeriodCount: 0));
    }
}
