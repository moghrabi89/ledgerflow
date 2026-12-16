using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Reporting;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ReportExportAuthorizationTests : IClassFixture<ReportTestWebApplicationFactory>
{
    private readonly ReportTestWebApplicationFactory _factory;

    public ReportExportAuthorizationTests(ReportTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ExportPermissionIsIndependentFromViewAndPrint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "report-exporter",
            "Secondary-2026!",
            cancellationToken);

        using var exportResponse = await client.GetAsync(
            "/api/v1/reports/general-journal/export-model?fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, exportResponse.StatusCode);

        using var printResponse = await client.GetAsync(
            "/api/v1/reports/general-journal/print-model?fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, printResponse.StatusCode);

        using var viewResponse = await client.GetAsync(
            "/api/v1/reports/general-journal?fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, viewResponse.StatusCode);
    }

    [Fact]
    public async Task ExportPurposeIsEnforcedAtApplicationBoundary()
    {
        var service = new ReportPrintModelService(
            new CompanySettingsService(new TestReportCompanySettingsStore()),
            new LedgerReportingService(new TestPostedJournalReadStore()),
            TimeProvider.System);
        var query = new GeneralJournalQuery(
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 3));

        var viewOnly = await service.GeneralJournalAsync(
            new ReportPrintActor(
                1,
                1,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.ReportsView
                }),
            query,
            TestContext.Current.CancellationToken,
            ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Forbidden, viewOnly.Status);

        var exportOnly = await service.GeneralJournalAsync(
            new ReportPrintActor(
                1,
                10,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.ReportsExport
                }),
            query,
            TestContext.Current.CancellationToken,
            ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Success, exportOnly.Status);
        Assert.NotNull(exportOnly.Value);
    }

    [Fact]
    public async Task OpenApiPublishesAllReportExportModelRoutes()
    {
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync(
            "/openapi/v1.json",
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(
            TestContext.Current.CancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: TestContext.Current.CancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        var expected = new[]
        {
            "/api/v1/reports/general-journal/export-model",
            "/api/v1/reports/general-ledger/export-model",
            "/api/v1/reports/trial-balance/export-model",
            "/api/v1/reports/account-statement/export-model",
            "/api/v1/reports/customer-statement/export-model",
            "/api/v1/reports/supplier-statement/export-model",
            "/api/v1/reports/reconciliation/ar/export-model",
            "/api/v1/reports/reconciliation/ap/export-model"
        };

        foreach (var path in expected)
        {
            Assert.True(paths.TryGetProperty(path, out var item), path);
            Assert.True(item.TryGetProperty("get", out _), path);
        }
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "REPORT-EXPORT-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
