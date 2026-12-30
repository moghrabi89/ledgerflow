using System.Text;
using LedgerFlow.Application.Analytics;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Dimensions;
using Xunit;

namespace LedgerFlow.Application.Tests;

public sealed class AnalyticsServiceTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 6, 15, 10, 30, 0, TimeSpan.Zero);

    private static AnalyticsActor CreateActor(params string[] permissions) =>
        new(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>(permissions, StringComparer.Ordinal),
            CorrelationId: Guid.NewGuid(),
            OccurredAtUtc: FixedNow,
            ClientMachine: "TEST-HOST");

    private static AnalyticsPrintActor CreatePrintActor(params string[] permissions) =>
        new(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>(permissions, StringComparer.Ordinal),
            CorrelationId: Guid.NewGuid(),
            OccurredAtUtc: FixedNow);

    private static AnalyticsService CreateService(FakeAnalyticsStore store) =>
        new(store, new FixedTimeProvider(FixedNow));

    [Fact]
    public async Task GetKpiScorecardAsyncEnforcesPermissionsAndValidation()
    {
        var store = new FakeAnalyticsStore();
        var service = CreateService(store);

        var forbidden = await service.GetKpiScorecardAsync(
            CreateActor(),
            new AnalyticsScorecardQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, forbidden.Status);

        var invalidIds = await service.GetKpiScorecardAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsScorecardQuery(FiscalYearId: 0, AccountingPeriodId: -5),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, invalidIds.Status);
        Assert.Equal(2, invalidIds.Issues.Count);

        var okWithReportsView = await service.GetKpiScorecardAsync(
            CreateActor(PermissionKeys.ReportsView),
            new AnalyticsScorecardQuery(FiscalYearId: 2026),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, okWithReportsView.Status);
        Assert.NotNull(okWithReportsView.Value);
        Assert.Equal(AnalyticsRules.OperationalIndicatorClassification, okWithReportsView.Value.IndicatorClassification);
    }

    [Fact]
    public async Task GetMultiPeriodTrendAsyncEnforcesPermissionsAndValidation()
    {
        var store = new FakeAnalyticsStore();
        var service = CreateService(store);

        var forbidden = await service.GetMultiPeriodTrendAsync(
            CreateActor(),
            new AnalyticsTrendQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, forbidden.Status);

        var invalid = await service.GetMultiPeriodTrendAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsTrendQuery(FiscalYearId: -1),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, invalid.Status);

        var ok = await service.GetMultiPeriodTrendAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsTrendQuery(FiscalYearId: 2026),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, ok.Status);
        Assert.Equal(2, ok.Value!.Periods.Count);
    }

    [Fact]
    public async Task GetDimensionalBreakdownAsyncEnforcesPermissionsAndValidation()
    {
        var store = new FakeAnalyticsStore();
        var service = CreateService(store);

        var forbidden = await service.GetDimensionalBreakdownAsync(
            CreateActor(),
            new AnalyticsDimensionalBreakdownQuery(OrganizationalDimensionType.Branch),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, forbidden.Status);

        var invalid = await service.GetDimensionalBreakdownAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsDimensionalBreakdownQuery(
                DimensionType: (OrganizationalDimensionType)99,
                FiscalYearId: 0,
                FromDate: new DateOnly(2026, 6, 1),
                ToDate: new DateOnly(2026, 5, 1)),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(3, invalid.Issues.Count);

        var ok = await service.GetDimensionalBreakdownAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsDimensionalBreakdownQuery(
                OrganizationalDimensionType.Branch,
                FiscalYearId: 2026,
                FromDate: new DateOnly(2026, 1, 1),
                ToDate: new DateOnly(2026, 6, 30)),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, ok.Status);
        Assert.True(ok.Value!.IsDimensionalSubset);
    }

    [Fact]
    public async Task ExportScorecardCsvAsyncProducesSafeBomCsvAndHandlesErrors()
    {
        var store = new FakeAnalyticsStore();
        var service = CreateService(store);

        var forbidden = await service.ExportScorecardCsvAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsScorecardQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, forbidden.Status);

        var invalid = await service.ExportScorecardCsvAsync(
            CreateActor(PermissionKeys.AnalyticsExport),
            new AnalyticsScorecardQuery(FiscalYearId: 0),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, invalid.Status);

        store.NextScorecardResult = new AnalyticsResult<AnalyticsKpiScorecardSnapshot>(
            AnalyticsOperationStatus.NotFound,
            null,
            [new AnalyticsIssue(AnalyticsIssueCodes.ResourceNotFound, "Missing")]);

        var propagated = await service.ExportScorecardCsvAsync(
            CreateActor(PermissionKeys.ReportsExport),
            new AnalyticsScorecardQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.NotFound, propagated.Status);

        store.NextScorecardResult = null;
        var exported = await service.ExportScorecardCsvAsync(
            CreateActor(PermissionKeys.AnalyticsExport),
            new AnalyticsScorecardQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, exported.Status);
        var payload = exported.Value!;
        Assert.Equal("text/csv; charset=utf-8", payload.ContentType);
        Assert.StartsWith("analytics-kpi-scorecard-FY2026-", payload.FileName, StringComparison.Ordinal);
        Assert.Equal(0xEF, payload.ContentBytes[0]);
        Assert.Equal(0xBB, payload.ContentBytes[1]);
        Assert.Equal(0xBF, payload.ContentBytes[2]);

        var csvText = Encoding.UTF8.GetString(payload.ContentBytes[3..]);
        Assert.Contains("'=FormulaName", csvText, StringComparison.Ordinal);
        Assert.Contains("OperationalIndicator", csvText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportTrendCsvAsyncProducesSafeBomCsvAndHandlesErrors()
    {
        var store = new FakeAnalyticsStore();
        var service = CreateService(store);

        var forbidden = await service.ExportTrendCsvAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsTrendQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, forbidden.Status);

        var invalid = await service.ExportTrendCsvAsync(
            CreateActor(PermissionKeys.AnalyticsExport),
            new AnalyticsTrendQuery(FiscalYearId: -2),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, invalid.Status);

        store.NextTrendResult = new AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>(
            AnalyticsOperationStatus.NotFound,
            null,
            [new AnalyticsIssue(AnalyticsIssueCodes.ResourceNotFound, "Missing")]);
        var propagated = await service.ExportTrendCsvAsync(
            CreateActor(PermissionKeys.ReportsExport),
            new AnalyticsTrendQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.NotFound, propagated.Status);

        store.NextTrendResult = null;
        var exported = await service.ExportTrendCsvAsync(
            CreateActor(PermissionKeys.AnalyticsExport),
            new AnalyticsTrendQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, exported.Status);
        var csvText = Encoding.UTF8.GetString(exported.Value!.ContentBytes[3..]);
        Assert.Contains("'+Period 1", csvText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KpiTargetOperationsEnforcePermissionsValidationAndConcurrency()
    {
        var store = new FakeAnalyticsStore();
        var service = CreateService(store);

        var listForbidden = await service.ListKpiTargetsAsync(
            CreateActor(),
            new AnalyticsKpiTargetQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, listForbidden.Status);

        var listOk = await service.ListKpiTargetsAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsKpiTargetQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, listOk.Status);

        var upsertForbidden = await service.UpsertKpiTargetAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new UpsertAnalyticsKpiTargetCommand(
                Guid.NewGuid(), 2026, AnalyticsKpiCodes.CurrentRatio,
                AnalyticsKpiDirection.HigherIsBetter, 2.0m, 1.5m, 1.0m),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, upsertForbidden.Status);

        var upsertInvalid = await service.UpsertKpiTargetAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            new UpsertAnalyticsKpiTargetCommand(
                Guid.Empty, 0, "INVALID_KPI",
                AnalyticsKpiDirection.HigherIsBetter, 1.0m, 2.0m, 3.0m, new string('x', 1001)),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, upsertInvalid.Status);
        Assert.Equal(4, upsertInvalid.Issues.Count);

        var upsertOk = await service.UpsertKpiTargetAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            new UpsertAnalyticsKpiTargetCommand(
                Guid.NewGuid(), 2026, AnalyticsKpiCodes.CurrentRatio,
                AnalyticsKpiDirection.HigherIsBetter, 2.0m, 1.5m, 1.0m, "Liquidity target"),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, upsertOk.Status);

        var archiveForbidden = await service.ArchiveKpiTargetAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            1,
            new ArchiveAnalyticsKpiTargetCommand([1, 2]),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, archiveForbidden.Status);

        var archiveInvalid = await service.ArchiveKpiTargetAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            0,
            new ArchiveAnalyticsKpiTargetCommand([], new string('n', 1001)),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, archiveInvalid.Status);
        Assert.Equal(3, archiveInvalid.Issues.Count);

        var archiveNullRv = await service.ArchiveKpiTargetAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            1,
            new ArchiveAnalyticsKpiTargetCommand(null!),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, archiveNullRv.Status);

        var archiveConflict = await service.ArchiveKpiTargetAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            upsertOk.Value!.Id,
            new ArchiveAnalyticsKpiTargetCommand([9, 9]),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ConcurrencyConflict, archiveConflict.Status);

        var archiveOk = await service.ArchiveKpiTargetAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            upsertOk.Value.Id,
            new ArchiveAnalyticsKpiTargetCommand(upsertOk.Value.RowVersion, "Superseded"),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, archiveOk.Status);
        Assert.Equal(AnalyticsKpiTargetStatus.Archived, archiveOk.Value!.Status);
    }

    [Fact]
    public async Task SavedReportOperationsEnforceAllowlistedFiltersAndLocking()
    {
        var store = new FakeAnalyticsStore();
        var service = CreateService(store);

        var listForbidden = await service.ListSavedReportsAsync(
            CreateActor(),
            new AnalyticsSavedReportQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, listForbidden.Status);

        var listOk = await service.ListSavedReportsAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new AnalyticsSavedReportQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, listOk.Status);

        var saveForbidden = await service.SaveReportDefinitionAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            new SaveAnalyticsReportDefinitionCommand(
                Guid.NewGuid(), "RPT-1", "Exec", "تنفيذي",
                AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                new AnalyticsSavedReportFilterDefinition()),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, saveForbidden.Status);

        var saveInvalidNullFilters = await service.SaveReportDefinitionAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            new SaveAnalyticsReportDefinitionCommand(
                Guid.Empty, " ", new string('a', 201), "",
                (AnalyticsSavedReportKind)99,
                null!,
                Description: new string('d', 1001)),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, saveInvalidNullFilters.Status);
        Assert.True(saveInvalidNullFilters.Issues.Count >= 6);

        var saveInvalidFilters = await service.SaveReportDefinitionAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            new SaveAnalyticsReportDefinitionCommand(
                Guid.NewGuid(), "RPT-BAD", "Exec", "تنفيذي",
                AnalyticsSavedReportKind.DimensionalBreakdown,
                new AnalyticsSavedReportFilterDefinition(
                    FiscalYearId: 0,
                    AccountingPeriodId: -1,
                    FromDate: new DateOnly(2026, 5, 1),
                    ToDate: new DateOnly(2026, 4, 1),
                    DimensionType: (OrganizationalDimensionType)99,
                    DimensionId: 0,
                    KpiCodes: ["UNKNOWN_KPI", " "])),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, saveInvalidFilters.Status);
        Assert.Equal(7, saveInvalidFilters.Issues.Count);

        var saveOk = await service.SaveReportDefinitionAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            new SaveAnalyticsReportDefinitionCommand(
                Guid.NewGuid(), "RPT-EXEC-01", "Executive Scorecard", "بطاقة الأداء",
                AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                new AnalyticsSavedReportFilterDefinition(
                    FiscalYearId: 2026,
                    DimensionType: OrganizationalDimensionType.Branch,
                    DimensionId: 5,
                    KpiCodes: [AnalyticsKpiCodes.NetProfitMarginPct, AnalyticsKpiCodes.CurrentRatio, AnalyticsKpiCodes.CurrentRatio])),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, saveOk.Status);
        Assert.Contains("CURRENT_RATIO", saveOk.Value!.DefinitionJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT", saveOk.Value.DefinitionJson, StringComparison.OrdinalIgnoreCase);

        var lockForbidden = await service.LockSavedReportAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            saveOk.Value.Id,
            new LockAnalyticsSavedReportCommand(saveOk.Value.RowVersion),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Forbidden, lockForbidden.Status);

        var lockInvalid = await service.LockSavedReportAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            0,
            new LockAnalyticsSavedReportCommand([]),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, lockInvalid.Status);
        Assert.Equal(2, lockInvalid.Issues.Count);

        var lockNullRv = await service.LockSavedReportAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            saveOk.Value.Id,
            new LockAnalyticsSavedReportCommand(null!),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, lockNullRv.Status);

        var lockConflict = await service.LockSavedReportAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            saveOk.Value.Id,
            new LockAnalyticsSavedReportCommand([8, 8]),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ConcurrencyConflict, lockConflict.Status);

        var lockOk = await service.LockSavedReportAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            saveOk.Value.Id,
            new LockAnalyticsSavedReportCommand(saveOk.Value.RowVersion),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, lockOk.Status);
        Assert.Equal(AnalyticsSavedReportStatus.Locked, lockOk.Value!.Status);
    }

    [Fact]
    public async Task ManagementPackOperationsEnforcePermissionsValidationAndVerification()
    {
        var store = new FakeAnalyticsStore();
        var service = CreateService(store);

        Assert.Equal(
            AnalyticsOperationStatus.Forbidden,
            (await service.ListManagementPacksAsync(CreateActor(), CancellationToken.None)).Status);
        Assert.Equal(
            AnalyticsOperationStatus.Success,
            (await service.ListManagementPacksAsync(CreateActor(PermissionKeys.AnalyticsView), CancellationToken.None)).Status);

        Assert.Equal(
            AnalyticsOperationStatus.Forbidden,
            (await service.GetManagementPackAsync(CreateActor(), 1, CancellationToken.None)).Status);
        Assert.Equal(
            AnalyticsOperationStatus.ValidationFailed,
            (await service.GetManagementPackAsync(CreateActor(PermissionKeys.AnalyticsView), 0, CancellationToken.None)).Status);
        Assert.Equal(
            AnalyticsOperationStatus.NotFound,
            (await service.GetManagementPackAsync(CreateActor(PermissionKeys.AnalyticsView), 999, CancellationToken.None)).Status);

        Assert.Equal(
            AnalyticsOperationStatus.Forbidden,
            (await service.GenerateManagementPackAsync(
                CreateActor(PermissionKeys.AnalyticsView),
                new GenerateAnalyticsManagementPackCommand(Guid.NewGuid()),
                CancellationToken.None)).Status);

        var genInvalid = await service.GenerateManagementPackAsync(
            CreateActor(PermissionKeys.AnalyticsExport),
            new GenerateAnalyticsManagementPackCommand(
                Guid.Empty,
                FiscalYearId: 0,
                AccountingPeriodId: -1,
                TitleEn: new string('e', 201),
                TitleAr: new string('a', 201),
                Notes: new string('n', 1001)),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.ValidationFailed, genInvalid.Status);
        Assert.Equal(6, genInvalid.Issues.Count);

        var generated = await service.GenerateManagementPackAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            new GenerateAnalyticsManagementPackCommand(Guid.NewGuid(), FiscalYearId: 2026),
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, generated.Status);
        var packId = generated.Value!.Summary.Id;

        var fetched = await service.GetManagementPackAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            packId,
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, fetched.Status);

        Assert.Equal(
            AnalyticsOperationStatus.Forbidden,
            (await service.VerifyManagementPackAsync(CreateActor(), packId, CancellationToken.None)).Status);
        Assert.Equal(
            AnalyticsOperationStatus.ValidationFailed,
            (await service.VerifyManagementPackAsync(CreateActor(PermissionKeys.AnalyticsView), 0, CancellationToken.None)).Status);
        Assert.Equal(
            AnalyticsOperationStatus.NotFound,
            (await service.VerifyManagementPackAsync(CreateActor(PermissionKeys.AnalyticsView), 999, CancellationToken.None)).Status);

        var verified = await service.VerifyManagementPackAsync(
            CreateActor(PermissionKeys.AnalyticsView),
            packId,
            CancellationToken.None);
        Assert.Equal(AnalyticsOperationStatus.Success, verified.Status);
        Assert.True(verified.Value!.IsManifestHashValid);
    }

    [Fact]
    public async Task AnalyticsPrintModelServiceCoversAllPathsAndNonStatutoryStamping()
    {
        var store = new FakeAnalyticsStore();
        var analyticsService = CreateService(store);
        var companyStore = new FakeCompanySettingsStore();
        var printService = new AnalyticsPrintModelService(
            new CompanySettingsService(companyStore),
            analyticsService,
            new FixedTimeProvider(FixedNow));

        // Permission checks
        Assert.Equal(
            AnalyticsPrintOperationStatus.Forbidden,
            (await printService.ExecutiveScorecardAsync(
                CreatePrintActor(PermissionKeys.ReportsPrint),
                new AnalyticsScorecardQuery(),
                CancellationToken.None)).Status);

        Assert.Equal(
            AnalyticsPrintOperationStatus.Forbidden,
            (await printService.ExecutiveScorecardAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView),
                new AnalyticsScorecardQuery(),
                CancellationToken.None,
                AnalyticsPrintOutputPurpose.Print)).Status);

        Assert.Equal(
            AnalyticsPrintOperationStatus.Forbidden,
            (await printService.ExecutiveScorecardAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView),
                new AnalyticsScorecardQuery(),
                CancellationToken.None,
                AnalyticsPrintOutputPurpose.Export)).Status);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            printService.ExecutiveScorecardAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
                new AnalyticsScorecardQuery(),
                CancellationToken.None,
                (AnalyticsPrintOutputPurpose)99));

        // Happy path (Print)
        var printOk = await printService.ExecutiveScorecardAsync(
            CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
            new AnalyticsScorecardQuery(),
            CancellationToken.None,
            AnalyticsPrintOutputPurpose.Print);
        Assert.Equal(AnalyticsPrintOperationStatus.Success, printOk.Status);
        Assert.False(printOk.Value!.Context.IsStatutoryStatement);
        Assert.Equal(AnalyticsRules.OperationalIndicatorClassification, printOk.Value.Context.IndicatorClassification);
        Assert.Equal(AnalyticsRules.NonStatutoryDisclaimerEn, printOk.Value.Context.DisclaimerEn);
        Assert.Equal(AnalyticsRules.NonStatutoryDisclaimerAr, printOk.Value.Context.DisclaimerAr);

        // Happy path (Export via Reports.View + Reports.Export)
        var exportOk = await printService.ExecutiveScorecardAsync(
            CreatePrintActor(PermissionKeys.ReportsView, PermissionKeys.ReportsExport),
            new AnalyticsScorecardQuery(),
            CancellationToken.None,
            AnalyticsPrintOutputPurpose.Export);
        Assert.Equal(AnalyticsPrintOperationStatus.Success, exportOk.Status);

        // Failure mapping
        store.NextScorecardResult = new AnalyticsResult<AnalyticsKpiScorecardSnapshot>(
            AnalyticsOperationStatus.NotFound, null, [new AnalyticsIssue("NF", "Not found")]);
        Assert.Equal(
            AnalyticsPrintOperationStatus.NotFound,
            (await printService.ExecutiveScorecardAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
                new AnalyticsScorecardQuery(),
                CancellationToken.None)).Status);

        store.NextScorecardResult = new AnalyticsResult<AnalyticsKpiScorecardSnapshot>(
            AnalyticsOperationStatus.Conflict, null, [new AnalyticsIssue("CF", "Conflict")]);
        Assert.Equal(
            AnalyticsPrintOperationStatus.Conflict,
            (await printService.ExecutiveScorecardAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
                new AnalyticsScorecardQuery(),
                CancellationToken.None)).Status);

        store.NextScorecardResult = new AnalyticsResult<AnalyticsKpiScorecardSnapshot>(
            AnalyticsOperationStatus.Forbidden, null, []);
        Assert.Equal(
            AnalyticsPrintOperationStatus.Forbidden,
            (await printService.ExecutiveScorecardAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
                new AnalyticsScorecardQuery(),
                CancellationToken.None)).Status);

        store.NextScorecardResult = new AnalyticsResult<AnalyticsKpiScorecardSnapshot>(
            AnalyticsOperationStatus.ValidationFailed, null, [new AnalyticsIssue("VF", "Invalid")]);
        Assert.Equal(
            AnalyticsPrintOperationStatus.IntegrityFault,
            (await printService.ExecutiveScorecardAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
                new AnalyticsScorecardQuery(),
                CancellationToken.None)).Status);

        store.NextScorecardResult = null;

        // Company profile missing & invalid policy
        companyStore.Profile = null;
        var missingCompany = await printService.ExecutiveScorecardAsync(
            CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
            new AnalyticsScorecardQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsPrintOperationStatus.IntegrityFault, missingCompany.Status);
        Assert.Equal(AnalyticsPrintIssueCodes.CompanyProfileMissing, missingCompany.Issues[0].Code);

        companyStore.Profile = FakeCompanySettingsStore.DefaultProfile with { BaseCurrencyCode = "USD" };
        var invalidPolicy = await printService.ExecutiveScorecardAsync(
            CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
            new AnalyticsScorecardQuery(),
            CancellationToken.None);
        Assert.Equal(AnalyticsPrintOperationStatus.IntegrityFault, invalidPolicy.Status);
        Assert.Equal(AnalyticsPrintIssueCodes.CompanyPolicyInvalid, invalidPolicy.Issues[0].Code);

        companyStore.Profile = FakeCompanySettingsStore.DefaultProfile;

        // Management Pack print model
        Assert.Equal(
            AnalyticsPrintOperationStatus.Forbidden,
            (await printService.ManagementPackSummaryAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView),
                1,
                CancellationToken.None)).Status);

        Assert.Equal(
            AnalyticsPrintOperationStatus.NotFound,
            (await printService.ManagementPackSummaryAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
                999,
                CancellationToken.None)).Status);

        var genPack = await analyticsService.GenerateManagementPackAsync(
            CreateActor(PermissionKeys.AnalyticsManage),
            new GenerateAnalyticsManagementPackCommand(Guid.NewGuid(), FiscalYearId: 2026),
            CancellationToken.None);
        var packId = genPack.Value!.Summary.Id;

        store.ReturnNullOnVerify = true;
        Assert.Equal(
            AnalyticsPrintOperationStatus.NotFound,
            (await printService.ManagementPackSummaryAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
                packId,
                CancellationToken.None)).Status);
        store.ReturnNullOnVerify = false;

        companyStore.Profile = null;
        Assert.Equal(
            AnalyticsPrintOperationStatus.IntegrityFault,
            (await printService.ManagementPackSummaryAsync(
                CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.ReportsPrint),
                packId,
                CancellationToken.None)).Status);

        companyStore.Profile = FakeCompanySettingsStore.DefaultProfile;
        var packPrintOk = await printService.ManagementPackSummaryAsync(
            CreatePrintActor(PermissionKeys.AnalyticsView, PermissionKeys.AnalyticsExport),
            packId,
            CancellationToken.None,
            AnalyticsPrintOutputPurpose.Export);
        Assert.Equal(AnalyticsPrintOperationStatus.Success, packPrintOk.Status);
        Assert.False(packPrintOk.Value!.Context.IsStatutoryStatement);
        Assert.True(packPrintOk.Value.Verification.IsManifestHashValid);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeCompanySettingsStore : ICompanySettingsStore
    {
        public static readonly CompanyProfileSnapshot DefaultProfile = new(
            Id: 1,
            Code: "COMP01",
            NameEn: "LedgerFlow Test Co",
            NameAr: "شركة اختبار",
            TaxRegistrationNo: "123456789",
            NationalOrCompanyNo: "987654321",
            BaseCurrencyCode: "JOD",
            CurrencyScale: 3,
            IsActive: true,
            RowVersion: [1, 0, 0, 0]);

        public CompanyProfileSnapshot? Profile { get; set; } = DefaultProfile;

        public Task<CompanyProfileSnapshot?> GetCompanyAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult(Profile);

        public Task<CompanySettingsSnapshot?> GetSettingsAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<CompanySettingsSnapshot?>(null);

        public Task<CompanySettingsStoreUpdateResult> UpdateSettingsAsync(
            long companyId, long userId, Guid correlationId, DateTime occurredAtUtc,
            CompanySettingsMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            Task.FromResult(new CompanySettingsStoreUpdateResult(CompanySettingsStoreUpdateStatus.NotFound, null));
    }

    private sealed class FakeAnalyticsStore : IAnalyticsStore
    {
        private readonly List<AnalyticsKpiTargetSnapshot> _targets = [];
        private readonly List<AnalyticsSavedReportSnapshot> _reports = [];
        private readonly List<AnalyticsManagementPackDetailSnapshot> _packs = [];
        private long _nextId = 1;

        public AnalyticsResult<AnalyticsKpiScorecardSnapshot>? NextScorecardResult { get; set; }
        public AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>? NextTrendResult { get; set; }
        public bool ReturnNullOnVerify { get; set; }

        public Task<AnalyticsResult<AnalyticsKpiScorecardSnapshot>> GetKpiScorecardAsync(
            long companyId, AnalyticsScorecardQuery query, DateTime generatedAtUtc, CancellationToken cancellationToken)
        {
            if (NextScorecardResult is not null)
            {
                return Task.FromResult(NextScorecardResult);
            }

            var inputs = new AnalyticsFinancialInputs(
                CurrentAssets: 5000m, Inventory: 1000m, TotalAssets: 10000m,
                CurrentLiabilities: 2500m, TotalLiabilities: 4000m, TotalEquity: 6000m,
                Revenue: 8000m, CostOfGoodsSold: 3000m, OperatingExpenses: 2000m, NetIncome: 3000m,
                EndingReceivables: 1200m, EndingPayables: 800m, AverageInventory: 1000m,
                PeriodDays: 180, BudgetTotal: 5000m, BudgetActualTotal: 4500m, CurrencyScale: 3);

            var kpis = AnalyticsRules.EvaluateKpiScorecard(inputs).ToList();
            kpis[0] = kpis[0] with { NameEn = "=FormulaName" };

            var snapshot = new AnalyticsKpiScorecardSnapshot(
                companyId, 2026, "FY2026", query.AccountingPeriodId,
                new DateOnly(2026, 1, 1), query.AsOfDate ?? new DateOnly(2026, 6, 30),
                "JOD", 3,
                AnalyticsRules.OperationalIndicatorClassification,
                AnalyticsRules.NonStatutoryDisclaimerEn,
                AnalyticsRules.NonStatutoryDisclaimerAr,
                generatedAtUtc,
                kpis.Count, 0, 0, 0,
                inputs, kpis);

            return Task.FromResult(new AnalyticsResult<AnalyticsKpiScorecardSnapshot>(
                AnalyticsOperationStatus.Success, snapshot, []));
        }

        public Task<AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>> GetMultiPeriodTrendAsync(
            long companyId, AnalyticsTrendQuery query, DateTime generatedAtUtc, CancellationToken cancellationToken)
        {
            if (NextTrendResult is not null)
            {
                return Task.FromResult(NextTrendResult);
            }

            AnalyticsPeriodTrendPoint[] periods =
            [
                new(1, 1, "+Period 1", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31),
                    1000m, 400m, 200m, 600m, 400m, 60m, 40m, 900m),
                new(2, 2, "Period 2", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28),
                    0m, 0m, 0m, 0m, 0m, null, null, 900m)
            ];

            var snapshot = new AnalyticsMultiPeriodTrendSnapshot(
                companyId, 2026, "FY2026", "JOD", 3,
                AnalyticsRules.OperationalIndicatorClassification,
                AnalyticsRules.NonStatutoryDisclaimerEn,
                AnalyticsRules.NonStatutoryDisclaimerAr,
                generatedAtUtc,
                1000m, 400m, 200m, 400m, 1800m, periods);

            return Task.FromResult(new AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>(
                AnalyticsOperationStatus.Success, snapshot, []));
        }

        public Task<AnalyticsResult<AnalyticsDimensionalBreakdownSnapshot>> GetDimensionalBreakdownAsync(
            long companyId, AnalyticsDimensionalBreakdownQuery query, DateTime generatedAtUtc, CancellationToken cancellationToken)
        {
            AnalyticsDimensionalSliceRow[] slices =
            [
                new(1, "BR-01", "Amman", "عمان", false, 800m, 300m, 500m, 80m, 75m),
                new(null, "UNASSIGNED", "Unassigned", "غير مخصص", true, 200m, 100m, 100m, 20m, 25m)
            ];

            var snapshot = new AnalyticsDimensionalBreakdownSnapshot(
                companyId, 2026, "FY2026", query.DimensionType,
                query.FromDate ?? new DateOnly(2026, 1, 1),
                query.ToDate ?? new DateOnly(2026, 12, 31),
                "JOD", 3, true,
                AnalyticsRules.OperationalIndicatorClassification,
                AnalyticsRules.NonStatutoryDisclaimerEn,
                AnalyticsRules.NonStatutoryDisclaimerAr,
                generatedAtUtc,
                1000m, 400m, 600m, slices);

            return Task.FromResult(new AnalyticsResult<AnalyticsDimensionalBreakdownSnapshot>(
                AnalyticsOperationStatus.Success, snapshot, []));
        }

        public Task<IReadOnlyList<AnalyticsKpiTargetSnapshot>> ListKpiTargetsAsync(
            long companyId, AnalyticsKpiTargetQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AnalyticsKpiTargetSnapshot>>(_targets.ToArray());

        public Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> UpsertKpiTargetAsync(
            AnalyticsActor actor, UpsertAnalyticsKpiTargetCommand command, CancellationToken cancellationToken)
        {
            var snap = new AnalyticsKpiTargetSnapshot(
                _nextId++, actor.CompanyId, command.FiscalYearId, command.KpiCode,
                command.Direction, command.TargetValue, command.WarningThreshold, command.CriticalThreshold,
                AnalyticsKpiTargetStatus.Active, command.Notes,
                actor.UserId, actor.OccurredAtUtc.UtcDateTime, null, null, command.CommandId, [1, 2, 3]);
            _targets.Add(snap);
            return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                AnalyticsOperationStatus.Success, snap, []));
        }

        public Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> ArchiveKpiTargetAsync(
            AnalyticsActor actor, long targetId, ArchiveAnalyticsKpiTargetCommand command, CancellationToken cancellationToken)
        {
            var index = _targets.FindIndex(t => t.Id == targetId);
            if (index < 0)
            {
                return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                    AnalyticsOperationStatus.NotFound, null, [new AnalyticsIssue(AnalyticsIssueCodes.ResourceNotFound, "Not found")]));
            }

            var existing = _targets[index];
            if (!existing.RowVersion.SequenceEqual(command.ExpectedRowVersion))
            {
                return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                    AnalyticsOperationStatus.ConcurrencyConflict, null, [new AnalyticsIssue(AnalyticsIssueCodes.ConcurrencyConflict, "Conflict")]));
            }

            var updated = existing with
            {
                Status = AnalyticsKpiTargetStatus.Archived,
                UpdatedByUserId = actor.UserId,
                UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime
            };
            _targets[index] = updated;
            return Task.FromResult(new AnalyticsResult<AnalyticsKpiTargetSnapshot>(
                AnalyticsOperationStatus.Success, updated, []));
        }

        public Task<IReadOnlyList<AnalyticsSavedReportSnapshot>> ListSavedReportsAsync(
            long companyId, AnalyticsSavedReportQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AnalyticsSavedReportSnapshot>>(_reports.ToArray());

        public Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> SaveReportDefinitionAsync(
            AnalyticsActor actor, SaveAnalyticsReportDefinitionCommand command, string canonicalDefinitionJson, CancellationToken cancellationToken)
        {
            var snap = new AnalyticsSavedReportSnapshot(
                _nextId++, actor.CompanyId, command.ReportCode, command.NameEn, command.NameAr,
                command.Kind, AnalyticsSavedReportStatus.Active, canonicalDefinitionJson,
                command.IsShared, command.Description,
                actor.UserId, actor.OccurredAtUtc.UtcDateTime, null, null, command.CommandId, [4, 5, 6]);
            _reports.Add(snap);
            return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                AnalyticsOperationStatus.Success, snap, []));
        }

        public Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> LockSavedReportAsync(
            AnalyticsActor actor, long reportId, LockAnalyticsSavedReportCommand command, CancellationToken cancellationToken)
        {
            var index = _reports.FindIndex(r => r.Id == reportId);
            if (index < 0)
            {
                return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                    AnalyticsOperationStatus.NotFound, null, [new AnalyticsIssue(AnalyticsIssueCodes.ResourceNotFound, "Not found")]));
            }

            var existing = _reports[index];
            if (!existing.RowVersion.SequenceEqual(command.ExpectedRowVersion))
            {
                return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                    AnalyticsOperationStatus.ConcurrencyConflict, null, [new AnalyticsIssue(AnalyticsIssueCodes.ConcurrencyConflict, "Conflict")]));
            }

            var updated = existing with
            {
                Status = AnalyticsSavedReportStatus.Locked,
                UpdatedByUserId = actor.UserId,
                UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime
            };
            _reports[index] = updated;
            return Task.FromResult(new AnalyticsResult<AnalyticsSavedReportSnapshot>(
                AnalyticsOperationStatus.Success, updated, []));
        }

        public Task<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>> ListManagementPacksAsync(
            long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>>(_packs.Select(p => p.Summary).ToArray());

        public Task<AnalyticsManagementPackDetailSnapshot?> GetManagementPackAsync(
            long companyId, long packId, CancellationToken cancellationToken) =>
            Task.FromResult(_packs.SingleOrDefault(p => p.Summary.Id == packId));

        public Task<AnalyticsResult<AnalyticsManagementPackDetailSnapshot>> GenerateManagementPackAsync(
            AnalyticsActor actor, GenerateAnalyticsManagementPackCommand command, CancellationToken cancellationToken)
        {
            var manifest = "{\"indicatorClassification\":\"OperationalIndicator\"}";
            var hash = Convert.ToHexString(AnalyticsRules.ComputeManifestHashSha256(manifest)).ToLowerInvariant();
            var summary = new AnalyticsManagementPackSummarySnapshot(
                _nextId++, actor.CompanyId, "BIPK-20260615-0001", command.FiscalYearId ?? 2026,
                command.AccountingPeriodId, command.AsOfDate ?? new DateOnly(2026, 6, 15),
                command.TitleEn ?? "Executive BI Pack", command.TitleAr ?? "حزمة التقارير",
                11, 0, 0, hash, actor.UserId, actor.OccurredAtUtc.UtcDateTime, command.Notes, command.CommandId);
            var detail = new AnalyticsManagementPackDetailSnapshot(summary, manifest);
            _packs.Add(detail);
            return Task.FromResult(new AnalyticsResult<AnalyticsManagementPackDetailSnapshot>(
                AnalyticsOperationStatus.Success, detail, []));
        }

        public Task<AnalyticsManagementPackVerificationSnapshot?> VerifyManagementPackAsync(
            long companyId, long packId, DateTime verifiedAtUtc, CancellationToken cancellationToken)
        {
            if (ReturnNullOnVerify)
            {
                return Task.FromResult<AnalyticsManagementPackVerificationSnapshot?>(null);
            }

            var pack = _packs.SingleOrDefault(p => p.Summary.Id == packId);
            if (pack is null)
            {
                return Task.FromResult<AnalyticsManagementPackVerificationSnapshot?>(null);
            }

            var computed = Convert.ToHexString(AnalyticsRules.ComputeManifestHashSha256(pack.ManifestJson)).ToLowerInvariant();
            var valid = string.Equals(computed, pack.Summary.ManifestSha256Hex, StringComparison.Ordinal);
            return Task.FromResult<AnalyticsManagementPackVerificationSnapshot?>(
                new AnalyticsManagementPackVerificationSnapshot(
                    pack.Summary.Id, pack.Summary.CompanyId, pack.Summary.PackCode,
                    valid, pack.Summary.ManifestSha256Hex, computed, verifiedAtUtc,
                    valid ? null : "Hash mismatch"));
        }
    }
}
