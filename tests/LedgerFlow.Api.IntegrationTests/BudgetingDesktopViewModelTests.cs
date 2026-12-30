using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class BudgetingDesktopViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task BudgetingApiClientCoversAllReadWriteEndpointsAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var summary = CreateVersionSummary(101, "OPEX-2026", 1, "Draft");
        var approvedSummary = CreateVersionSummary(101, "OPEX-2026", 1, "Approved");
        var lockedSummary = CreateVersionSummary(101, "OPEX-2026", 1, "Locked");
        var detail = CreateVersionDetail(summary);
        var approvedDetail = CreateVersionDetail(approvedSummary);
        var lockedDetail = CreateVersionDetail(lockedSummary);
        var revision = CreateRevisionResponse(201, 101, 1, "Draft", 500.000m);
        var approvedRevision = CreateRevisionResponse(201, 101, 1, "Approved", 500.000m);
        var variance = CreateVarianceReport(101);
        var rolling = CreateRollingForecastReport(101);
        var variancePrint = CreateVariancePrintModel(variance);
        var rollingPrint = CreateRollingForecastPrintModel(rolling);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/budgeting/versions?fiscalYearId=2026&budgetCode=OPEX-2026&status=Draft",
                new[] { summary }),
            2 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/budgeting/versions/101",
                detail),
            3 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/budgeting/versions/101/variance?fromPeriodNo=1&toPeriodNo=6&branchId=7&includeUnbudgeted=true",
                variance),
            4 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/budgeting/versions/101/rolling-forecast?closedThroughPeriodNo=6&branchId=7",
                rolling),
            5 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/budgeting/versions/101/variance/print-model?fromPeriodNo=1&toPeriodNo=6&includeUnbudgeted=true&purpose=Print",
                variancePrint),
            6 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/budgeting/versions/101/rolling-forecast/print-model?closedThroughPeriodNo=6&purpose=Print",
                rollingPrint),
            7 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Post,
                "/api/v1/budgeting/versions",
                detail),
            8 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Put,
                "/api/v1/budgeting/versions/101/lines",
                detail),
            9 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Post,
                "/api/v1/budgeting/versions/101/approve",
                approvedDetail),
            10 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Post,
                "/api/v1/budgeting/versions/101/lock",
                lockedDetail),
            11 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Post,
                "/api/v1/budgeting/versions/101/revisions",
                revision),
            12 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Post,
                "/api/v1/budgeting/revisions/201/approve",
                approvedRevision),
            13 => CreateProblemResponse(
                HttpStatusCode.Conflict,
                """{"code":"BUDGET_WORKFLOW_APPROVAL_REQUIRED","correlationId":"corr-bud-1"}"""),
            14 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new BudgetingApiClient(http);

        client.SetAccessToken("  jwt-budget-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-budget-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-budget-token");

        var versions = await client.ListVersionsAsync(2026, "OPEX-2026", "Draft", token);
        Assert.Single(versions);
        Assert.Equal("OPEX-2026", versions[0].BudgetCode);

        var loadedDetail = await client.GetVersionDetailAsync(101, token);
        Assert.Equal(101, loadedDetail.Summary.Id);

        var loadedVariance = await client.GetVarianceReportAsync(
            101,
            fromPeriodNo: 1,
            toPeriodNo: 6,
            branchId: 7,
            includeUnbudgeted: true,
            cancellationToken: token);
        Assert.True(loadedVariance.IsReconciled);
        Assert.Equal(0.000m, loadedVariance.ReconciliationDifference);

        var loadedRolling = await client.GetRollingForecastReportAsync(
            101,
            closedThroughPeriodNo: 6,
            branchId: 7,
            cancellationToken: token);
        Assert.Equal(6, loadedRolling.ClosedThroughPeriodNo);
        Assert.Equal(
            loadedRolling.TotalActualToDate + loadedRolling.TotalRemainingForecast,
            loadedRolling.TotalFullYearForecast);

        var loadedVariancePrint = await client.GetVariancePrintModelAsync(
            101,
            fromPeriodNo: 1,
            toPeriodNo: 6,
            includeUnbudgeted: true,
            purpose: "Print",
            cancellationToken: token);
        Assert.Equal("Print", loadedVariancePrint.Purpose);

        var loadedRollingPrint = await client.GetRollingForecastPrintModelAsync(
            101,
            closedThroughPeriodNo: 6,
            purpose: "Print",
            cancellationToken: token);
        Assert.Equal("Print", loadedRollingPrint.Purpose);

        var created = await client.CreateVersionDraftAsync(
            new CreateBudgetVersionDraftRequest(
                Guid.NewGuid(),
                2026,
                "OPEX-2026",
                "Operating Budget 2026",
                "الموازنة التشغيلية 2026",
                "OriginalBudget"),
            token);
        Assert.Equal(101, created.Summary.Id);

        var replaced = await client.ReplaceVersionLinesAsync(
            101,
            new ReplaceBudgetVersionLinesRequest(Guid.NewGuid(), RowVersion),
            token);
        Assert.Equal(101, replaced.Summary.Id);

        var approved = await client.ApproveVersionAsync(
            101,
            new ApproveBudgetVersionRequest(Guid.NewGuid(), RowVersion, 901, "Approved by CFO"),
            token);
        Assert.Equal("Approved", approved.Summary.Status);

        var locked = await client.LockVersionAsync(
            101,
            new LockBudgetVersionRequest(Guid.NewGuid(), RowVersion, "Locked for FY2026"),
            token);
        Assert.Equal("Locked", locked.Summary.Status);

        var createdRevision = await client.CreateRevisionDraftAsync(
            101,
            new CreateBudgetRevisionDraftRequest(
                Guid.NewGuid(),
                "Supplementary",
                "Mid-year reallocation",
                [new BudgetRevisionLineInputContract(501, 1, 500.000m)]),
            token);
        Assert.Equal(201, createdRevision.Id);

        var approvedRev = await client.ApproveRevisionAsync(
            201,
            new ApproveBudgetRevisionRequest(Guid.NewGuid(), RowVersion, 902, "Approved revision"),
            token);
        Assert.Equal("Approved", approvedRev.Status);

        var conflict = await Assert.ThrowsAsync<BudgetingApiException>(
            () => client.ListVersionsAsync(2026, cancellationToken: token));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("BUDGET_WORKFLOW_APPROVAL_REQUIRED", conflict.ProblemCode);
        Assert.Equal("corr-bud-1", conflict.CorrelationId);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.ListVersionsAsync(2026, cancellationToken: token));
    }

    [Fact]
    public async Task BudgetingApiClientRecoversAmbiguousApproveViaDurableCommandOutcome()
    {
        var token = TestContext.Current.CancellationToken;
        var commandId = Guid.NewGuid();
        var approvedDetail = CreateVersionDetail(CreateVersionSummary(101, "OPEX-2026", 1, "Approved"));
        var outcome = new FinancialCommandOutcomeResponse(
            CommandId: commandId,
            CommandType: "ApproveBudgetVersion",
            Status: "Succeeded",
            TargetEntityType: "BudgetVersion",
            TargetEntityId: 101,
            Result: JsonSerializer.SerializeToElement(approvedDetail, WebJsonOptions),
            CompletedAtUtc: DateTime.UtcNow);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => throw new HttpRequestException("Simulated network interruption after commit."),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Get, $"/api/v1/commands/{commandId}", outcome),
            3 => throw new HttpRequestException("Simulated network interruption #2."),
            4 => throw new HttpRequestException("Recovery endpoint unreachable."),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new BudgetingApiClient(http);

        var recovered = await client.ApproveVersionAsync(
            101,
            new ApproveBudgetVersionRequest(commandId, RowVersion),
            token);
        Assert.Equal("Approved", recovered.Summary.Status);

        var unknownCommandId = Guid.NewGuid();
        var unknown = await Assert.ThrowsAsync<BudgetingOutcomeUnknownException>(() =>
            client.ApproveVersionAsync(
                101,
                new ApproveBudgetVersionRequest(unknownCommandId, RowVersion),
                token));
        Assert.Equal(unknownCommandId, unknown.CommandId);
    }

    [Fact]
    public async Task BudgetingWorkspaceViewModelExecutesEndToEndFlowAndSwitchesCulture()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var draftSummary = CreateVersionSummary(101, "OPEX-2026", 1, "Draft");
        var approvedSummary = CreateVersionSummary(101, "OPEX-2026", 1, "Approved");
        var lockedSummary = CreateVersionSummary(101, "OPEX-2026", 1, "Locked");

        var client = new RecordingBudgetingApiClient
        {
            Versions = [draftSummary],
            Detail = CreateVersionDetail(draftSummary),
            ApprovedDetail = CreateVersionDetail(approvedSummary),
            LockedDetail = CreateVersionDetail(lockedSummary),
            RevisionDraft = CreateRevisionResponse(201, 101, 1, "Draft", 500.000m),
            ApprovedRevision = CreateRevisionResponse(201, 101, 1, "Approved", 500.000m),
            VarianceReport = CreateVarianceReport(101),
            RollingForecastReport = CreateRollingForecastReport(101)
        };

        var localization = new LocalizationService("en-US");
        var viewModel = new BudgetingWorkspaceViewModel(client, localization)
        {
            FilterFiscalYearIdInput = "2026",
            DraftFiscalYearIdInput = "2026",
            DraftBudgetCodeInput = "OPEX-2026",
            DraftNameEnInput = "Operating Budget 2026",
            DraftNameArInput = "الموازنة التشغيلية 2026",
            DraftKindInput = "OriginalBudget",
            DraftWarningThresholdInput = "85.00",
            DraftExceededThresholdInput = "100.00",
            WorkflowApprovalRequestIdInput = "901",
            ActionReasonInput = "FY2026 approval"
        };

        // Load versions
        await viewModel.LoadVersionsCommand.ExecuteAsync(null);
        Assert.Single(viewModel.Versions);
        Assert.NotNull(viewModel.SelectedVersion);

        // Culture switch en-US <-> ar-JO updates localized StatusMessage
        var englishStatus = viewModel.StatusMessage;
        Assert.Contains("1", englishStatus, StringComparison.Ordinal);
        localization.SetCulture("ar-JO");
        var arabicStatus = viewModel.StatusMessage;
        Assert.NotEqual(englishStatus, arabicStatus);
        localization.SetCulture("en-US");
        Assert.Equal(englishStatus, viewModel.StatusMessage);

        // Create draft version
        await viewModel.CreateVersionDraftCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CreateDraftCalls);
        Assert.Equal("OPEX-2026 v1", viewModel.SelectedVersionCode);
        Assert.Single(viewModel.VersionLines);

        // Approve & Lock version
        await viewModel.ApproveVersionCommand.ExecuteAsync(null);
        Assert.Equal(1, client.ApproveVersionCalls);
        Assert.Equal("Approved", viewModel.SelectedVersionStatus);

        await viewModel.LockVersionCommand.ExecuteAsync(null);
        Assert.Equal(1, client.LockVersionCalls);
        Assert.Equal("Locked", viewModel.SelectedVersionStatus);

        // Create & Approve revision
        viewModel.RevisionKindInput = "Supplementary";
        viewModel.RevisionAccountIdInput = "501";
        viewModel.RevisionPeriodIdInput = "1";
        viewModel.RevisionDeltaAmountInput = "500.000";
        viewModel.RevisionReasonInput = "Additional budget allocation";
        await viewModel.CreateRevisionDraftCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CreateRevisionCalls);
        Assert.NotNull(viewModel.SelectedRevision);

        await viewModel.ApproveRevisionCommand.ExecuteAsync(null);
        Assert.Equal(1, client.ApproveRevisionCalls);

        // Load Variance Report (zero-difference reconciliation + threshold badges + favorability)
        viewModel.FromPeriodNoInput = "1";
        viewModel.ToPeriodNoInput = "6";
        viewModel.IncludeUnbudgeted = true;
        await viewModel.LoadVarianceReportCommand.ExecuteAsync(null);
        Assert.Equal(1, client.VarianceCalls);
        Assert.True(viewModel.VarianceIsReconciled);
        Assert.Equal(0.000m, viewModel.VarianceReconciliationDifference);
        Assert.Equal(1, viewModel.VarianceExceededCount);
        Assert.Equal(1, viewModel.VarianceWarningCount);
        Assert.Equal(1, viewModel.VarianceUnbudgetedCount);
        Assert.Equal(3, viewModel.VarianceLines.Count);

        // Load Rolling Forecast (actual-to-date + remaining = full-year)
        viewModel.ClosedThroughPeriodNoInput = "6";
        await viewModel.LoadRollingForecastCommand.ExecuteAsync(null);
        Assert.Equal(1, client.RollingForecastCalls);
        Assert.Equal(6, viewModel.ForecastClosedThroughPeriodNo);
        Assert.Equal(
            viewModel.ForecastTotalActualToDate + viewModel.ForecastTotalRemainingForecast,
            viewModel.ForecastTotalFullYearForecast);
        Assert.Equal(2, viewModel.RollingForecastLines.Count);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task BudgetingWorkspaceViewModelHandlesValidationGuardsAndErrors()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingBudgetingApiClient();
        var localization = new LocalizationService("en-US");
        var viewModel = new BudgetingWorkspaceViewModel(client, localization);

        // Invalid fiscal year filter
        viewModel.FilterFiscalYearIdInput = "-3";
        await viewModel.LoadVersionsCommand.ExecuteAsync(null);
        Assert.Equal(0, client.ListVersionsCalls);
        Assert.Contains("positive", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);

        // Missing draft fields
        viewModel.DraftFiscalYearIdInput = "2026";
        viewModel.DraftBudgetCodeInput = "  ";
        await viewModel.CreateVersionDraftCommand.ExecuteAsync(null);
        Assert.Equal(0, client.CreateDraftCalls);

        // Invalid thresholds (warning > exceeded)
        viewModel.DraftBudgetCodeInput = "OPEX-2026";
        viewModel.DraftNameEnInput = "Budget EN";
        viewModel.DraftNameArInput = "موازنة";
        viewModel.DraftWarningThresholdInput = "120";
        viewModel.DraftExceededThresholdInput = "100";
        await viewModel.CreateVersionDraftCommand.ExecuteAsync(null);
        Assert.Equal(0, client.CreateDraftCalls);

        // No version selected for variance
        await viewModel.LoadVarianceReportCommand.ExecuteAsync(null);
        Assert.Equal(0, client.VarianceCalls);

        // Invalid period range
        viewModel.SelectedVersion = CreateVersionSummary(101, "OPEX-2026", 1, "Approved");
        viewModel.FromPeriodNoInput = "8";
        viewModel.ToPeriodNoInput = "3";
        await viewModel.LoadVarianceReportCommand.ExecuteAsync(null);
        Assert.Equal(0, client.VarianceCalls);

        // API exception mapped to localized status
        viewModel.FromPeriodNoInput = "1";
        viewModel.ToPeriodNoInput = "6";
        client.NextException = new BudgetingApiException(
            HttpStatusCode.Conflict,
            "BUDGET_WORKFLOW_APPROVAL_REQUIRED",
            "corr-bud-2",
            "{}");
        await viewModel.LoadVarianceReportCommand.ExecuteAsync(null);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("BUDGET_WORKFLOW_APPROVAL_REQUIRED", viewModel.StatusMessage, StringComparison.Ordinal);

        // Ambiguous command outcome mapped to localized status
        var ambiguousId = Guid.NewGuid();
        client.NextException = new BudgetingOutcomeUnknownException(ambiguousId, "Ambiguous");
        await viewModel.ApproveVersionCommand.ExecuteAsync(null);
        Assert.Contains(ambiguousId.ToString(), viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public void MainWindowViewModelGatesBudgetingByBudgetingViewPermission()
    {
        using var http = new HttpClient(new ScriptedHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))))
        {
            BaseAddress = new Uri("https://ledgerflow.local")
        };
        var healthClient = new ServerHealthClient(http);
        var viewModel = new MainWindowViewModel(healthClient, new LocalizationService("en-US"));

        Assert.False(viewModel.CanViewBudgeting);

        viewModel.ApplyAuthenticatedUser(new AuthenticatedUserResponse(
            10,
            "clerk",
            "Clerk User",
            [PermissionKeys.JournalView]));
        Assert.False(viewModel.CanViewBudgeting);
        viewModel.NavigateCommand.Execute("Budgeting");
        Assert.Equal("Home", viewModel.SelectedDestination);

        viewModel.ApplyAuthenticatedUser(new AuthenticatedUserResponse(
            11,
            "planner",
            "Financial Planner",
            [PermissionKeys.BudgetingView]));
        Assert.True(viewModel.CanViewBudgeting);
        viewModel.NavigateCommand.Execute("Budgeting");
        Assert.Equal("Budgeting", viewModel.SelectedDestination);
    }

    private static BudgetVersionSummaryResponse CreateVersionSummary(
        long id,
        string code,
        int versionNumber,
        string status) =>
        new(
            Id: id,
            CompanyId: 1,
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            BudgetCode: code,
            NameEn: "Operating Budget 2026",
            NameAr: "الموازنة التشغيلية 2026",
            Kind: "OriginalBudget",
            VersionNumber: versionNumber,
            Status: status,
            WarningThresholdPercent: 85.00m,
            ExceededThresholdPercent: 100.00m,
            TotalPlannedAmount: 12000.000m,
            EffectiveTotalAmount: 12500.000m,
            ContentSha256: "sha256-budget-001",
            Notes: "Baseline FY2026 budget",
            WorkflowApprovalRequestId: 901,
            CommandId: Guid.NewGuid(),
            CreatedByUserId: 7,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ApprovedByUserId: status is "Approved" or "Locked" ? 8 : null,
            ApprovedAtUtc: status is "Approved" or "Locked" ? DateTimeOffset.UtcNow : null,
            LockedByUserId: status == "Locked" ? 9 : null,
            LockedAtUtc: status == "Locked" ? DateTimeOffset.UtcNow : null,
            SupersededAtUtc: null,
            RowVersion: RowVersion);

    private static BudgetVersionDetailResponse CreateVersionDetail(BudgetVersionSummaryResponse summary) =>
        new(
            Summary: summary,
            Lines:
            [
                new BudgetLineResponse(
                    Id: 1001,
                    BudgetVersionId: summary.Id,
                    AccountId: 501,
                    AccountCode: "5101",
                    AccountNameEn: "Salaries Expense",
                    AccountNameAr: "مصاريف الرواتب",
                    AccountClass: "Expense",
                    AccountingPeriodId: 1,
                    PeriodNo: 1,
                    PeriodName: "Jan 2026",
                    BranchId: 7,
                    DepartmentId: null,
                    CostCenterId: null,
                    ProjectId: null,
                    ProfitCenterId: null,
                    DimensionKey: "B:7|D:0|C:0|P:0|R:0",
                    PlannedAmount: 1000.000m,
                    ApprovedRevisionDelta: 500.000m,
                    EffectiveAmount: 1500.000m,
                    Notes: null)
            ],
            Revisions:
            [
                CreateRevisionResponse(201, summary.Id, 1, "Draft", 500.000m)
            ]);

    private static BudgetRevisionResponse CreateRevisionResponse(
        long id,
        long versionId,
        int revisionNo,
        string status,
        decimal netDelta) =>
        new(
            Id: id,
            CompanyId: 1,
            BudgetVersionId: versionId,
            RevisionNo: revisionNo,
            Kind: "Supplementary",
            Status: status,
            NetDeltaAmount: netDelta,
            Reason: "Mid-year reallocation",
            WorkflowApprovalRequestId: status == "Approved" ? 902 : null,
            CommandId: Guid.NewGuid(),
            CreatedByUserId: 7,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ApprovedByUserId: status == "Approved" ? 8 : null,
            ApprovedAtUtc: status == "Approved" ? DateTimeOffset.UtcNow : null,
            RowVersion: RowVersion,
            Lines:
            [
                new BudgetRevisionLineResponse(
                    Id: 301,
                    BudgetRevisionId: id,
                    AccountId: 501,
                    AccountCode: "5101",
                    AccountNameEn: "Salaries Expense",
                    AccountNameAr: "مصاريف الرواتب",
                    AccountingPeriodId: 1,
                    PeriodNo: 1,
                    PeriodName: "Jan 2026",
                    BranchId: null,
                    DepartmentId: null,
                    CostCenterId: null,
                    ProjectId: null,
                    ProfitCenterId: null,
                    DimensionKey: "B:0|D:0|C:0|P:0|R:0",
                    PreviousAmount: 1000.000m,
                    DeltaAmount: netDelta,
                    NewAmount: 1000.000m + netDelta)
            ]);

    private static BudgetVarianceReportResponse CreateVarianceReport(long versionId) =>
        new(
            CompanyId: 1,
            BudgetVersionId: versionId,
            BudgetCode: "OPEX-2026",
            BudgetNameEn: "Operating Budget 2026",
            BudgetNameAr: "الموازنة التشغيلية 2026",
            Kind: "OriginalBudget",
            VersionNumber: 1,
            Status: "Approved",
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            FromPeriodNo: 1,
            ToPeriodNo: 6,
            WarningThresholdPercent: 85.00m,
            ExceededThresholdPercent: 100.00m,
            BaseCurrencyCode: "JOD",
            BaseCurrencyScale: 3,
            Lines:
            [
                new BudgetVarianceLineResponse(
                    401, "4101", "Sales Revenue", "إيرادات المبيعات", "Revenue",
                    1, 1, null, null, null, null, null, "B:0|D:0|C:0|P:0|R:0",
                    10000.000m, 11500.000m, 1500.000m, 1500.000m, 115.00m,
                    "Favorable", "Warning", false, true),
                new BudgetVarianceLineResponse(
                    501, "5101", "Salaries Expense", "مصاريف الرواتب", "Expense",
                    1, 1, null, null, null, null, null, "B:0|D:0|C:0|P:0|R:0",
                    5000.000m, 5500.000m, 500.000m, -500.000m, 110.00m,
                    "Unfavorable", "Exceeded", false, true),
                new BudgetVarianceLineResponse(
                    599, "5999", "Misc Expense", "مصاريف متنوعة", "Expense",
                    1, 1, null, null, null, null, null, "B:0|D:0|C:0|P:0|R:0",
                    0.000m, 250.000m, 250.000m, -250.000m, null,
                    "Unfavorable", "Unbudgeted", true, true)
            ],
            TotalBudget: 15000.000m,
            TotalBudgetedActuals: 17000.000m,
            TotalUnbudgetedActuals: 250.000m,
            TotalGlActuals: 17250.000m,
            ReconciliationDifference: 0.000m,
            ExceededCount: 1,
            WarningCount: 1,
            UnbudgetedCount: 1,
            IsReconciled: true);

    private static RollingForecastReportResponse CreateRollingForecastReport(long versionId) =>
        new(
            CompanyId: 1,
            BudgetVersionId: versionId,
            BudgetCode: "OPEX-2026",
            BudgetNameEn: "Operating Budget 2026",
            BudgetNameAr: "الموازنة التشغيلية 2026",
            Kind: "OriginalBudget",
            VersionNumber: 1,
            Status: "Approved",
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            ClosedThroughPeriodNo: 6,
            BaseCurrencyCode: "JOD",
            BaseCurrencyScale: 3,
            Lines:
            [
                new RollingForecastLineResponse(
                    501, "5101", "Salaries Expense", "مصاريف الرواتب", "Expense",
                    1, 1, null, null, null, null, null, "B:0|D:0|C:0|P:0|R:0",
                    true, 5000.000m, 5500.000m, 5500.000m, 500.000m),
                new RollingForecastLineResponse(
                    501, "5101", "Salaries Expense", "مصاريف الرواتب", "Expense",
                    7, 7, null, null, null, null, null, "B:0|D:0|C:0|P:0|R:0",
                    false, 5000.000m, 0.000m, 5000.000m, 0.000m)
            ],
            TotalBudget: 10000.000m,
            TotalActualToDate: 5500.000m,
            TotalRemainingForecast: 5000.000m,
            TotalFullYearForecast: 10500.000m,
            TotalVarianceToBudget: 500.000m);

    private static BudgetVariancePrintModelResponse CreateVariancePrintModel(BudgetVarianceReportResponse report) =>
        new(CreatePrintContext("BudgetVariance"), "Print", report);

    private static RollingForecastPrintModelResponse CreateRollingForecastPrintModel(RollingForecastReportResponse report) =>
        new(CreatePrintContext("RollingForecast"), "Print", report);

    private static ReportPrintContextResponse CreatePrintContext(string reportType) =>
        new(
            CompanyId: 1,
            CompanyCode: "ACME",
            CompanyNameEn: "Acme Trading Co.",
            CompanyNameAr: "شركة أكمي للتجارة",
            BaseCurrencyCode: "JOD",
            CurrencyScale: 3,
            ReportType: reportType,
            GeneratedAtUtc: new DateTime(2026, 6, 30, 10, 0, 0, DateTimeKind.Utc),
            GeneratedByUserId: 7,
            TaxRegistrationNo: "TAX-12345",
            NationalOrCompanyNo: "NAT-67890",
            ReportHeaderEn: "Acme Trading Co. — Budgeting",
            ReportHeaderAr: "شركة أكمي للتجارة — الموازنات",
            ReportLogoAssetName: null);

    private static Task<HttpResponseMessage> AssertRequestAndJsonAsync<T>(
        HttpRequestMessage request,
        HttpMethod expectedMethod,
        string expectedPathAndQuery,
        T payload)
    {
        Assert.Equal(expectedMethod, request.Method);
        Assert.Equal(expectedPathAndQuery, request.RequestUri?.PathAndQuery);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(payload, options: WebJsonOptions)
        });
    }

    private static Task<HttpResponseMessage> CreateProblemResponse(HttpStatusCode statusCode, string body) =>
        Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/problem+json")
        });

    private sealed class ScriptedHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, Interlocked.Increment(ref _calls), cancellationToken);
    }

    private sealed class RecordingBudgetingApiClient : IBudgetingApiClient
    {
        public IReadOnlyList<BudgetVersionSummaryResponse> Versions { get; set; } = [];

        public BudgetVersionDetailResponse Detail { get; set; } =
            CreateVersionDetail(CreateVersionSummary(101, "OPEX-2026", 1, "Draft"));

        public BudgetVersionDetailResponse ApprovedDetail { get; set; } =
            CreateVersionDetail(CreateVersionSummary(101, "OPEX-2026", 1, "Approved"));

        public BudgetVersionDetailResponse LockedDetail { get; set; } =
            CreateVersionDetail(CreateVersionSummary(101, "OPEX-2026", 1, "Locked"));

        public BudgetRevisionResponse RevisionDraft { get; set; } =
            CreateRevisionResponse(201, 101, 1, "Draft", 500.000m);

        public BudgetRevisionResponse ApprovedRevision { get; set; } =
            CreateRevisionResponse(201, 101, 1, "Approved", 500.000m);

        public BudgetVarianceReportResponse VarianceReport { get; set; } = CreateVarianceReport(101);

        public RollingForecastReportResponse RollingForecastReport { get; set; } = CreateRollingForecastReport(101);

        public Exception? NextException { get; set; }

        public int ListVersionsCalls { get; private set; }

        public int CreateDraftCalls { get; private set; }

        public int ApproveVersionCalls { get; private set; }

        public int LockVersionCalls { get; private set; }

        public int CreateRevisionCalls { get; private set; }

        public int ApproveRevisionCalls { get; private set; }

        public int VarianceCalls { get; private set; }

        public int RollingForecastCalls { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public Task<IReadOnlyList<BudgetVersionSummaryResponse>> ListVersionsAsync(
            long? fiscalYearId = null,
            string? budgetCode = null,
            string? status = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            ListVersionsCalls++;
            return Task.FromResult(Versions);
        }

        public Task<BudgetVersionDetailResponse> GetVersionDetailAsync(
            long versionId,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(Detail);
        }

        public Task<BudgetVarianceReportResponse> GetVarianceReportAsync(
            long versionId,
            int? fromPeriodNo = null,
            int? toPeriodNo = null,
            long? accountId = null,
            long? branchId = null,
            long? departmentId = null,
            long? costCenterId = null,
            long? projectId = null,
            long? profitCenterId = null,
            bool? includeUnbudgeted = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            VarianceCalls++;
            return Task.FromResult(VarianceReport);
        }

        public Task<RollingForecastReportResponse> GetRollingForecastReportAsync(
            long versionId,
            int? closedThroughPeriodNo = null,
            long? accountId = null,
            long? branchId = null,
            long? departmentId = null,
            long? costCenterId = null,
            long? projectId = null,
            long? profitCenterId = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            RollingForecastCalls++;
            return Task.FromResult(RollingForecastReport);
        }

        public Task<BudgetVariancePrintModelResponse> GetVariancePrintModelAsync(
            long versionId,
            int? fromPeriodNo = null,
            int? toPeriodNo = null,
            long? accountId = null,
            long? branchId = null,
            long? departmentId = null,
            long? costCenterId = null,
            long? projectId = null,
            long? profitCenterId = null,
            bool? includeUnbudgeted = null,
            string? purpose = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(CreateVariancePrintModel(VarianceReport));
        }

        public Task<RollingForecastPrintModelResponse> GetRollingForecastPrintModelAsync(
            long versionId,
            int? closedThroughPeriodNo = null,
            long? accountId = null,
            long? branchId = null,
            long? departmentId = null,
            long? costCenterId = null,
            long? projectId = null,
            long? profitCenterId = null,
            string? purpose = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(CreateRollingForecastPrintModel(RollingForecastReport));
        }

        public Task<BudgetVersionDetailResponse> CreateVersionDraftAsync(
            CreateBudgetVersionDraftRequest request,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            CreateDraftCalls++;
            return Task.FromResult(Detail);
        }

        public Task<BudgetVersionDetailResponse> ReplaceVersionLinesAsync(
            long versionId,
            ReplaceBudgetVersionLinesRequest request,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(Detail);
        }

        public Task<BudgetVersionDetailResponse> ApproveVersionAsync(
            long versionId,
            ApproveBudgetVersionRequest request,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            ApproveVersionCalls++;
            return Task.FromResult(ApprovedDetail);
        }

        public Task<BudgetVersionDetailResponse> LockVersionAsync(
            long versionId,
            LockBudgetVersionRequest request,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            LockVersionCalls++;
            return Task.FromResult(LockedDetail);
        }

        public Task<BudgetRevisionResponse> CreateRevisionDraftAsync(
            long versionId,
            CreateBudgetRevisionDraftRequest request,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            CreateRevisionCalls++;
            return Task.FromResult(RevisionDraft);
        }

        public Task<BudgetRevisionResponse> ApproveRevisionAsync(
            long revisionId,
            ApproveBudgetRevisionRequest request,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            ApproveRevisionCalls++;
            return Task.FromResult(ApprovedRevision);
        }

        private void ThrowIfConfigured()
        {
            if (NextException is not null)
            {
                var ex = NextException;
                NextException = null;
                throw ex;
            }
        }
    }
}
