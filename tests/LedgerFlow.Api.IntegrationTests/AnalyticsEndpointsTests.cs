using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Analytics;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Dimensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class AnalyticsEndpointsTests
{
    private const string ForbiddenCode = "ANALYTICS_FORBIDDEN";
    private static readonly string SampleRowVersionBase64 = Convert.ToBase64String(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 });

    [Fact]
    public async Task AnalyticsRoutesRequireAuthenticationAndEnforceGranularPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new AnalyticsTestWebApplicationFactory(seedData: true);

        using var anonymous = factory.CreateClient();
        using var journalOnly = await AuthenticatedAsync(factory, "an-other", "An-Other-2026!", cancellationToken);
        using var viewer = await AuthenticatedAsync(factory, "an-viewer", "An-Viewer-2026!", cancellationToken);
        using var exporter = await AuthenticatedAsync(factory, "an-exporter", "An-Exporter-2026!", cancellationToken);
        using var manager = await AuthenticatedAsync(factory, "an-manager", "An-Manager-2026!", cancellationToken);
        using var printer = await AuthenticatedAsync(factory, "an-printer", "An-Printer-2026!", cancellationToken);
        using var viewAndExporter = await AuthenticatedAsync(factory, "an-view-export", "An-ViewExport-2026!", cancellationToken);

        // 1. Anonymous gets 401 on all 17 routes
        var anonymousResponses = await SendAllAnalyticsRoutesAsync(anonymous, cancellationToken);
        try
        {
            Assert.Equal(17, anonymousResponses.Count);
            Assert.All(anonymousResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in anonymousResponses)
            {
                response.Dispose();
            }
        }

        // 2. Unrelated permission (Journal.View) gets 403 on all 17 routes
        var otherResponses = await SendAllAnalyticsRoutesAsync(journalOnly, cancellationToken);
        try
        {
            Assert.Equal(17, otherResponses.Count);
            Assert.All(otherResponses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in otherResponses)
            {
                response.Dispose();
            }
        }

        // 3. Analytics.View allows 8 read routes; denies CSV exports, print-models, and all 5 writes
        foreach (var url in new[]
                 {
                     "/api/v1/analytics/scorecard",
                     "/api/v1/analytics/trends",
                     "/api/v1/analytics/dimensions?dimensionType=Branch",
                     "/api/v1/analytics/kpi-targets",
                     "/api/v1/analytics/saved-reports",
                     "/api/v1/analytics/management-packs",
                     "/api/v1/analytics/management-packs/1",
                     "/api/v1/analytics/management-packs/1/verify"
                 })
        {
            using var ok = await viewer.GetAsync(url, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        foreach (var url in new[]
                 {
                     "/api/v1/analytics/scorecard/export.csv",
                     "/api/v1/analytics/trends/export.csv"
                 })
        {
            using var denied = await viewer.GetAsync(url, cancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        using (var scorecardPrintDenied = await viewer.GetAsync("/api/v1/analytics/scorecard/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(scorecardPrintDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        using (var packPrintDenied = await viewer.GetAsync("/api/v1/analytics/management-packs/1/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(packPrintDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        var viewerWrites = await SendAllAnalyticsWriteRoutesAsync(viewer, cancellationToken);
        try
        {
            Assert.Equal(5, viewerWrites.Count);
            Assert.All(viewerWrites, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in viewerWrites)
            {
                response.Dispose();
            }
        }

        // 4. Analytics.Export allows CSV downloads; denies Analytics.View routes and all 5 writes
        foreach (var url in new[]
                 {
                     "/api/v1/analytics/scorecard/export.csv",
                     "/api/v1/analytics/trends/export.csv"
                 })
        {
            using var ok = await exporter.GetAsync(url, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using (var exporterDeniedScorecard = await exporter.GetAsync("/api/v1/analytics/scorecard", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, exporterDeniedScorecard.StatusCode);
        }

        var exporterWrites = await SendAllAnalyticsWriteRoutesAsync(exporter, cancellationToken);
        try
        {
            Assert.Equal(5, exporterWrites.Count);
            Assert.All(exporterWrites, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in exporterWrites)
            {
                response.Dispose();
            }
        }

        // 5. Analytics.Manage allows write routes; denies read-only Analytics.View and CSV export routes
        using (var upsertOk = await manager.PostAsJsonAsync(
                   "/api/v1/analytics/kpi-targets",
                   BuildSampleTargetRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, upsertOk.StatusCode);
        }

        using (var managerDeniedScorecard = await manager.GetAsync("/api/v1/analytics/scorecard", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, managerDeniedScorecard.StatusCode);
        }

        using (var managerDeniedCsv = await manager.GetAsync("/api/v1/analytics/scorecard/export.csv", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, managerDeniedCsv.StatusCode);
        }

        // 6. Print vs Export permission gating on print-models
        using (var scorecardPrintOk = await printer.GetAsync("/api/v1/analytics/scorecard/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, scorecardPrintOk.StatusCode);
        }

        using (var packPrintOk = await printer.GetAsync("/api/v1/analytics/management-packs/1/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, packPrintOk.StatusCode);
        }

        using (var scorecardExportDenied = await printer.GetAsync("/api/v1/analytics/scorecard/print-model?purpose=Export", cancellationToken))
        {
            await AssertProblemAsync(scorecardExportDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        using (var scorecardExportOk = await viewAndExporter.GetAsync("/api/v1/analytics/scorecard/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, scorecardExportOk.StatusCode);
        }

        using (var packExportOk = await viewAndExporter.GetAsync("/api/v1/analytics/management-packs/1/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, packExportOk.StatusCode);
        }

        using (var packPrintDeniedForExporter = await viewAndExporter.GetAsync("/api/v1/analytics/management-packs/1/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(packPrintDeniedForExporter, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksAllFiveAnalyticsWritesWith503WhileKeepingAllTwelveReadsAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new AnalyticsTestWebApplicationFactory(
            maintenanceModeEnabled: true,
            seedData: true);
        using var admin = await AuthenticatedAsync(factory, "an-admin", "An-Admin-2026!", cancellationToken);

        var blockedWrites = await SendAllAnalyticsWriteRoutesAsync(admin, cancellationToken);
        try
        {
            Assert.Equal(5, blockedWrites.Count);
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
            await admin.GetAsync("/api/v1/analytics/scorecard", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/scorecard/export.csv", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/scorecard/print-model?purpose=Print", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/trends", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/trends/export.csv", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/dimensions?dimensionType=Branch", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/kpi-targets", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/saved-reports", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/management-packs", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/management-packs/1", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/management-packs/1/verify", cancellationToken),
            await admin.GetAsync("/api/v1/analytics/management-packs/1/print-model?purpose=Export", cancellationToken)
        };

        try
        {
            Assert.Equal(12, allowedReads.Count);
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
    public async Task EndToEndAnalyticsLifecycleScorecardTrendsDimensionsCsvTargetsSavedReportsManagementPacksAndPrintModelsWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new AnalyticsTestWebApplicationFactory(seedData: false);
        using var admin = await AuthenticatedAsync(factory, "an-admin", "An-Admin-2026!", cancellationToken);

        // 1. KPI scorecard
        using (var scorecardResp = await admin.GetAsync("/api/v1/analytics/scorecard", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, scorecardResp.StatusCode);
            var scorecard = await scorecardResp.Content.ReadFromJsonAsync<AnalyticsKpiScorecardResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(scorecard);
            Assert.Equal("JOD", scorecard.BaseCurrencyCode);
            Assert.Equal((byte)3, scorecard.CurrencyScale);
            Assert.Equal(AnalyticsRules.OperationalIndicatorClassification, scorecard.IndicatorClassification);
            Assert.Equal(11, scorecard.Kpis.Count);
        }

        // 2. Scorecard CSV export (UTF-8 BOM + X-Content-Type-Options: nosniff + Content-Disposition)
        using (var scorecardCsvResp = await admin.GetAsync("/api/v1/analytics/scorecard/export.csv", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, scorecardCsvResp.StatusCode);
            Assert.Equal("text/csv", scorecardCsvResp.Content.Headers.ContentType?.MediaType);
            Assert.Equal("utf-8", scorecardCsvResp.Content.Headers.ContentType?.CharSet);
            Assert.True(scorecardCsvResp.Headers.TryGetValues("X-Content-Type-Options", out var nosniffValues));
            Assert.Contains("nosniff", nosniffValues, StringComparer.OrdinalIgnoreCase);
            var disposition = scorecardCsvResp.Content.Headers.ContentDisposition;
            Assert.NotNull(disposition);
            Assert.Equal("attachment", disposition.DispositionType);
            Assert.False(string.IsNullOrWhiteSpace(disposition.FileName));
            Assert.EndsWith(".csv", disposition.FileName.Trim('"'), StringComparison.OrdinalIgnoreCase);

            var bytes = await scorecardCsvResp.Content.ReadAsByteArrayAsync(cancellationToken);
            Assert.True(bytes.Length > 3);
            Assert.Equal((byte)0xEF, bytes[0]);
            Assert.Equal((byte)0xBB, bytes[1]);
            Assert.Equal((byte)0xBF, bytes[2]);
            var csvText = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            Assert.Contains("KpiCode,Category,NameEn", csvText, StringComparison.Ordinal);
            Assert.Contains(AnalyticsKpiCodes.CurrentRatio, csvText, StringComparison.Ordinal);
        }

        // 3. Executive scorecard print-model
        using (var scorecardPrintResp = await admin.GetAsync("/api/v1/analytics/scorecard/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, scorecardPrintResp.StatusCode);
            var model = await scorecardPrintResp.Content.ReadFromJsonAsync<AnalyticsExecutiveScorecardPrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(model);
            Assert.Equal("Print", model.Purpose);
            Assert.Equal(AnalyticsPrintDocumentTypes.ExecutiveBiScorecard, model.Context.DocumentType);
            Assert.False(model.Context.IsStatutoryStatement);
            Assert.Equal(AnalyticsRules.OperationalIndicatorClassification, model.Context.IndicatorClassification);
            Assert.Equal(11, model.Scorecard.Kpis.Count);
        }

        // 4. Multi-period trends + Trends CSV export
        using (var trendsResp = await admin.GetAsync("/api/v1/analytics/trends", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, trendsResp.StatusCode);
            var trends = await trendsResp.Content.ReadFromJsonAsync<AnalyticsMultiPeriodTrendResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(trends);
            Assert.NotEmpty(trends.Periods);
            Assert.True(trends.TotalRevenue > 0m);
        }

        using (var trendsCsvResp = await admin.GetAsync("/api/v1/analytics/trends/export.csv", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, trendsCsvResp.StatusCode);
            Assert.Equal("text/csv", trendsCsvResp.Content.Headers.ContentType?.MediaType);
            Assert.Equal("utf-8", trendsCsvResp.Content.Headers.ContentType?.CharSet);
            Assert.True(trendsCsvResp.Headers.TryGetValues("X-Content-Type-Options", out var nosniffValues));
            Assert.Contains("nosniff", nosniffValues, StringComparer.OrdinalIgnoreCase);
            var disposition = trendsCsvResp.Content.Headers.ContentDisposition;
            Assert.NotNull(disposition);
            Assert.Equal("attachment", disposition.DispositionType);

            var bytes = await trendsCsvResp.Content.ReadAsByteArrayAsync(cancellationToken);
            Assert.True(bytes.Length > 3);
            Assert.Equal((byte)0xEF, bytes[0]);
            Assert.Equal((byte)0xBB, bytes[1]);
            Assert.Equal((byte)0xBF, bytes[2]);
            var csvText = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            Assert.Contains("PeriodNo,PeriodName,StartDate,EndDate", csvText, StringComparison.Ordinal);
        }

        // 5. 5-Dimension breakdown
        using (var dimResp = await admin.GetAsync("/api/v1/analytics/dimensions?dimensionType=Branch", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, dimResp.StatusCode);
            var breakdown = await dimResp.Content.ReadFromJsonAsync<AnalyticsDimensionalBreakdownResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(breakdown);
            Assert.Equal("Branch", breakdown.DimensionType);
            Assert.True(breakdown.IsDimensionalSubset);
            Assert.NotEmpty(breakdown.Slices);
        }

        // 6. KPI Targets: Upsert, List, Archive
        AnalyticsKpiTargetResponse target;
        using (var upsertResp = await admin.PostAsJsonAsync(
                   "/api/v1/analytics/kpi-targets",
                   BuildSampleTargetRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, upsertResp.StatusCode);
            target = await upsertResp.Content.ReadFromJsonAsync<AnalyticsKpiTargetResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("KPI target response was empty.");
        }

        Assert.Equal(AnalyticsKpiCodes.CurrentRatio, target.KpiCode);
        Assert.Equal("Active", target.Status);

        using (var listTargetsResp = await admin.GetAsync("/api/v1/analytics/kpi-targets?status=Active", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listTargetsResp.StatusCode);
            var targets = await listTargetsResp.Content.ReadFromJsonAsync<IReadOnlyList<AnalyticsKpiTargetResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(targets);
            Assert.Single(targets);
        }

        using (var archiveResp = await admin.PostAsJsonAsync(
                   $"/api/v1/analytics/kpi-targets/{target.Id}/archive",
                   new ArchiveAnalyticsKpiTargetRequest(target.RowVersionBase64, "Superseded for next fiscal year"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);
            var archived = await archiveResp.Content.ReadFromJsonAsync<AnalyticsKpiTargetResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(archived);
            Assert.Equal("Archived", archived.Status);
        }

        // 7. Saved Reports: Save, List, Lock
        AnalyticsSavedReportResponse savedReport;
        using (var saveResp = await admin.PostAsJsonAsync(
                   "/api/v1/analytics/saved-reports",
                   BuildSampleSavedReportRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, saveResp.StatusCode);
            savedReport = await saveResp.Content.ReadFromJsonAsync<AnalyticsSavedReportResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Saved report response was empty.");
        }

        Assert.Equal("Active", savedReport.Status);
        Assert.Equal("ExecutiveKpiScorecard", savedReport.Kind);

        using (var listReportsResp = await admin.GetAsync(
                   "/api/v1/analytics/saved-reports?kind=ExecutiveKpiScorecard&status=Active",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listReportsResp.StatusCode);
            var reports = await listReportsResp.Content.ReadFromJsonAsync<IReadOnlyList<AnalyticsSavedReportResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(reports);
            Assert.Single(reports);
        }

        using (var lockResp = await admin.PostAsJsonAsync(
                   $"/api/v1/analytics/saved-reports/{savedReport.Id}/lock",
                   new LockAnalyticsSavedReportRequest(savedReport.RowVersionBase64),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);
            var locked = await lockResp.Content.ReadFromJsonAsync<AnalyticsSavedReportResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(locked);
            Assert.Equal("Locked", locked.Status);
        }

        // 8. Management Packs: Generate, List, Get, Verify, Print-Model
        AnalyticsManagementPackDetailResponse pack;
        using (var genResp = await admin.PostAsJsonAsync(
                   "/api/v1/analytics/management-packs",
                   BuildSampleManagementPackRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, genResp.StatusCode);
            pack = await genResp.Content.ReadFromJsonAsync<AnalyticsManagementPackDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Management pack response was empty.");
        }

        Assert.Equal(64, pack.Summary.ManifestSha256Hex.Length);
        Assert.False(string.IsNullOrWhiteSpace(pack.ManifestJson));

        using (var listPacksResp = await admin.GetAsync("/api/v1/analytics/management-packs", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listPacksResp.StatusCode);
            var packs = await listPacksResp.Content.ReadFromJsonAsync<IReadOnlyList<AnalyticsManagementPackSummaryResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(packs);
            Assert.Single(packs);
        }

        using (var getPackResp = await admin.GetAsync($"/api/v1/analytics/management-packs/{pack.Summary.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getPackResp.StatusCode);
            var fetched = await getPackResp.Content.ReadFromJsonAsync<AnalyticsManagementPackDetailResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(fetched);
            Assert.Equal(pack.Summary.PackCode, fetched.Summary.PackCode);
        }

        using (var verifyResp = await admin.GetAsync($"/api/v1/analytics/management-packs/{pack.Summary.Id}/verify", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
            var verification = await verifyResp.Content.ReadFromJsonAsync<AnalyticsManagementPackVerificationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(verification);
            Assert.True(verification.IsManifestHashValid);
            Assert.Equal(pack.Summary.ManifestSha256Hex, verification.ComputedManifestSha256Hex);
        }

        using (var packPrintResp = await admin.GetAsync(
                   $"/api/v1/analytics/management-packs/{pack.Summary.Id}/print-model?purpose=Export",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, packPrintResp.StatusCode);
            var model = await packPrintResp.Content.ReadFromJsonAsync<AnalyticsManagementPackPrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(model);
            Assert.Equal("Export", model.Purpose);
            Assert.Equal(AnalyticsPrintDocumentTypes.AnalyticsManagementPackSummary, model.Context.DocumentType);
            Assert.False(model.Context.IsStatutoryStatement);
            Assert.True(model.Verification.IsManifestHashValid);
        }
    }

    [Fact]
    public async Task AnalyticsEndpointsReturnRfc9457ProblemDetailsOnValidationNotFoundAndConflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new AnalyticsTestWebApplicationFactory(seedData: true);
        using var admin = await AuthenticatedAsync(factory, "an-admin", "An-Admin-2026!", cancellationToken);

        // 400 on missing/invalid dimensionType
        using (var invalidDim = await admin.GetAsync("/api/v1/analytics/dimensions?dimensionType=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidDim, HttpStatusCode.BadRequest, AnalyticsIssueCodes.InvalidDimension, cancellationToken);
        }

        // 400 on invalid KPI target status filter
        using (var invalidTargetStatus = await admin.GetAsync("/api/v1/analytics/kpi-targets?status=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidTargetStatus, HttpStatusCode.BadRequest, AnalyticsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid saved report kind filter
        using (var invalidReportKind = await admin.GetAsync("/api/v1/analytics/saved-reports?kind=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidReportKind, HttpStatusCode.BadRequest, AnalyticsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid KPI direction
        using (var invalidDirection = await admin.PostAsJsonAsync(
                   "/api/v1/analytics/kpi-targets",
                   new UpsertAnalyticsKpiTargetRequest(
                       Guid.NewGuid(),
                       1,
                       AnalyticsKpiCodes.CurrentRatio,
                       "Sideways",
                       2.0m,
                       1.5m,
                       1.0m),
                   cancellationToken))
        {
            await AssertProblemAsync(invalidDirection, HttpStatusCode.BadRequest, AnalyticsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on domain rule violation (inverted thresholds)
        using (var invalidOrder = await admin.PostAsJsonAsync(
                   "/api/v1/analytics/kpi-targets",
                   new UpsertAnalyticsKpiTargetRequest(
                       Guid.NewGuid(),
                       1,
                       AnalyticsKpiCodes.CurrentRatio,
                       "HigherIsBetter",
                       1.0m,
                       1.5m,
                       2.0m),
                   cancellationToken))
        {
            await AssertProblemAsync(invalidOrder, HttpStatusCode.BadRequest, AnalyticsIssueCodes.DomainRuleViolation, cancellationToken);
        }

        // 400 on invalid base64 row version
        using (var invalidRowVersion = await admin.PostAsJsonAsync(
                   "/api/v1/analytics/kpi-targets/1/archive",
                   new ArchiveAnalyticsKpiTargetRequest("not-valid-base64!!!"),
                   cancellationToken))
        {
            await AssertProblemAsync(invalidRowVersion, HttpStatusCode.BadRequest, AnalyticsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid print-model purpose
        using (var invalidPurpose = await admin.GetAsync("/api/v1/analytics/scorecard/print-model?purpose=Fax", cancellationToken))
        {
            await AssertProblemAsync(invalidPurpose, HttpStatusCode.BadRequest, AnalyticsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on empty CommandId
        using (var emptyCmd = await admin.PostAsJsonAsync(
                   "/api/v1/analytics/management-packs",
                   new GenerateAnalyticsManagementPackRequest(Guid.Empty),
                   cancellationToken))
        {
            await AssertProblemAsync(emptyCmd, HttpStatusCode.BadRequest, AnalyticsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 409 on stale row version
        var staleRowVersion = Convert.ToBase64String(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 });
        using (var staleResp = await admin.PostAsJsonAsync(
                   "/api/v1/analytics/kpi-targets/1/archive",
                   new ArchiveAnalyticsKpiTargetRequest(staleRowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(staleResp, HttpStatusCode.Conflict, AnalyticsIssueCodes.ConcurrencyConflict, cancellationToken);
        }

        // 404 on unknown management pack
        using (var notFoundPack = await admin.GetAsync("/api/v1/analytics/management-packs/9999", cancellationToken))
        {
            await AssertProblemAsync(notFoundPack, HttpStatusCode.NotFound, AnalyticsIssueCodes.ResourceNotFound, cancellationToken);
        }

        // 404 on unknown management pack verify
        using (var notFoundVerify = await admin.GetAsync("/api/v1/analytics/management-packs/9999/verify", cancellationToken))
        {
            await AssertProblemAsync(notFoundVerify, HttpStatusCode.NotFound, AnalyticsIssueCodes.ResourceNotFound, cancellationToken);
        }
    }

    [Fact]
    public async Task OpenApiDocumentPublishesAllAnalyticsPaths()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new AnalyticsTestWebApplicationFactory(enableOpenApi: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        var expectedPaths = new[]
        {
            "/api/v1/analytics/scorecard",
            "/api/v1/analytics/scorecard/export.csv",
            "/api/v1/analytics/scorecard/print-model",
            "/api/v1/analytics/trends",
            "/api/v1/analytics/trends/export.csv",
            "/api/v1/analytics/dimensions",
            "/api/v1/analytics/kpi-targets",
            "/api/v1/analytics/kpi-targets/{targetId}/archive",
            "/api/v1/analytics/saved-reports",
            "/api/v1/analytics/saved-reports/{reportId}/lock",
            "/api/v1/analytics/management-packs",
            "/api/v1/analytics/management-packs/{packId}",
            "/api/v1/analytics/management-packs/{packId}/verify",
            "/api/v1/analytics/management-packs/{packId}/print-model"
        };

        foreach (var path in expectedPaths)
        {
            Assert.True(paths.TryGetProperty(path, out _), $"OpenAPI document is missing path '{path}'.");
        }
    }

    private static async Task<List<HttpResponseMessage>> SendAllAnalyticsRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var responses = new List<HttpResponseMessage>
        {
            await client.GetAsync("/api/v1/analytics/scorecard", cancellationToken),
            await client.GetAsync("/api/v1/analytics/scorecard/export.csv", cancellationToken),
            await client.GetAsync("/api/v1/analytics/scorecard/print-model", cancellationToken),
            await client.GetAsync("/api/v1/analytics/trends", cancellationToken),
            await client.GetAsync("/api/v1/analytics/trends/export.csv", cancellationToken),
            await client.GetAsync("/api/v1/analytics/dimensions?dimensionType=Branch", cancellationToken),
            await client.GetAsync("/api/v1/analytics/kpi-targets", cancellationToken),
            await client.GetAsync("/api/v1/analytics/saved-reports", cancellationToken),
            await client.GetAsync("/api/v1/analytics/management-packs", cancellationToken),
            await client.GetAsync("/api/v1/analytics/management-packs/1", cancellationToken),
            await client.GetAsync("/api/v1/analytics/management-packs/1/verify", cancellationToken),
            await client.GetAsync("/api/v1/analytics/management-packs/1/print-model", cancellationToken)
        };

        responses.AddRange(await SendAllAnalyticsWriteRoutesAsync(client, cancellationToken));
        return responses;
    }

    private static async Task<List<HttpResponseMessage>> SendAllAnalyticsWriteRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken) =>
        [
            await client.PostAsJsonAsync(
                "/api/v1/analytics/kpi-targets",
                BuildSampleTargetRequest(),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/analytics/kpi-targets/1/archive",
                new ArchiveAnalyticsKpiTargetRequest(SampleRowVersionBase64, "Archive test"),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/analytics/saved-reports",
                BuildSampleSavedReportRequest(),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/analytics/saved-reports/1/lock",
                new LockAnalyticsSavedReportRequest(SampleRowVersionBase64),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/analytics/management-packs",
                BuildSampleManagementPackRequest(),
                cancellationToken)
        ];

    private static UpsertAnalyticsKpiTargetRequest BuildSampleTargetRequest() =>
        new(
            CommandId: Guid.NewGuid(),
            FiscalYearId: 1,
            KpiCode: AnalyticsKpiCodes.CurrentRatio,
            Direction: "HigherIsBetter",
            TargetValue: 2.0m,
            WarningThreshold: 1.5m,
            CriticalThreshold: 1.0m,
            Notes: "FY2026 liquidity target");

    private static SaveAnalyticsReportRequest BuildSampleSavedReportRequest() =>
        new(
            CommandId: Guid.NewGuid(),
            ReportCode: "EXEC-KPI-2026",
            NameEn: "Executive KPI Scorecard 2026",
            NameAr: "بطاقة مؤشرات الأداء التنفيذية 2026",
            Kind: "ExecutiveKpiScorecard",
            Filters: new AnalyticsSavedReportFilterRequest(
                FiscalYearId: 1,
                DimensionType: "Branch",
                KpiCodes: [AnalyticsKpiCodes.CurrentRatio, AnalyticsKpiCodes.GrossMarginPct]),
            IsShared: true,
            Description: "Standard executive scorecard definition");

    private static GenerateAnalyticsManagementPackRequest BuildSampleManagementPackRequest() =>
        new(
            CommandId: Guid.NewGuid(),
            FiscalYearId: 1,
            AsOfDate: new DateOnly(2026, 12, 31),
            TitleEn: "FY2026 Executive BI Pack",
            TitleAr: "حزمة التقارير الإدارية 2026",
            Notes: "Board review pack");

    private static async Task<HttpClient> AuthenticatedAsync(
        AnalyticsTestWebApplicationFactory factory,
        string username,
        string secret,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, secret, "ANALYTICS-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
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

    private sealed class AnalyticsTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;
        private readonly bool _enableOpenApi;

        public AnalyticsTestWebApplicationFactory(
            bool maintenanceModeEnabled = false,
            bool enableOpenApi = false,
            bool seedData = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            _enableOpenApi = enableOpenApi;
            var hasher = new AspNetPasswordHashService();
            IdentityStore = new AnalyticsTestIdentityStore(Store, hasher);
            AnalyticsStore = new InMemoryAnalyticsStore(seedData);
            CompanyStore = new TestReportCompanySettingsStore();
        }

        public AnalyticsTestIdentityStore IdentityStore { get; }

        public InMemoryAnalyticsStore AnalyticsStore { get; }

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
                services.RemoveAll<IAnalyticsStore>();
                services.AddSingleton<IAnalyticsStore>(AnalyticsStore);

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class AnalyticsTestIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public AnalyticsTestIdentityStore(IUserIdentityStore inner, IPasswordHashService hasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [981] = new(
                    981,
                    1,
                    "an-admin",
                    "Analytics Administrator",
                    hasher.HashPassword("An-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.AnalyticsView,
                        PermissionKeys.AnalyticsManage,
                        PermissionKeys.AnalyticsExport,
                        PermissionKeys.ReportsPrint,
                        PermissionKeys.ReportsExport
                    ]),
                [982] = new(
                    982,
                    1,
                    "an-other",
                    "Journal Viewer Only",
                    hasher.HashPassword("An-Other-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.JournalView]),
                [983] = new(
                    983,
                    1,
                    "an-viewer",
                    "Analytics Viewer",
                    hasher.HashPassword("An-Viewer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AnalyticsView]),
                [984] = new(
                    984,
                    1,
                    "an-exporter",
                    "Analytics Exporter",
                    hasher.HashPassword("An-Exporter-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AnalyticsExport]),
                [985] = new(
                    985,
                    1,
                    "an-manager",
                    "Analytics Manager",
                    hasher.HashPassword("An-Manager-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AnalyticsManage]),
                [986] = new(
                    986,
                    1,
                    "an-printer",
                    "Analytics Printer",
                    hasher.HashPassword("An-Printer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint]),
                [987] = new(
                    987,
                    1,
                    "an-view-export",
                    "Analytics View And Export",
                    hasher.HashPassword("An-ViewExport-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AnalyticsView, PermissionKeys.AnalyticsExport])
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

        public Task WriteSecurityAuditAsync(SecurityAuditEntry entry, CancellationToken cancellationToken) =>
            _inner.WriteSecurityAuditAsync(entry, cancellationToken);
    }

    private sealed class InMemoryAnalyticsStore : IAnalyticsStore
    {
        private readonly Lock _gate = new();
        private readonly List<AnalyticsKpiTargetSnapshot> _targets = [];
        private readonly List<AnalyticsSavedReportSnapshot> _savedReports = [];
        private readonly List<AnalyticsManagementPackDetailSnapshot> _packs = [];
        private long _nextTargetId = 1;
        private long _nextReportId = 1;
        private long _nextPackId = 1;

        public InMemoryAnalyticsStore(bool seedData)
        {
            if (seedData)
            {
                var now = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
                _targets.Add(new AnalyticsKpiTargetSnapshot(
                    Id: _nextTargetId++,
                    CompanyId: 1,
                    FiscalYearId: 1,
                    KpiCode: AnalyticsKpiCodes.CurrentRatio,
                    Direction: AnalyticsKpiDirection.HigherIsBetter,
                    TargetValue: 2.0m,
                    WarningThreshold: 1.5m,
                    CriticalThreshold: 1.0m,
                    Status: AnalyticsKpiTargetStatus.Active,
                    Notes: "Seeded target",
                    CreatedByUserId: 981,
                    CreatedAtUtc: now,
                    UpdatedByUserId: null,
                    UpdatedAtUtc: null,
                    CommandId: Guid.NewGuid(),
                    RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]));

                _savedReports.Add(new AnalyticsSavedReportSnapshot(
                    Id: _nextReportId++,
                    CompanyId: 1,
                    ReportCode: "SEED-EXEC-KPI",
                    NameEn: "Seeded Executive KPI",
                    NameAr: "مؤشرات الأداء التنفيذية",
                    Kind: AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                    Status: AnalyticsSavedReportStatus.Active,
                    DefinitionJson: "{\"fiscalYearId\":1}",
                    IsShared: true,
                    Description: "Seeded report",
                    CreatedByUserId: 981,
                    CreatedAtUtc: now,
                    UpdatedByUserId: null,
                    UpdatedAtUtc: null,
                    CommandId: Guid.NewGuid(),
                    RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]));

                var manifestJson = "{\"packCode\":\"BI-2026-0001\",\"fiscalYearCode\":\"FY2026\"}";
                var hashHex = Convert.ToHexString(AnalyticsRules.ComputeManifestHashSha256(manifestJson)).ToLowerInvariant();
                _packs.Add(new AnalyticsManagementPackDetailSnapshot(
                    new AnalyticsManagementPackSummarySnapshot(
                        Id: _nextPackId++,
                        CompanyId: 1,
                        PackCode: "BI-2026-0001",
                        FiscalYearId: 1,
                        AccountingPeriodId: null,
                        AsOfDate: new DateOnly(2026, 12, 31),
                        TitleEn: "Seeded BI Pack",
                        TitleAr: "حزمة تقارير أولية",
                        KpiCount: 11,
                        WarningCount: 0,
                        CriticalCount: 0,
                        ManifestSha256Hex: hashHex,
                        GeneratedByUserId: 981,
                        GeneratedAtUtc: now,
                        Notes: "Seeded pack",
                        CommandId: Guid.NewGuid()),
                    manifestJson));
            }
        }

        public Task<AnalyticsResult<AnalyticsKpiScorecardSnapshot>> GetKpiScorecardAsync(
            long companyId,
            AnalyticsScorecardQuery query,
            DateTime generatedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var targetMap = _targets
                    .Where(t => t.CompanyId == companyId && t.Status == AnalyticsKpiTargetStatus.Active)
                    .ToDictionary(
                        t => t.KpiCode,
                        t => new AnalyticsKpiTargetDefinition(
                            t.KpiCode,
                            t.Direction,
                            t.TargetValue,
                            t.WarningThreshold,
                            t.CriticalThreshold),
                        StringComparer.Ordinal);

                var inputs = new AnalyticsFinancialInputs(
                    CurrentAssets: 250_000.000m,
                    Inventory: 40_000.000m,
                    TotalAssets: 600_000.000m,
                    CurrentLiabilities: 100_000.000m,
                    TotalLiabilities: 180_000.000m,
                    TotalEquity: 420_000.000m,
                    Revenue: 500_000.000m,
                    CostOfGoodsSold: 300_000.000m,
                    OperatingExpenses: 120_000.000m,
                    NetIncome: 80_000.000m,
                    EndingReceivables: 60_000.000m,
                    EndingPayables: 45_000.000m,
                    AverageInventory: 38_000.000m,
                    PeriodDays: 365,
                    BudgetTotal: 150_000.000m,
                    BudgetActualTotal: 120_000.000m,
                    CurrencyScale: 3);

                var kpis = AnalyticsRules.EvaluateKpiScorecard(inputs, targetMap);
                var snapshot = new AnalyticsKpiScorecardSnapshot(
                    CompanyId: companyId,
                    FiscalYearId: query.FiscalYearId ?? 1,
                    FiscalYearCode: "FY2026",
                    AccountingPeriodId: query.AccountingPeriodId,
                    FromDate: new DateOnly(2026, 1, 1),
                    AsOfDate: query.AsOfDate ?? new DateOnly(2026, 12, 31),
                    BaseCurrencyCode: "JOD",
                    CurrencyScale: 3,
                    IndicatorClassification: AnalyticsRules.OperationalIndicatorClassification,
                    DisclaimerEn: AnalyticsRules.NonStatutoryDisclaimerEn,
                    DisclaimerAr: AnalyticsRules.NonStatutoryDisclaimerAr,
                    GeneratedAtUtc: generatedAtUtc,
                    HealthyCount: kpis.Count(k => k.AlertStatus == AnalyticsKpiAlertStatus.Healthy),
                    WarningCount: kpis.Count(k => k.AlertStatus == AnalyticsKpiAlertStatus.Warning),
                    CriticalCount: kpis.Count(k => k.AlertStatus == AnalyticsKpiAlertStatus.Critical),
                    NotComputableCount: kpis.Count(k => k.AlertStatus == AnalyticsKpiAlertStatus.NotComputable),
                    Inputs: inputs,
                    Kpis: kpis);

                return Task.FromResult(new AnalyticsResult<AnalyticsKpiScorecardSnapshot>(
                    AnalyticsOperationStatus.Success,
                    snapshot,
                    []));
            }
        }

        public Task<AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>> GetMultiPeriodTrendAsync(
            long companyId,
            AnalyticsTrendQuery query,
            DateTime generatedAtUtc,
            CancellationToken cancellationToken)
        {
            var periods = new AnalyticsPeriodTrendPoint[]
            {
                new(
                    AccountingPeriodId: 1,
                    PeriodNo: 1,
                    PeriodName: "Jan 2026",
                    StartDate: new DateOnly(2026, 1, 1),
                    EndDate: new DateOnly(2026, 1, 31),
                    Revenue: 120_000.000m,
                    CostOfGoodsSold: 70_000.000m,
                    OperatingExpenses: 25_000.000m,
                    GrossProfit: 50_000.000m,
                    NetIncome: 25_000.000m,
                    GrossMarginPct: 41.67m,
                    NetProfitMarginPct: 20.83m,
                    BudgetAmount: 30_000.000m),
                new(
                    AccountingPeriodId: 2,
                    PeriodNo: 2,
                    PeriodName: "Feb 2026",
                    StartDate: new DateOnly(2026, 2, 1),
                    EndDate: new DateOnly(2026, 2, 28),
                    Revenue: 130_000.000m,
                    CostOfGoodsSold: 75_000.000m,
                    OperatingExpenses: 27_000.000m,
                    GrossProfit: 55_000.000m,
                    NetIncome: 28_000.000m,
                    GrossMarginPct: 42.31m,
                    NetProfitMarginPct: 21.54m,
                    BudgetAmount: 30_000.000m)
            };

            var snapshot = new AnalyticsMultiPeriodTrendSnapshot(
                CompanyId: companyId,
                FiscalYearId: query.FiscalYearId ?? 1,
                FiscalYearCode: "FY2026",
                BaseCurrencyCode: "JOD",
                CurrencyScale: 3,
                IndicatorClassification: AnalyticsRules.OperationalIndicatorClassification,
                DisclaimerEn: AnalyticsRules.NonStatutoryDisclaimerEn,
                DisclaimerAr: AnalyticsRules.NonStatutoryDisclaimerAr,
                GeneratedAtUtc: generatedAtUtc,
                TotalRevenue: 250_000.000m,
                TotalCostOfGoodsSold: 145_000.000m,
                TotalOperatingExpenses: 52_000.000m,
                TotalNetIncome: 53_000.000m,
                TotalBudget: 60_000.000m,
                Periods: periods);

            return Task.FromResult(new AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>(
                AnalyticsOperationStatus.Success,
                snapshot,
                []));
        }

        public Task<AnalyticsResult<AnalyticsDimensionalBreakdownSnapshot>> GetDimensionalBreakdownAsync(
            long companyId,
            AnalyticsDimensionalBreakdownQuery query,
            DateTime generatedAtUtc,
            CancellationToken cancellationToken)
        {
            var slices = new AnalyticsDimensionalSliceRow[]
            {
                new(
                    DimensionId: 10,
                    DimensionCode: "AMM-HQ",
                    DimensionNameEn: "Amman HQ",
                    DimensionNameAr: "المقر الرئيسي - عمّان",
                    IsUnassigned: false,
                    Revenue: 180_000.000m,
                    Expenses: 110_000.000m,
                    NetContribution: 70_000.000m,
                    ShareOfRevenuePct: 72.00m,
                    ShareOfExpensesPct: 68.75m),
                new(
                    DimensionId: null,
                    DimensionCode: "UNASSIGNED",
                    DimensionNameEn: "Unassigned",
                    DimensionNameAr: "غير مصنّف",
                    IsUnassigned: true,
                    Revenue: 70_000.000m,
                    Expenses: 50_000.000m,
                    NetContribution: 20_000.000m,
                    ShareOfRevenuePct: 28.00m,
                    ShareOfExpensesPct: 31.25m)
            };

            var snapshot = new AnalyticsDimensionalBreakdownSnapshot(
                CompanyId: companyId,
                FiscalYearId: query.FiscalYearId ?? 1,
                FiscalYearCode: "FY2026",
                DimensionType: query.DimensionType,
                FromDate: query.FromDate ?? new DateOnly(2026, 1, 1),
                ToDate: query.ToDate ?? new DateOnly(2026, 12, 31),
                BaseCurrencyCode: "JOD",
                CurrencyScale: 3,
                IsDimensionalSubset: true,
                IndicatorClassification: AnalyticsRules.OperationalIndicatorClassification,
                DisclaimerEn: AnalyticsRules.NonStatutoryDisclaimerEn,
                DisclaimerAr: AnalyticsRules.NonStatutoryDisclaimerAr,
                GeneratedAtUtc: generatedAtUtc,
                TotalRevenue: 250_000.000m,
                TotalExpenses: 160_000.000m,
                TotalNetContribution: 90_000.000m,
                Slices: slices);

            return Task.FromResult(new AnalyticsResult<AnalyticsDimensionalBreakdownSnapshot>(
                AnalyticsOperationStatus.Success,
                snapshot,
                []));
        }

        public Task<IReadOnlyList<AnalyticsKpiTargetSnapshot>> ListKpiTargetsAsync(
            long companyId,
            AnalyticsKpiTargetQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IEnumerable<AnalyticsKpiTargetSnapshot> items = _targets.Where(t => t.CompanyId == companyId);
                if (query.FiscalYearId.HasValue)
                {
                    items = items.Where(t => t.FiscalYearId == query.FiscalYearId.Value);
                }

                if (query.Status.HasValue)
                {
                    items = items.Where(t => t.Status == query.Status.Value);
                }

                return Task.FromResult<IReadOnlyList<AnalyticsKpiTargetSnapshot>>(items.ToArray());
            }
        }

        public Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> UpsertKpiTargetAsync(
            AnalyticsActor actor,
            UpsertAnalyticsKpiTargetCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existingByCmd = _targets.FirstOrDefault(t => t.CompanyId == actor.CompanyId && t.CommandId == command.CommandId);
                if (existingByCmd is not null)
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                        AnalyticsOperationStatus.Success,
                        existingByCmd,
                        []));
                }

                var normalizedCode = command.KpiCode.Trim();
                var existingIndex = _targets.FindIndex(t =>
                    t.CompanyId == actor.CompanyId &&
                    t.FiscalYearId == command.FiscalYearId &&
                    string.Equals(t.KpiCode, normalizedCode, StringComparison.Ordinal) &&
                    t.Status == AnalyticsKpiTargetStatus.Active);

                if (existingIndex >= 0)
                {
                    var current = _targets[existingIndex];
                    var updated = current with
                    {
                        Direction = command.Direction,
                        TargetValue = command.TargetValue,
                        WarningThreshold = command.WarningThreshold,
                        CriticalThreshold = command.CriticalThreshold,
                        Notes = command.Notes,
                        UpdatedByUserId = actor.UserId,
                        UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                        CommandId = command.CommandId,
                        RowVersion = [0, 0, 0, 0, 0, 0, 0, 2]
                    };
                    _targets[existingIndex] = updated;
                    return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                        AnalyticsOperationStatus.Success,
                        updated,
                        []));
                }

                var created = new AnalyticsKpiTargetSnapshot(
                    Id: _nextTargetId++,
                    CompanyId: actor.CompanyId,
                    FiscalYearId: command.FiscalYearId,
                    KpiCode: normalizedCode,
                    Direction: command.Direction,
                    TargetValue: command.TargetValue,
                    WarningThreshold: command.WarningThreshold,
                    CriticalThreshold: command.CriticalThreshold,
                    Status: AnalyticsKpiTargetStatus.Active,
                    Notes: command.Notes,
                    CreatedByUserId: actor.UserId,
                    CreatedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                    UpdatedByUserId: null,
                    UpdatedAtUtc: null,
                    CommandId: command.CommandId,
                    RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]);

                _targets.Add(created);
                return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                    AnalyticsOperationStatus.Success,
                    created,
                    []));
            }
        }

        public Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> ArchiveKpiTargetAsync(
            AnalyticsActor actor,
            long targetId,
            ArchiveAnalyticsKpiTargetCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _targets.FindIndex(t => t.CompanyId == actor.CompanyId && t.Id == targetId);
                if (index < 0)
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                        AnalyticsOperationStatus.NotFound,
                        null,
                        [new AnalyticsIssue(AnalyticsIssueCodes.ResourceNotFound, "KPI target not found.")]));
                }

                var current = _targets[index];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                        AnalyticsOperationStatus.ConcurrencyConflict,
                        null,
                        [new AnalyticsIssue(AnalyticsIssueCodes.ConcurrencyConflict, "KPI target was modified concurrently.")]));
                }

                if (current.Status == AnalyticsKpiTargetStatus.Archived)
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                        AnalyticsOperationStatus.Conflict,
                        null,
                        [new AnalyticsIssue(AnalyticsIssueCodes.TargetAlreadyArchived, "KPI target is already archived.")]));
                }

                var updated = current with
                {
                    Status = AnalyticsKpiTargetStatus.Archived,
                    Notes = command.Notes ?? current.Notes,
                    UpdatedByUserId = actor.UserId,
                    UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                    RowVersion = [0, 0, 0, 0, 0, 0, 0, 2]
                };

                _targets[index] = updated;
                return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                    AnalyticsOperationStatus.Success,
                    updated,
                    []));
            }
        }

        public Task<IReadOnlyList<AnalyticsSavedReportSnapshot>> ListSavedReportsAsync(
            long companyId,
            AnalyticsSavedReportQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IEnumerable<AnalyticsSavedReportSnapshot> items = _savedReports.Where(r => r.CompanyId == companyId);
                if (query.Kind.HasValue)
                {
                    items = items.Where(r => r.Kind == query.Kind.Value);
                }

                if (query.Status.HasValue)
                {
                    items = items.Where(r => r.Status == query.Status.Value);
                }

                return Task.FromResult<IReadOnlyList<AnalyticsSavedReportSnapshot>>(items.ToArray());
            }
        }

        public Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> SaveReportDefinitionAsync(
            AnalyticsActor actor,
            SaveAnalyticsReportDefinitionCommand command,
            string canonicalDefinitionJson,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existingByCmd = _savedReports.FirstOrDefault(r => r.CompanyId == actor.CompanyId && r.CommandId == command.CommandId);
                if (existingByCmd is not null)
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                        AnalyticsOperationStatus.Success,
                        existingByCmd,
                        []));
                }

                var created = new AnalyticsSavedReportSnapshot(
                    Id: _nextReportId++,
                    CompanyId: actor.CompanyId,
                    ReportCode: command.ReportCode.Trim(),
                    NameEn: command.NameEn.Trim(),
                    NameAr: command.NameAr.Trim(),
                    Kind: command.Kind,
                    Status: AnalyticsSavedReportStatus.Active,
                    DefinitionJson: canonicalDefinitionJson,
                    IsShared: command.IsShared,
                    Description: command.Description,
                    CreatedByUserId: actor.UserId,
                    CreatedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                    UpdatedByUserId: null,
                    UpdatedAtUtc: null,
                    CommandId: command.CommandId,
                    RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]);

                _savedReports.Add(created);
                return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                    AnalyticsOperationStatus.Success,
                    created,
                    []));
            }
        }

        public Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> LockSavedReportAsync(
            AnalyticsActor actor,
            long reportId,
            LockAnalyticsSavedReportCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _savedReports.FindIndex(r => r.CompanyId == actor.CompanyId && r.Id == reportId);
                if (index < 0)
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                        AnalyticsOperationStatus.NotFound,
                        null,
                        [new AnalyticsIssue(AnalyticsIssueCodes.ResourceNotFound, "Saved report not found.")]));
                }

                var current = _savedReports[index];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                        AnalyticsOperationStatus.ConcurrencyConflict,
                        null,
                        [new AnalyticsIssue(AnalyticsIssueCodes.ConcurrencyConflict, "Saved report was modified concurrently.")]));
                }

                if (current.Status == AnalyticsSavedReportStatus.Locked)
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                        AnalyticsOperationStatus.Conflict,
                        null,
                        [new AnalyticsIssue(AnalyticsIssueCodes.ReportAlreadyLocked, "Saved report is already locked.")]));
                }

                var updated = current with
                {
                    Status = AnalyticsSavedReportStatus.Locked,
                    UpdatedByUserId = actor.UserId,
                    UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                    RowVersion = [0, 0, 0, 0, 0, 0, 0, 2]
                };

                _savedReports[index] = updated;
                return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                    AnalyticsOperationStatus.Success,
                    updated,
                    []));
            }
        }

        public Task<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>> ListManagementPacksAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>>(
                    _packs.Where(p => p.Summary.CompanyId == companyId).Select(p => p.Summary).ToArray());
            }
        }

        public Task<AnalyticsManagementPackDetailSnapshot?> GetManagementPackAsync(
            long companyId,
            long packId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _packs.FirstOrDefault(p => p.Summary.CompanyId == companyId && p.Summary.Id == packId));
            }
        }

        public Task<AnalyticsResult<AnalyticsManagementPackDetailSnapshot>> GenerateManagementPackAsync(
            AnalyticsActor actor,
            GenerateAnalyticsManagementPackCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existing = _packs.FirstOrDefault(p => p.Summary.CompanyId == actor.CompanyId && p.Summary.CommandId == command.CommandId);
                if (existing is not null)
                {
                    return Task.FromResult(new AnalyticsResult<AnalyticsManagementPackDetailSnapshot>(
                        AnalyticsOperationStatus.Success,
                        existing,
                        []));
                }

                var id = _nextPackId++;
                var packCode = $"BI-2026-{id:0000}";
                var manifestJson = JsonSerializer.Serialize(new
                {
                    packCode,
                    fiscalYearId = command.FiscalYearId ?? 1,
                    asOfDate = (command.AsOfDate ?? new DateOnly(2026, 12, 31)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    kpiCount = 11
                });
                var hashHex = Convert.ToHexString(AnalyticsRules.ComputeManifestHashSha256(manifestJson)).ToLowerInvariant();

                var detail = new AnalyticsManagementPackDetailSnapshot(
                    new AnalyticsManagementPackSummarySnapshot(
                        Id: id,
                        CompanyId: actor.CompanyId,
                        PackCode: packCode,
                        FiscalYearId: command.FiscalYearId ?? 1,
                        AccountingPeriodId: command.AccountingPeriodId,
                        AsOfDate: command.AsOfDate ?? new DateOnly(2026, 12, 31),
                        TitleEn: string.IsNullOrWhiteSpace(command.TitleEn) ? "Executive Management BI Pack" : command.TitleEn.Trim(),
                        TitleAr: string.IsNullOrWhiteSpace(command.TitleAr) ? "حزمة التقارير الإدارية التنفيذية" : command.TitleAr.Trim(),
                        KpiCount: 11,
                        WarningCount: 0,
                        CriticalCount: 0,
                        ManifestSha256Hex: hashHex,
                        GeneratedByUserId: actor.UserId,
                        GeneratedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                        Notes: command.Notes,
                        CommandId: command.CommandId),
                    manifestJson);

                _packs.Add(detail);
                return Task.FromResult(new AnalyticsResult<AnalyticsManagementPackDetailSnapshot>(
                    AnalyticsOperationStatus.Success,
                    detail,
                    []));
            }
        }

        public Task<AnalyticsManagementPackVerificationSnapshot?> VerifyManagementPackAsync(
            long companyId,
            long packId,
            DateTime verifiedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var pack = _packs.FirstOrDefault(p => p.Summary.CompanyId == companyId && p.Summary.Id == packId);
                if (pack is null)
                {
                    return Task.FromResult<AnalyticsManagementPackVerificationSnapshot?>(null);
                }

                var computedHex = Convert.ToHexString(AnalyticsRules.ComputeManifestHashSha256(pack.ManifestJson)).ToLowerInvariant();
                var isValid = string.Equals(pack.Summary.ManifestSha256Hex, computedHex, StringComparison.OrdinalIgnoreCase);

                return Task.FromResult<AnalyticsManagementPackVerificationSnapshot?>(
                    new AnalyticsManagementPackVerificationSnapshot(
                        PackId: pack.Summary.Id,
                        CompanyId: pack.Summary.CompanyId,
                        PackCode: pack.Summary.PackCode,
                        IsManifestHashValid: isValid,
                        ExpectedManifestSha256Hex: pack.Summary.ManifestSha256Hex,
                        ComputedManifestSha256Hex: computedHex,
                        VerifiedAtUtc: verifiedAtUtc,
                        FailureReason: isValid ? null : "Manifest hash mismatch."));
            }
        }
    }
}
