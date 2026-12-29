using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Budgeting;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Workflow;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class BudgetingEndpointsTests
{
    [Fact]
    public async Task BudgetingRoutesRequireAuthenticationAndIndependentPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new BudgetingTestWebApplicationFactory(seedVersion: true);

        using var anonymous = factory.CreateClient();
        using var noPerms = await AuthenticatedAsync(factory, "budget-none", "Budget-None-2026!", cancellationToken);
        using var viewerOnly = await AuthenticatedAsync(factory, "budget-viewer", "Budget-Viewer-2026!", cancellationToken);
        using var printerOnly = await AuthenticatedAsync(factory, "budget-printer", "Budget-Printer-2026!", cancellationToken);
        using var exporterOnly = await AuthenticatedAsync(factory, "budget-exporter", "Budget-Exporter-2026!", cancellationToken);
        using var managerOnly = await AuthenticatedAsync(factory, "budget-manager", "Budget-Manager-2026!", cancellationToken);
        using var approverOnly = await AuthenticatedAsync(factory, "budget-approver", "Budget-Approver-2026!", cancellationToken);
        using var lockerOnly = await AuthenticatedAsync(factory, "budget-locker", "Budget-Locker-2026!", cancellationToken);

        var unauthenticatedResponses = await SendAllBudgetingRoutesAsync(anonymous, cancellationToken);
        try
        {
            Assert.Equal(12, unauthenticatedResponses.Count);
            Assert.All(unauthenticatedResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in unauthenticatedResponses)
            {
                response.Dispose();
            }
        }

        var forbiddenAllResponses = await SendAllBudgetingRoutesAsync(noPerms, cancellationToken);
        try
        {
            Assert.Equal(12, forbiddenAllResponses.Count);
            Assert.All(forbiddenAllResponses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in forbiddenAllResponses)
            {
                response.Dispose();
            }
        }

        // Budgeting.View alone allows the 4 view GET routes, denies Print/Export and all 6 writes
        foreach (var viewUrl in new[]
                 {
                     "/api/v1/budgeting/versions?fiscalYearId=1",
                     "/api/v1/budgeting/versions/1",
                     "/api/v1/budgeting/versions/1/variance",
                     "/api/v1/budgeting/versions/1/rolling-forecast"
                 })
        {
            using var ok = await viewerOnly.GetAsync(viewUrl, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        foreach (var printUrl in new[]
                 {
                     "/api/v1/budgeting/versions/1/variance/print-model?purpose=Print",
                     "/api/v1/budgeting/versions/1/variance/print-model?purpose=Export",
                     "/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Print",
                     "/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Export"
                 })
        {
            using var denied = await viewerOnly.GetAsync(printUrl, cancellationToken);
            await AssertProblemAsync(denied, HttpStatusCode.Forbidden, BudgetingService.PermissionDeniedErrorCode, cancellationToken);
        }

        var viewerWrites = await SendAllBudgetingWriteRoutesAsync(viewerOnly, cancellationToken);
        try
        {
            Assert.Equal(6, viewerWrites.Count);
            Assert.All(viewerWrites, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in viewerWrites)
            {
                response.Dispose();
            }
        }

        // Budgeting.View + Reports.Print allows Print, denies Export
        using (var varPrint = await printerOnly.GetAsync("/api/v1/budgeting/versions/1/variance/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, varPrint.StatusCode);
        }

        using (var rfPrint = await printerOnly.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, rfPrint.StatusCode);
        }

        using (var varExportDenied = await printerOnly.GetAsync("/api/v1/budgeting/versions/1/variance/print-model?purpose=Export", cancellationToken))
        {
            await AssertProblemAsync(varExportDenied, HttpStatusCode.Forbidden, BudgetingService.PermissionDeniedErrorCode, cancellationToken);
        }

        using (var rfExportDenied = await printerOnly.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Export", cancellationToken))
        {
            await AssertProblemAsync(rfExportDenied, HttpStatusCode.Forbidden, BudgetingService.PermissionDeniedErrorCode, cancellationToken);
        }

        // Budgeting.View + Reports.Export allows Export, denies Print
        using (var varExport = await exporterOnly.GetAsync("/api/v1/budgeting/versions/1/variance/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, varExport.StatusCode);
        }

        using (var rfExport = await exporterOnly.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, rfExport.StatusCode);
        }

        using (var varPrintDenied = await exporterOnly.GetAsync("/api/v1/budgeting/versions/1/variance/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(varPrintDenied, HttpStatusCode.Forbidden, BudgetingService.PermissionDeniedErrorCode, cancellationToken);
        }

        using (var rfPrintDenied = await exporterOnly.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(rfPrintDenied, HttpStatusCode.Forbidden, BudgetingService.PermissionDeniedErrorCode, cancellationToken);
        }

        // Budgeting.Manage alone allows draft creation, line replacement, and revision creation; denies View/Approve/Lock
        BudgetVersionDetailResponse managedDraft;
        using (var createOk = await managerOnly.PostAsJsonAsync(
                   "/api/v1/budgeting/versions",
                   BuildSampleCreateRequest("OPEX-MGR"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createOk.StatusCode);
            managedDraft = await createOk.Content.ReadFromJsonAsync<BudgetVersionDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Draft response was empty.");
        }

        using (var replaceOk = await managerOnly.PutAsJsonAsync(
                   $"/api/v1/budgeting/versions/{managedDraft.Summary.Id}/lines",
                   BuildSampleReplaceLinesRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, replaceOk.StatusCode);
        }

        using (var viewDenied = await managerOnly.GetAsync("/api/v1/budgeting/versions", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, viewDenied.StatusCode);
        }

        using (var approveDenied = await managerOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{managedDraft.Summary.Id}/approve",
                   new ApproveBudgetVersionRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, approveDenied.StatusCode);
        }

        using (var lockDenied = await managerOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{managedDraft.Summary.Id}/lock",
                   new LockBudgetVersionRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, lockDenied.StatusCode);
        }

        // Budgeting.Approve alone allows version and revision approval; denies create and lock
        using (var approveOk = await approverOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{managedDraft.Summary.Id}/approve",
                   new ApproveBudgetVersionRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, approveOk.StatusCode);
        }

        BudgetRevisionResponse managedRevision;
        using (var revCreateOk = await managerOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{managedDraft.Summary.Id}/revisions",
                   BuildSampleRevisionRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revCreateOk.StatusCode);
            managedRevision = await revCreateOk.Content.ReadFromJsonAsync<BudgetRevisionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Revision response was empty.");
        }

        using (var revApproveDeniedForManager = await managerOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/revisions/{managedRevision.Id}/approve",
                   new ApproveBudgetRevisionRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, revApproveDeniedForManager.StatusCode);
        }

        using (var revApproveOk = await approverOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/revisions/{managedRevision.Id}/approve",
                   new ApproveBudgetRevisionRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revApproveOk.StatusCode);
        }

        using (var approverCreateDenied = await approverOnly.PostAsJsonAsync(
                   "/api/v1/budgeting/versions",
                   BuildSampleCreateRequest("OPEX-APPR"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, approverCreateDenied.StatusCode);
        }

        using (var approverLockDenied = await approverOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{managedDraft.Summary.Id}/lock",
                   new LockBudgetVersionRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, approverLockDenied.StatusCode);
        }

        // Budgeting.Lock alone allows lock; denies create and approve
        using (var lockOk = await lockerOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{managedDraft.Summary.Id}/lock",
                   new LockBudgetVersionRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, lockOk.StatusCode);
        }

        using (var lockerCreateDenied = await lockerOnly.PostAsJsonAsync(
                   "/api/v1/budgeting/versions",
                   BuildSampleCreateRequest("OPEX-LOCK"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, lockerCreateDenied.StatusCode);
        }

        using (var lockerApproveDenied = await lockerOnly.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{managedDraft.Summary.Id}/approve",
                   new ApproveBudgetVersionRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, lockerApproveDenied.StatusCode);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksBudgetingWritesWith503WhileKeepingReadsAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new BudgetingTestWebApplicationFactory(
            maintenanceModeEnabled: true,
            seedVersion: true);
        using var admin = await AuthenticatedAsync(factory, "budget-admin", "Budget-Admin-2026!", cancellationToken);

        var blockedWrites = await SendAllBudgetingWriteRoutesAsync(admin, cancellationToken);
        try
        {
            Assert.Equal(6, blockedWrites.Count);
            foreach (var response in blockedWrites)
            {
                await AssertProblemAsync(
                    response,
                    HttpStatusCode.ServiceUnavailable,
                    "MAINTENANCE_MODE_ACTIVE",
                    cancellationToken);
            }
        }
        finally
        {
            foreach (var response in blockedWrites)
            {
                response.Dispose();
            }
        }

        var allowedReads = new List<HttpResponseMessage>
        {
            await admin.GetAsync("/api/v1/budgeting/versions?fiscalYearId=1", cancellationToken),
            await admin.GetAsync("/api/v1/budgeting/versions/1", cancellationToken),
            await admin.GetAsync("/api/v1/budgeting/versions/1/variance", cancellationToken),
            await admin.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast", cancellationToken),
            await admin.GetAsync("/api/v1/budgeting/versions/1/variance/print-model?purpose=Print", cancellationToken),
            await admin.GetAsync("/api/v1/budgeting/versions/1/variance/print-model?purpose=Export", cancellationToken),
            await admin.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Print", cancellationToken),
            await admin.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Export", cancellationToken)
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
    public async Task EndToEndBudgetingLifecycleVarianceRollingForecastAndPrintModelsWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new BudgetingTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "budget-admin", "Budget-Admin-2026!", cancellationToken);

        // 400 on invalid status filter and invalid print-model purpose
        using (var invalidStatus = await admin.GetAsync("/api/v1/budgeting/versions?status=NotAStatus", cancellationToken))
        {
            await AssertProblemAsync(invalidStatus, HttpStatusCode.BadRequest, BudgetingRules.InvalidInputErrorCode, cancellationToken);
        }

        using (var invalidPurpose = await admin.GetAsync(
                   "/api/v1/budgeting/versions/1/variance/print-model?purpose=Fax",
                   cancellationToken))
        {
            await AssertProblemAsync(invalidPurpose, HttpStatusCode.BadRequest, BudgetingRules.InvalidInputErrorCode, cancellationToken);
        }

        // 1. Create draft budget version
        BudgetVersionDetailResponse created;
        using (var createResp = await admin.PostAsJsonAsync(
                   "/api/v1/budgeting/versions",
                   BuildSampleCreateRequest("OPEX-2026"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
            created = await createResp.Content.ReadFromJsonAsync<BudgetVersionDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Create response was empty.");
        }

        Assert.Equal("OPEX-2026", created.Summary.BudgetCode);
        Assert.Equal("Draft", created.Summary.Status);
        Assert.Equal("OriginalBudget", created.Summary.Kind);
        Assert.Equal(2, created.Lines.Count);
        Assert.Equal(2000.000m, created.Summary.TotalPlannedAmount);

        // 2. Replace draft lines
        BudgetVersionDetailResponse replaced;
        using (var replaceResp = await admin.PutAsJsonAsync(
                   $"/api/v1/budgeting/versions/{created.Summary.Id}/lines",
                   BuildSampleReplaceLinesRequest(expectedRowVersion: created.Summary.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, replaceResp.StatusCode);
            replaced = await replaceResp.Content.ReadFromJsonAsync<BudgetVersionDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Replace response was empty.");
        }

        Assert.Equal(2400.000m, replaced.Summary.TotalPlannedAmount);
        Assert.Equal(2400.000m, replaced.Summary.EffectiveTotalAmount);

        // 3. List versions and get detail
        using (var listResp = await admin.GetAsync(
                   "/api/v1/budgeting/versions?fiscalYearId=1&budgetCode=OPEX-2026&status=Draft",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var list = await listResp.Content.ReadFromJsonAsync<IReadOnlyList<BudgetVersionSummaryResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(list);
            var summary = Assert.Single(list);
            Assert.Equal(created.Summary.Id, summary.Id);
        }

        using (var detailResp = await admin.GetAsync(
                   $"/api/v1/budgeting/versions/{created.Summary.Id}",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
            var detail = await detailResp.Content.ReadFromJsonAsync<BudgetVersionDetailResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(detail);
            Assert.Equal(2, detail.Lines.Count);
        }

        // 4. Approve budget version
        BudgetVersionDetailResponse approved;
        using (var approveResp = await admin.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{created.Summary.Id}/approve",
                   new ApproveBudgetVersionRequest(Guid.NewGuid(), ExpectedRowVersion: replaced.Summary.RowVersion, Reason: "CFO sign-off"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
            approved = await approveResp.Content.ReadFromJsonAsync<BudgetVersionDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Approve response was empty.");
        }

        Assert.Equal("Approved", approved.Summary.Status);
        Assert.False(string.IsNullOrWhiteSpace(approved.Summary.ContentSha256));

        // 5. Create draft revision
        BudgetRevisionResponse draftRevision;
        using (var revCreateResp = await admin.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{created.Summary.Id}/revisions",
                   BuildSampleRevisionRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revCreateResp.StatusCode);
            draftRevision = await revCreateResp.Content.ReadFromJsonAsync<BudgetRevisionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Revision create response was empty.");
        }

        Assert.Equal("Supplementary", draftRevision.Kind);
        Assert.Equal("Draft", draftRevision.Status);
        Assert.Equal(300.000m, draftRevision.NetDeltaAmount);

        // 6. Approve revision
        BudgetRevisionResponse approvedRevision;
        using (var revApproveResp = await admin.PostAsJsonAsync(
                   $"/api/v1/budgeting/revisions/{draftRevision.Id}/approve",
                   new ApproveBudgetRevisionRequest(Guid.NewGuid(), ExpectedRowVersion: draftRevision.RowVersion, Reason: "Approved supplement"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revApproveResp.StatusCode);
            approvedRevision = await revApproveResp.Content.ReadFromJsonAsync<BudgetRevisionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Revision approve response was empty.");
        }

        Assert.Equal("Approved", approvedRevision.Status);

        // 7. Lock approved budget version
        BudgetVersionDetailResponse locked;
        using (var lockResp = await admin.PostAsJsonAsync(
                   $"/api/v1/budgeting/versions/{created.Summary.Id}/lock",
                   new LockBudgetVersionRequest(Guid.NewGuid(), Reason: "Final board freeze"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);
            locked = await lockResp.Content.ReadFromJsonAsync<BudgetVersionDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Lock response was empty.");
        }

        Assert.Equal("Locked", locked.Summary.Status);
        Assert.Equal(2700.000m, locked.Summary.EffectiveTotalAmount);
        Assert.Single(locked.Revisions);

        // 8. GET Budget-vs-Actual variance report
        BudgetVarianceReportResponse variance;
        using (var varianceResp = await admin.GetAsync(
                   $"/api/v1/budgeting/versions/{created.Summary.Id}/variance?fromPeriodNo=1&toPeriodNo=2&includeUnbudgeted=true",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, varianceResp.StatusCode);
            variance = await varianceResp.Content.ReadFromJsonAsync<BudgetVarianceReportResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Variance response was empty.");
        }

        Assert.True(variance.IsReconciled);
        Assert.Equal(0m, variance.ReconciliationDifference);
        Assert.Equal(2700.000m, variance.TotalBudget);
        Assert.Equal(1600.000m, variance.TotalGlActuals);
        Assert.NotEmpty(variance.Lines);

        // 9. GET Rolling Forecast report
        RollingForecastReportResponse forecast;
        using (var forecastResp = await admin.GetAsync(
                   $"/api/v1/budgeting/versions/{created.Summary.Id}/rolling-forecast?closedThroughPeriodNo=1",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, forecastResp.StatusCode);
            forecast = await forecastResp.Content.ReadFromJsonAsync<RollingForecastReportResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Rolling forecast response was empty.");
        }

        Assert.Equal(1, forecast.ClosedThroughPeriodNo);
        Assert.Equal(2700.000m, forecast.TotalBudget);
        Assert.Equal(1100.000m, forecast.TotalActualToDate);
        Assert.Equal(1200.000m, forecast.TotalRemainingForecast);
        Assert.Equal(2300.000m, forecast.TotalFullYearForecast);

        // 10. GET Variance and Rolling Forecast print-models for Print & Export
        foreach (var purpose in new[] { "Print", "Export" })
        {
            using var varPrintResp = await admin.GetAsync(
                $"/api/v1/budgeting/versions/{created.Summary.Id}/variance/print-model?purpose={purpose}",
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, varPrintResp.StatusCode);
            var varPrint = await varPrintResp.Content.ReadFromJsonAsync<BudgetVariancePrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(varPrint);
            Assert.Equal("LFT", varPrint.Context.CompanyCode);
            Assert.Equal("JOD", varPrint.Context.BaseCurrencyCode);
            Assert.Equal(purpose, varPrint.Purpose);
            Assert.True(varPrint.Report.IsReconciled);

            using var rfPrintResp = await admin.GetAsync(
                $"/api/v1/budgeting/versions/{created.Summary.Id}/rolling-forecast/print-model?closedThroughPeriodNo=1&purpose={purpose}",
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rfPrintResp.StatusCode);
            var rfPrint = await rfPrintResp.Content.ReadFromJsonAsync<RollingForecastPrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(rfPrint);
            Assert.Equal("LFT", rfPrint.Context.CompanyCode);
            Assert.Equal("JOD", rfPrint.Context.BaseCurrencyCode);
            Assert.Equal(purpose, rfPrint.Purpose);
            Assert.Equal(2300.000m, rfPrint.Report.TotalFullYearForecast);
        }

        // 404 for unknown version ID
        using (var missingResp = await admin.GetAsync("/api/v1/budgeting/versions/999999", cancellationToken))
        {
            await AssertProblemAsync(missingResp, HttpStatusCode.NotFound, BudgetingService.ResourceNotFoundErrorCode, cancellationToken);
        }
    }

    [Fact]
    public async Task OpenApiDocumentPublishesAllBudgetingRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new BudgetingTestWebApplicationFactory(enableOpenApi: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        (string Path, string Method)[] expectedOperations =
        [
            ("/api/v1/budgeting/versions", "get"),
            ("/api/v1/budgeting/versions/{versionId}", "get"),
            ("/api/v1/budgeting/versions", "post"),
            ("/api/v1/budgeting/versions/{versionId}/lines", "put"),
            ("/api/v1/budgeting/versions/{versionId}/approve", "post"),
            ("/api/v1/budgeting/versions/{versionId}/lock", "post"),
            ("/api/v1/budgeting/versions/{versionId}/revisions", "post"),
            ("/api/v1/budgeting/revisions/{revisionId}/approve", "post"),
            ("/api/v1/budgeting/versions/{versionId}/variance", "get"),
            ("/api/v1/budgeting/versions/{versionId}/rolling-forecast", "get"),
            ("/api/v1/budgeting/versions/{versionId}/variance/print-model", "get"),
            ("/api/v1/budgeting/versions/{versionId}/rolling-forecast/print-model", "get")
        ];

        Assert.Equal(12, expectedOperations.Length);
        foreach (var (path, method) in expectedOperations)
        {
            Assert.True(paths.TryGetProperty(path, out var pathItem), $"OpenAPI document is missing path '{path}'.");
            Assert.True(pathItem.TryGetProperty(method, out _), $"OpenAPI document is missing '{method.ToUpperInvariant()} {path}'.");
        }
    }

    private static async Task<List<HttpResponseMessage>> SendAllBudgetingRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken) =>
    [
        await client.GetAsync("/api/v1/budgeting/versions?fiscalYearId=1", cancellationToken),
        await client.GetAsync("/api/v1/budgeting/versions/1", cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/versions", BuildSampleCreateRequest("OPEX-AUTH"), cancellationToken),
        await client.PutAsJsonAsync("/api/v1/budgeting/versions/1/lines", BuildSampleReplaceLinesRequest(), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/versions/1/approve", new ApproveBudgetVersionRequest(Guid.NewGuid()), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/versions/1/lock", new LockBudgetVersionRequest(Guid.NewGuid()), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/versions/1/revisions", BuildSampleRevisionRequest(), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/revisions/1/approve", new ApproveBudgetRevisionRequest(Guid.NewGuid()), cancellationToken),
        await client.GetAsync("/api/v1/budgeting/versions/1/variance", cancellationToken),
        await client.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast", cancellationToken),
        await client.GetAsync("/api/v1/budgeting/versions/1/variance/print-model?purpose=Print", cancellationToken),
        await client.GetAsync("/api/v1/budgeting/versions/1/rolling-forecast/print-model?purpose=Print", cancellationToken)
    ];

    private static async Task<List<HttpResponseMessage>> SendAllBudgetingWriteRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken) =>
    [
        await client.PostAsJsonAsync("/api/v1/budgeting/versions", BuildSampleCreateRequest("OPEX-WRITE"), cancellationToken),
        await client.PutAsJsonAsync("/api/v1/budgeting/versions/1/lines", BuildSampleReplaceLinesRequest(), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/versions/1/approve", new ApproveBudgetVersionRequest(Guid.NewGuid()), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/versions/1/lock", new LockBudgetVersionRequest(Guid.NewGuid()), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/versions/1/revisions", BuildSampleRevisionRequest(), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/budgeting/revisions/1/approve", new ApproveBudgetRevisionRequest(Guid.NewGuid()), cancellationToken)
    ];

    private static CreateBudgetVersionDraftRequest BuildSampleCreateRequest(string budgetCode) =>
        new(
            CommandId: Guid.NewGuid(),
            FiscalYearId: 1,
            BudgetCode: budgetCode,
            NameEn: "Operating Budget 2026",
            NameAr: "الموازنة التشغيلية 2026",
            Kind: "OriginalBudget",
            WarningThresholdPercent: 85.00m,
            ExceededThresholdPercent: 100.00m,
            Notes: "Initial FY2026 draft",
            Lines:
            [
                new BudgetLineInputContract(AccountId: 5100, AccountingPeriodId: 1, PlannedAmount: 1000.000m),
                new BudgetLineInputContract(AccountId: 5100, AccountingPeriodId: 2, PlannedAmount: 1000.000m)
            ]);

    private static ReplaceBudgetVersionLinesRequest BuildSampleReplaceLinesRequest(string? expectedRowVersion = null) =>
        new(
            CommandId: Guid.NewGuid(),
            ExpectedRowVersion: expectedRowVersion,
            Lines:
            [
                new BudgetLineInputContract(AccountId: 5100, AccountingPeriodId: 1, PlannedAmount: 1200.000m),
                new BudgetLineInputContract(AccountId: 5100, AccountingPeriodId: 2, PlannedAmount: 1200.000m)
            ],
            Notes: "Updated FY2026 draft");

    private static CreateBudgetRevisionDraftRequest BuildSampleRevisionRequest() =>
        new(
            CommandId: Guid.NewGuid(),
            Kind: "Supplementary",
            Reason: "Q1 utility tariff increase",
            Lines:
            [
                new BudgetRevisionLineInputContract(AccountId: 5100, AccountingPeriodId: 1, DeltaAmount: 300.000m)
            ]);

    private static async Task<HttpClient> AuthenticatedAsync(
        BudgetingTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "budgeting-integration-test"),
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

    private sealed class BudgetingTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;
        private readonly bool _enableOpenApi;

        public BudgetingTestWebApplicationFactory(
            bool maintenanceModeEnabled = false,
            bool enableOpenApi = false,
            bool seedVersion = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            _enableOpenApi = enableOpenApi;
            var passwordHasher = new AspNetPasswordHashService();
            IdentityStore = new BudgetingTestIdentityStore(Store, passwordHasher);
            BudgetingStore = new InMemoryBudgetingStore(seedVersion);
            CompanyStore = new TestReportCompanySettingsStore();
        }

        public BudgetingTestIdentityStore IdentityStore { get; }

        public InMemoryBudgetingStore BudgetingStore { get; }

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
                services.RemoveAll<IWorkflowStore>();
                services.AddSingleton<IWorkflowStore>(new NoWorkflowPolicyStore());
                services.RemoveAll<IBudgetingStore>();
                services.AddSingleton<IBudgetingStore>(BudgetingStore);

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class NoWorkflowPolicyStore : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowPolicyDefinition?>(null);

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowSnapshot?>(null);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowSnapshot?>(null);

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
            long companyId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
            long companyId,
            long delegateUserId,
            string requiredPermission,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);

        public Task<WorkflowStoreWriteResult> SubmitAsync(
            long companyId,
            Guid correlationId,
            DateTime occurredAtUtc,
            WorkflowSubmissionMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> DecideAsync(
            long companyId,
            long workflowId,
            Guid correlationId,
            WorkflowDecisionMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> OverrideAsync(
            long companyId,
            long workflowId,
            Guid correlationId,
            WorkflowOverrideMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class BudgetingTestIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public BudgetingTestIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [901] = new(
                    901,
                    1,
                    "budget-admin",
                    "Budgeting Administrator",
                    passwordHasher.HashPassword("Budget-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.BudgetingView,
                        PermissionKeys.BudgetingManage,
                        PermissionKeys.BudgetingApprove,
                        PermissionKeys.BudgetingLock,
                        PermissionKeys.ReportsPrint,
                        PermissionKeys.ReportsExport
                    ]),
                [902] = new(
                    902,
                    1,
                    "budget-none",
                    "No Budgeting Permissions",
                    passwordHasher.HashPassword("Budget-None-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AccountsView]),
                [903] = new(
                    903,
                    1,
                    "budget-viewer",
                    "Budgeting Viewer",
                    passwordHasher.HashPassword("Budget-Viewer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.BudgetingView]),
                [904] = new(
                    904,
                    1,
                    "budget-printer",
                    "Budgeting Printer",
                    passwordHasher.HashPassword("Budget-Printer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.BudgetingView, PermissionKeys.ReportsPrint]),
                [905] = new(
                    905,
                    1,
                    "budget-exporter",
                    "Budgeting Exporter",
                    passwordHasher.HashPassword("Budget-Exporter-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.BudgetingView, PermissionKeys.ReportsExport]),
                [906] = new(
                    906,
                    1,
                    "budget-manager",
                    "Budgeting Manager",
                    passwordHasher.HashPassword("Budget-Manager-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.BudgetingManage]),
                [907] = new(
                    907,
                    1,
                    "budget-approver",
                    "Budgeting Approver",
                    passwordHasher.HashPassword("Budget-Approver-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.BudgetingApprove]),
                [908] = new(
                    908,
                    1,
                    "budget-locker",
                    "Budgeting Locker",
                    passwordHasher.HashPassword("Budget-Locker-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.BudgetingLock])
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

    private sealed class InMemoryBudgetingStore : IBudgetingStore
    {
        private readonly object _gate = new();
        private readonly List<BudgetVersionState> _versions = [];
        private readonly List<BudgetRevisionState> _revisions = [];
        private long _nextVersionId = 1;
        private long _nextLineId = 1;
        private long _nextRevisionId = 1;
        private long _nextRevisionLineId = 1;
        private long _rowVersionCounter = 1;

        public InMemoryBudgetingStore(bool seedVersion)
        {
            if (seedVersion)
            {
                var seeded = CreateDraftInternal(
                    companyId: 1,
                    new CreateBudgetVersionDraftCommand(
                        CommandId: Guid.Parse("22222222-2222-2222-2222-222222222222"),
                        FiscalYearId: 1,
                        BudgetCode: "OPEX-SEED",
                        NameEn: "Seed Operating Budget 2026",
                        NameAr: "الموازنة التشغيلية التمهيدية 2026",
                        Kind: BudgetVersionKind.OriginalBudget,
                        Lines:
                        [
                            new BudgetLineDraftInput(5100, 1, BudgetDimensionSlice.Unassigned, 1200.000m),
                            new BudgetLineDraftInput(5100, 2, BudgetDimensionSlice.Unassigned, 1200.000m)
                        ]),
                    userId: 901,
                    occurredAtUtc: new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
                _versions.Add(seeded);
            }
        }

        public Task<IReadOnlyList<BudgetVersionSummaryDto>> ListVersionsAsync(
            long companyId,
            long? fiscalYearId,
            string? budgetCode,
            BudgetVersionStatus? status,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var matches = _versions
                    .Where(v => v.CompanyId == companyId)
                    .Where(v => !fiscalYearId.HasValue || v.FiscalYearId == fiscalYearId.Value)
                    .Where(v => string.IsNullOrWhiteSpace(budgetCode) ||
                                string.Equals(v.BudgetCode, budgetCode, StringComparison.OrdinalIgnoreCase))
                    .Where(v => !status.HasValue || v.Status == status.Value)
                    .Select(ToSummary)
                    .ToArray();
                return Task.FromResult<IReadOnlyList<BudgetVersionSummaryDto>>(matches);
            }
        }

        public Task<BudgetVersionDetailDto?> GetVersionDetailAsync(
            long companyId,
            long budgetVersionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var match = _versions.FirstOrDefault(v => v.CompanyId == companyId && v.Id == budgetVersionId);
                return Task.FromResult(match is null ? null : ToDetail(match));
            }
        }

        public Task<BudgetVersionApprovalWorkflowContext?> GetVersionApprovalWorkflowContextAsync(
            long companyId,
            long budgetVersionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var match = _versions.FirstOrDefault(v => v.CompanyId == companyId && v.Id == budgetVersionId);
                if (match is null)
                {
                    return Task.FromResult<BudgetVersionApprovalWorkflowContext?>(null);
                }

                var sha = ComputeVersionSha(match);
                return Task.FromResult<BudgetVersionApprovalWorkflowContext?>(new BudgetVersionApprovalWorkflowContext(
                    match.Id,
                    match.BudgetCode,
                    match.VersionNumber,
                    match.Kind,
                    match.Status,
                    sha,
                    Convert.FromBase64String(match.RowVersion)));
            }
        }

        public Task<BudgetRevisionApprovalWorkflowContext?> GetRevisionApprovalWorkflowContextAsync(
            long companyId,
            long budgetRevisionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var match = _revisions.FirstOrDefault(r => r.CompanyId == companyId && r.Id == budgetRevisionId);
                if (match is null)
                {
                    return Task.FromResult<BudgetRevisionApprovalWorkflowContext?>(null);
                }

                return Task.FromResult<BudgetRevisionApprovalWorkflowContext?>(new BudgetRevisionApprovalWorkflowContext(
                    match.Id,
                    match.BudgetVersionId,
                    match.RevisionNo,
                    match.Kind,
                    match.Status,
                    match.NetDeltaAmount,
                    Convert.FromBase64String(match.RowVersion)));
            }
        }

        public Task<BudgetVersionDetailDto> CreateVersionDraftAsync(
            long companyId,
            CreateBudgetVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existing = _versions.FirstOrDefault(v => v.CompanyId == companyId && v.CommandId == command.CommandId);
                if (existing is not null)
                {
                    return Task.FromResult(ToDetail(existing));
                }

                var created = CreateDraftInternal(companyId, command, userId, occurredAtUtc);
                _versions.Add(created);
                return Task.FromResult(ToDetail(created));
            }
        }

        public Task<BudgetVersionDetailDto> ReplaceVersionDraftLinesAsync(
            long companyId,
            ReplaceBudgetVersionLinesCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var version = FindVersionOrThrow(companyId, command.BudgetVersionId);
                if (version.Status != BudgetVersionStatus.Draft)
                {
                    throw new BudgetingDomainException("BUDGET_INVALID_STATE", "Only Draft budget versions can be edited.");
                }

                version.Lines.Clear();
                foreach (var input in command.Lines ?? [])
                {
                    version.Lines.Add(CreateLineState(version.Id, input));
                }

                version.Notes = command.Notes ?? version.Notes;
                version.RowVersion = NextRowVersion();
                return Task.FromResult(ToDetail(version));
            }
        }

        public Task<BudgetVersionDetailDto> ApproveVersionAsync(
            long companyId,
            ApproveBudgetVersionCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            string? expectedContentSha256 = null)
        {
            lock (_gate)
            {
                var version = FindVersionOrThrow(companyId, command.BudgetVersionId);
                if (version.Status != BudgetVersionStatus.Draft)
                {
                    throw new BudgetingDomainException("BUDGET_INVALID_STATE", "Only Draft budget versions can be approved.");
                }

                version.Status = BudgetVersionStatus.Approved;
                version.ContentSha256 = ComputeVersionSha(version);
                version.WorkflowApprovalRequestId = resolvedWorkflowRequestId;
                version.ApprovedByUserId = userId;
                version.ApprovedAtUtc = occurredAtUtc;
                version.RowVersion = NextRowVersion();
                return Task.FromResult(ToDetail(version));
            }
        }

        public Task<BudgetVersionDetailDto> LockVersionAsync(
            long companyId,
            LockBudgetVersionCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var version = FindVersionOrThrow(companyId, command.BudgetVersionId);
                if (version.Status != BudgetVersionStatus.Approved)
                {
                    throw new BudgetingDomainException("BUDGET_INVALID_STATE", "Only Approved budget versions can be locked.");
                }

                version.Status = BudgetVersionStatus.Locked;
                version.LockedByUserId = userId;
                version.LockedAtUtc = occurredAtUtc;
                version.RowVersion = NextRowVersion();
                return Task.FromResult(ToDetail(version));
            }
        }

        public Task<BudgetRevisionDto> CreateRevisionDraftAsync(
            long companyId,
            CreateBudgetRevisionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var version = FindVersionOrThrow(companyId, command.BudgetVersionId);
                if (version.Status != BudgetVersionStatus.Approved)
                {
                    throw new BudgetingDomainException("BUDGET_INVALID_STATE", "Revisions require an Approved budget version.");
                }

                var revId = _nextRevisionId++;
                var revNo = _revisions.Count(r => r.BudgetVersionId == version.Id) + 1;
                var lines = new List<BudgetRevisionLineDto>();
                decimal netDelta = 0m;

                foreach (var input in command.Lines)
                {
                    var dims = input.Dimensions ?? BudgetDimensionSlice.Unassigned;
                    var dimKey = dims.ToDimensionKey();
                    var existingLine = version.Lines.FirstOrDefault(l =>
                        l.AccountId == input.AccountId &&
                        l.AccountingPeriodId == input.AccountingPeriodId &&
                        string.Equals(l.DimensionKey, dimKey, StringComparison.Ordinal));
                    var previous = existingLine?.EffectiveAmount ?? 0m;
                    var next = previous + input.DeltaAmount;
                    netDelta += input.DeltaAmount;

                    lines.Add(new BudgetRevisionLineDto(
                        Id: _nextRevisionLineId++,
                        BudgetRevisionId: revId,
                        AccountId: input.AccountId,
                        AccountCode: input.AccountId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        AccountNameEn: "Operating Expense",
                        AccountNameAr: "مصروف تشغيلي",
                        AccountingPeriodId: input.AccountingPeriodId,
                        PeriodNo: (int)input.AccountingPeriodId,
                        PeriodName: $"P{input.AccountingPeriodId:00}",
                        Dimensions: dims,
                        DimensionKey: dimKey,
                        PreviousAmount: previous,
                        DeltaAmount: input.DeltaAmount,
                        NewAmount: next));
                }

                var revision = new BudgetRevisionState
                {
                    Id = revId,
                    CompanyId = companyId,
                    BudgetVersionId = version.Id,
                    RevisionNo = revNo,
                    Kind = command.Kind,
                    Status = BudgetRevisionStatus.Draft,
                    NetDeltaAmount = netDelta,
                    Reason = command.Reason.Trim(),
                    CommandId = command.CommandId,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion(),
                    Lines = lines
                };

                _revisions.Add(revision);
                return Task.FromResult(ToRevisionDto(revision));
            }
        }

        public Task<BudgetRevisionDto> ApproveRevisionAsync(
            long companyId,
            ApproveBudgetRevisionCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var revision = _revisions.FirstOrDefault(r => r.CompanyId == companyId && r.Id == command.BudgetRevisionId);
                if (revision is null)
                {
                    throw new BudgetingDomainException(
                        BudgetingService.ResourceNotFoundErrorCode,
                        $"Budget revision {command.BudgetRevisionId} was not found.");
                }

                if (revision.Status != BudgetRevisionStatus.Draft)
                {
                    throw new BudgetingDomainException("BUDGET_INVALID_STATE", "Only Draft budget revisions can be approved.");
                }

                var version = FindVersionOrThrow(companyId, revision.BudgetVersionId);
                foreach (var revLine in revision.Lines)
                {
                    var target = version.Lines.FirstOrDefault(l =>
                        l.AccountId == revLine.AccountId &&
                        l.AccountingPeriodId == revLine.AccountingPeriodId &&
                        string.Equals(l.DimensionKey, revLine.DimensionKey, StringComparison.Ordinal));
                    if (target is not null)
                    {
                        target.ApprovedRevisionDelta += revLine.DeltaAmount;
                    }
                }

                revision.Status = BudgetRevisionStatus.Approved;
                revision.WorkflowApprovalRequestId = resolvedWorkflowRequestId;
                revision.ApprovedByUserId = userId;
                revision.ApprovedAtUtc = occurredAtUtc;
                revision.RowVersion = NextRowVersion();
                version.RowVersion = NextRowVersion();
                return Task.FromResult(ToRevisionDto(revision));
            }
        }

        public Task<BudgetVarianceReportDto> GetBudgetVarianceReportAsync(
            long companyId,
            BudgetVarianceQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var version = FindVersionOrThrow(companyId, query.BudgetVersionId);
                var budgetInputs = version.Lines.Select(ToBudgetLineInput).ToArray();
                var actuals = BuildSampleActuals();
                var evaluation = BudgetingRules.EvaluateBudgetVsActual(
                    budgetInputs,
                    actuals,
                    version.WarningThresholdPercent,
                    version.ExceededThresholdPercent,
                    3);

                return Task.FromResult(new BudgetVarianceReportDto(
                    CompanyId: companyId,
                    BudgetVersionId: version.Id,
                    BudgetCode: version.BudgetCode,
                    BudgetNameEn: version.NameEn,
                    BudgetNameAr: version.NameAr,
                    Kind: version.Kind,
                    VersionNumber: version.VersionNumber,
                    Status: version.Status,
                    FiscalYearId: version.FiscalYearId,
                    FiscalYearCode: "FY2026",
                    FromPeriodNo: query.FromPeriodNo ?? 1,
                    ToPeriodNo: query.ToPeriodNo ?? 12,
                    WarningThresholdPercent: version.WarningThresholdPercent,
                    ExceededThresholdPercent: version.ExceededThresholdPercent,
                    BaseCurrencyCode: "JOD",
                    BaseCurrencyScale: 3,
                    Lines: evaluation.Lines,
                    TotalBudget: evaluation.TotalBudget,
                    TotalBudgetedActuals: evaluation.TotalBudgetedActuals,
                    TotalUnbudgetedActuals: evaluation.TotalUnbudgetedActuals,
                    TotalGlActuals: evaluation.TotalGlActuals,
                    ReconciliationDifference: evaluation.ReconciliationDifference,
                    ExceededCount: evaluation.ExceededCount,
                    WarningCount: evaluation.WarningCount,
                    UnbudgetedCount: evaluation.UnbudgetedCount,
                    IsReconciled: evaluation.IsReconciled));
            }
        }

        public Task<RollingForecastReportDto> GetRollingForecastReportAsync(
            long companyId,
            RollingForecastQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var version = FindVersionOrThrow(companyId, query.BudgetVersionId);
                var budgetInputs = version.Lines.Select(ToBudgetLineInput).ToArray();
                var actuals = BuildSampleActuals();
                var closedThrough = query.ClosedThroughPeriodNo ?? 1;
                var forecast = BudgetingRules.BuildRollingForecast(budgetInputs, actuals, closedThrough, 3);

                return Task.FromResult(new RollingForecastReportDto(
                    CompanyId: companyId,
                    BudgetVersionId: version.Id,
                    BudgetCode: version.BudgetCode,
                    BudgetNameEn: version.NameEn,
                    BudgetNameAr: version.NameAr,
                    Kind: version.Kind,
                    VersionNumber: version.VersionNumber,
                    Status: version.Status,
                    FiscalYearId: version.FiscalYearId,
                    FiscalYearCode: "FY2026",
                    ClosedThroughPeriodNo: closedThrough,
                    BaseCurrencyCode: "JOD",
                    BaseCurrencyScale: 3,
                    Lines: forecast.Lines,
                    TotalBudget: forecast.TotalBudget,
                    TotalActualToDate: forecast.TotalActualToDate,
                    TotalRemainingForecast: forecast.TotalRemainingForecast,
                    TotalFullYearForecast: forecast.TotalFullYearForecast,
                    TotalVarianceToBudget: forecast.TotalVarianceToBudget));
            }
        }

        private BudgetVersionState CreateDraftInternal(
            long companyId,
            CreateBudgetVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc)
        {
            var id = _nextVersionId++;
            var versionNo = _versions.Count(v =>
                v.CompanyId == companyId &&
                string.Equals(v.BudgetCode, command.BudgetCode.Trim(), StringComparison.OrdinalIgnoreCase)) + 1;

            var state = new BudgetVersionState
            {
                Id = id,
                CompanyId = companyId,
                FiscalYearId = command.FiscalYearId,
                BudgetCode = command.BudgetCode.Trim(),
                NameEn = command.NameEn.Trim(),
                NameAr = command.NameAr.Trim(),
                Kind = command.Kind,
                VersionNumber = versionNo,
                Status = BudgetVersionStatus.Draft,
                WarningThresholdPercent = command.WarningThresholdPercent,
                ExceededThresholdPercent = command.ExceededThresholdPercent,
                Notes = command.Notes,
                CommandId = command.CommandId,
                CreatedByUserId = userId,
                CreatedAtUtc = occurredAtUtc,
                RowVersion = NextRowVersion()
            };

            foreach (var input in command.Lines ?? [])
            {
                state.Lines.Add(CreateLineState(id, input));
            }

            return state;
        }

        private BudgetLineState CreateLineState(long versionId, BudgetLineDraftInput input)
        {
            var dims = input.Dimensions ?? BudgetDimensionSlice.Unassigned;
            return new BudgetLineState
            {
                Id = _nextLineId++,
                BudgetVersionId = versionId,
                AccountId = input.AccountId,
                AccountCode = input.AccountId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                AccountNameEn = "Operating Expense",
                AccountNameAr = "مصروف تشغيلي",
                AccountClass = AccountClass.Expense,
                AccountingPeriodId = input.AccountingPeriodId,
                PeriodNo = (int)input.AccountingPeriodId,
                PeriodName = $"P{input.AccountingPeriodId:00}",
                Dimensions = dims,
                DimensionKey = dims.ToDimensionKey(),
                PlannedAmount = input.PlannedAmount,
                Notes = input.Notes
            };
        }

        private BudgetVersionState FindVersionOrThrow(long companyId, long versionId)
        {
            var match = _versions.FirstOrDefault(v => v.CompanyId == companyId && v.Id == versionId);
            if (match is null)
            {
                throw new BudgetingDomainException(
                    BudgetingService.ResourceNotFoundErrorCode,
                    $"Budget version {versionId} was not found.");
            }

            return match;
        }

        private static BudgetLineInput ToBudgetLineInput(BudgetLineState line) =>
            new(
                AccountId: line.AccountId,
                AccountCode: line.AccountCode,
                AccountNameEn: line.AccountNameEn,
                AccountNameAr: line.AccountNameAr,
                AccountClass: line.AccountClass,
                IsPostingAccount: true,
                IsActive: true,
                AccountingPeriodId: line.AccountingPeriodId,
                PeriodNo: line.PeriodNo,
                Dimensions: line.Dimensions,
                PlannedAmount: line.EffectiveAmount);

        private static BudgetActualEntryInput[] BuildSampleActuals() =>
        [
            new BudgetActualEntryInput(
                AccountId: 5100,
                AccountCode: "5100",
                AccountNameEn: "Operating Expense",
                AccountNameAr: "مصروف تشغيلي",
                AccountClass: AccountClass.Expense,
                AccountingPeriodId: 1,
                PeriodNo: 1,
                IsPeriodClosed: true,
                Dimensions: BudgetDimensionSlice.Unassigned,
                ActualAmount: 1100.000m),
            new BudgetActualEntryInput(
                AccountId: 5100,
                AccountCode: "5100",
                AccountNameEn: "Operating Expense",
                AccountNameAr: "مصروف تشغيلي",
                AccountClass: AccountClass.Expense,
                AccountingPeriodId: 2,
                PeriodNo: 2,
                IsPeriodClosed: false,
                Dimensions: BudgetDimensionSlice.Unassigned,
                ActualAmount: 500.000m)
        ];

        private static string ComputeVersionSha(BudgetVersionState version) =>
            BudgetingRules.ComputeVersionSha256(
                version.BudgetCode,
                version.VersionNumber,
                version.Kind,
                2026,
                version.Lines.Select(ToBudgetLineInput).ToArray(),
                3);

        private BudgetVersionSummaryDto ToSummary(BudgetVersionState version) =>
            new(
                Id: version.Id,
                CompanyId: version.CompanyId,
                FiscalYearId: version.FiscalYearId,
                FiscalYearCode: "FY2026",
                BudgetCode: version.BudgetCode,
                NameEn: version.NameEn,
                NameAr: version.NameAr,
                Kind: version.Kind,
                VersionNumber: version.VersionNumber,
                Status: version.Status,
                WarningThresholdPercent: version.WarningThresholdPercent,
                ExceededThresholdPercent: version.ExceededThresholdPercent,
                TotalPlannedAmount: version.Lines.Sum(l => l.PlannedAmount),
                EffectiveTotalAmount: version.Lines.Sum(l => l.EffectiveAmount),
                ContentSha256: version.ContentSha256,
                Notes: version.Notes,
                WorkflowApprovalRequestId: version.WorkflowApprovalRequestId,
                CommandId: version.CommandId,
                CreatedByUserId: version.CreatedByUserId,
                CreatedAtUtc: version.CreatedAtUtc,
                ApprovedByUserId: version.ApprovedByUserId,
                ApprovedAtUtc: version.ApprovedAtUtc,
                LockedByUserId: version.LockedByUserId,
                LockedAtUtc: version.LockedAtUtc,
                SupersededAtUtc: null,
                RowVersion: version.RowVersion);

        private BudgetVersionDetailDto ToDetail(BudgetVersionState version) =>
            new(
                Summary: ToSummary(version),
                Lines: version.Lines.Select(l => new BudgetLineDto(
                    l.Id,
                    l.BudgetVersionId,
                    l.AccountId,
                    l.AccountCode,
                    l.AccountNameEn,
                    l.AccountNameAr,
                    l.AccountClass,
                    l.AccountingPeriodId,
                    l.PeriodNo,
                    l.PeriodName,
                    l.Dimensions,
                    l.DimensionKey,
                    l.PlannedAmount,
                    l.ApprovedRevisionDelta,
                    l.EffectiveAmount,
                    l.Notes)).ToArray(),
                Revisions: _revisions
                    .Where(r => r.BudgetVersionId == version.Id)
                    .Select(ToRevisionDto)
                    .ToArray());

        private static BudgetRevisionDto ToRevisionDto(BudgetRevisionState rev) =>
            new(
                rev.Id,
                rev.CompanyId,
                rev.BudgetVersionId,
                rev.RevisionNo,
                rev.Kind,
                rev.Status,
                rev.NetDeltaAmount,
                rev.Reason,
                rev.WorkflowApprovalRequestId,
                rev.CommandId,
                rev.CreatedByUserId,
                rev.CreatedAtUtc,
                rev.ApprovedByUserId,
                rev.ApprovedAtUtc,
                rev.RowVersion,
                rev.Lines);

        private string NextRowVersion() =>
            Convert.ToBase64String(BitConverter.GetBytes(_rowVersionCounter++));

        private sealed class BudgetVersionState
        {
            public long Id { get; init; }
            public long CompanyId { get; init; }
            public long FiscalYearId { get; init; }
            public string BudgetCode { get; init; } = string.Empty;
            public string NameEn { get; init; } = string.Empty;
            public string NameAr { get; init; } = string.Empty;
            public BudgetVersionKind Kind { get; init; }
            public int VersionNumber { get; init; }
            public BudgetVersionStatus Status { get; set; }
            public decimal WarningThresholdPercent { get; init; }
            public decimal ExceededThresholdPercent { get; init; }
            public string? ContentSha256 { get; set; }
            public string? Notes { get; set; }
            public long? WorkflowApprovalRequestId { get; set; }
            public Guid CommandId { get; init; }
            public long CreatedByUserId { get; init; }
            public DateTimeOffset CreatedAtUtc { get; init; }
            public long? ApprovedByUserId { get; set; }
            public DateTimeOffset? ApprovedAtUtc { get; set; }
            public long? LockedByUserId { get; set; }
            public DateTimeOffset? LockedAtUtc { get; set; }
            public string RowVersion { get; set; } = string.Empty;
            public List<BudgetLineState> Lines { get; } = [];
        }

        private sealed class BudgetLineState
        {
            public long Id { get; init; }
            public long BudgetVersionId { get; init; }
            public long AccountId { get; init; }
            public string AccountCode { get; init; } = string.Empty;
            public string AccountNameEn { get; init; } = string.Empty;
            public string AccountNameAr { get; init; } = string.Empty;
            public AccountClass AccountClass { get; init; }
            public long AccountingPeriodId { get; init; }
            public int PeriodNo { get; init; }
            public string PeriodName { get; init; } = string.Empty;
            public BudgetDimensionSlice Dimensions { get; init; } = BudgetDimensionSlice.Unassigned;
            public string DimensionKey { get; init; } = string.Empty;
            public decimal PlannedAmount { get; init; }
            public decimal ApprovedRevisionDelta { get; set; }
            public decimal EffectiveAmount => PlannedAmount + ApprovedRevisionDelta;
            public string? Notes { get; init; }
        }

        private sealed class BudgetRevisionState
        {
            public long Id { get; init; }
            public long CompanyId { get; init; }
            public long BudgetVersionId { get; init; }
            public int RevisionNo { get; init; }
            public BudgetRevisionKind Kind { get; init; }
            public BudgetRevisionStatus Status { get; set; }
            public decimal NetDeltaAmount { get; init; }
            public string Reason { get; init; } = string.Empty;
            public long? WorkflowApprovalRequestId { get; set; }
            public Guid CommandId { get; init; }
            public long CreatedByUserId { get; init; }
            public DateTimeOffset CreatedAtUtc { get; init; }
            public long? ApprovedByUserId { get; set; }
            public DateTimeOffset? ApprovedAtUtc { get; set; }
            public string RowVersion { get; set; } = string.Empty;
            public IReadOnlyList<BudgetRevisionLineDto> Lines { get; init; } = [];
        }
    }
}
