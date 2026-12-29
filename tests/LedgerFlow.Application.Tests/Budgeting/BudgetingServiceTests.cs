using LedgerFlow.Application.Budgeting;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Reporting;

namespace LedgerFlow.Application.Tests.Budgeting;

public sealed class BudgetingServiceTests
{
    private static readonly string SampleSha256 = new('a', 64);
    private static readonly byte[] SampleRowVersion = [0, 0, 0, 0, 0, 0, 0, 7];

    [Fact]
    public async Task PermissionsAreEnforcedForViewManageApproveAndLockOperations()
    {
        var store = new RecordingBudgetingStore();
        var service = new BudgetingService(store);
        var ct = TestContext.Current.CancellationToken;

        // Actor without Budgeting.View cannot call view/report methods.
        var noViewActor = Actor(
            PermissionKeys.BudgetingManage,
            PermissionKeys.BudgetingApprove,
            PermissionKeys.BudgetingLock);

        var listEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.ListVersionsAsync(noViewActor, null, null, null, ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, listEx.ErrorCode);

        var detailEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.GetVersionDetailAsync(noViewActor, 1, ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, detailEx.ErrorCode);

        var varianceEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.GetBudgetVarianceReportAsync(noViewActor, new BudgetVarianceQuery(1), ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, varianceEx.ErrorCode);

        var forecastEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.GetRollingForecastReportAsync(noViewActor, new RollingForecastQuery(1), ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, forecastEx.ErrorCode);

        // Actor without Budgeting.Manage cannot create/edit drafts or revisions.
        var noManageActor = Actor(
            PermissionKeys.BudgetingView,
            PermissionKeys.BudgetingApprove,
            PermissionKeys.BudgetingLock);

        var createEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.CreateVersionDraftAsync(
                noManageActor,
                new CreateBudgetVersionDraftCommand(
                    Guid.NewGuid(),
                    1,
                    "OP-2026",
                    "Operating Budget",
                    "الموازنة التشغيلية",
                    BudgetVersionKind.OriginalBudget),
                ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, createEx.ErrorCode);

        var replaceEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.ReplaceVersionDraftLinesAsync(
                noManageActor,
                new ReplaceBudgetVersionLinesCommand(Guid.NewGuid(), 1),
                ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, replaceEx.ErrorCode);

        var createRevEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.CreateRevisionDraftAsync(
                noManageActor,
                new CreateBudgetRevisionDraftCommand(
                    Guid.NewGuid(),
                    1,
                    BudgetRevisionKind.Supplementary,
                    "Need funds",
                    [new BudgetRevisionLineDraftInput(1, 1, null, 100.000m)]),
                ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, createRevEx.ErrorCode);

        // Actor without Budgeting.Approve cannot approve versions or revisions.
        var noApproveActor = Actor(
            PermissionKeys.BudgetingView,
            PermissionKeys.BudgetingManage,
            PermissionKeys.BudgetingLock);

        var approveVersionEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.ApproveVersionAsync(
                noApproveActor,
                new ApproveBudgetVersionCommand(Guid.NewGuid(), 1),
                ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, approveVersionEx.ErrorCode);

        var approveRevEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.ApproveRevisionAsync(
                noApproveActor,
                new ApproveBudgetRevisionCommand(Guid.NewGuid(), 1),
                ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, approveRevEx.ErrorCode);

        // Actor without Budgeting.Lock cannot lock versions.
        var noLockActor = Actor(
            PermissionKeys.BudgetingView,
            PermissionKeys.BudgetingManage,
            PermissionKeys.BudgetingApprove);

        var lockEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            service.LockVersionAsync(
                noLockActor,
                new LockBudgetVersionCommand(Guid.NewGuid(), 1),
                ct));
        Assert.Equal(BudgetingService.PermissionDeniedErrorCode, lockEx.ErrorCode);
    }

    [Fact]
    public async Task ApproveVersionEnforcesWorkflowApprovalGateWhenPolicyIsActive()
    {
        var wfContext = new BudgetVersionApprovalWorkflowContext(
            BudgetVersionId: 42,
            BudgetCode: "OP-2026",
            VersionNumber: 1,
            Kind: BudgetVersionKind.OriginalBudget,
            Status: BudgetVersionStatus.Draft,
            ContentSha256: SampleSha256,
            RowVersion: SampleRowVersion);
        var binding = BudgetingService.BuildVersionApprovalWorkflowBinding(wfContext);
        var policyDef = ActivePolicyDefinition(
            BudgetingService.VersionApproveWorkflowPolicyKey,
            BudgetingService.VersionApproveWorkflowSubjectType);
        var approver = Actor(PermissionKeys.BudgetingApprove);
        var ct = TestContext.Current.CancellationToken;

        // 1. Missing workflow -> blocked.
        var missingService = new BudgetingService(
            new RecordingBudgetingStore { VersionWorkflowContext = wfContext },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, null)));
        var missingEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            missingService.ApproveVersionAsync(
                approver,
                new ApproveBudgetVersionCommand(Guid.NewGuid(), 42),
                ct));
        Assert.Equal(BudgetingService.WorkflowApprovalRequiredErrorCode, missingEx.ErrorCode);

        // 2. Pending (Submitted) workflow -> blocked.
        var pendingWorkflow = new WorkflowSnapshot(
            Id: 901,
            CompanyId: 1,
            PolicyKey: BudgetingService.VersionApproveWorkflowPolicyKey,
            SubjectType: BudgetingService.VersionApproveWorkflowSubjectType,
            SubjectId: 42,
            State: WorkflowState.Submitted,
            Amount: 12000.000m,
            MakerUserId: 100,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: SampleRowVersion);
        var pendingService = new BudgetingService(
            new RecordingBudgetingStore { VersionWorkflowContext = wfContext },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, pendingWorkflow)));
        var pendingEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            pendingService.ApproveVersionAsync(
                approver,
                new ApproveBudgetVersionCommand(Guid.NewGuid(), 42),
                ct));
        Assert.Equal(BudgetingService.WorkflowApprovalRequiredErrorCode, pendingEx.ErrorCode);

        // 3. Stale workflow (mismatched ContentSha256 PayloadHash) -> blocked.
        var staleWorkflow = pendingWorkflow with
        {
            Id = 902,
            State = WorkflowState.Approved,
            PayloadHash = new string('f', 64)
        };
        var staleService = new BudgetingService(
            new RecordingBudgetingStore { VersionWorkflowContext = wfContext },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, staleWorkflow)));
        var staleEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            staleService.ApproveVersionAsync(
                approver,
                new ApproveBudgetVersionCommand(Guid.NewGuid(), 42),
                ct));
        Assert.Equal(BudgetingService.WorkflowApprovalRequiredErrorCode, staleEx.ErrorCode);

        // 4. Approved workflow with matching binding -> succeeds and passes workflow ID & expected SHA-256.
        var approvedWorkflow = pendingWorkflow with
        {
            Id = 903,
            State = WorkflowState.Approved,
            Steps =
            [
                new WorkflowStepSnapshot(
                    1,
                    PermissionKeys.WorkflowApproveSupervisor,
                    WorkflowDecisionKind.Approve,
                    200,
                    null,
                    DateTime.UtcNow,
                    "Approved")
            ]
        };
        var store = new RecordingBudgetingStore { VersionWorkflowContext = wfContext };
        var service = new BudgetingService(
            store,
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, approvedWorkflow)));

        var approved = await service.ApproveVersionAsync(
            approver,
            new ApproveBudgetVersionCommand(Guid.NewGuid(), 42),
            ct);

        Assert.Equal(BudgetVersionStatus.Approved, approved.Summary.Status);
        Assert.Equal(903, store.LastApprovedVersionWorkflowRequestId);
        Assert.Equal(SampleSha256, store.LastApprovedVersionExpectedSha256);
    }

    [Fact]
    public async Task ApproveRevisionEnforcesWorkflowApprovalGateWhenPolicyIsActive()
    {
        var wfContext = new BudgetRevisionApprovalWorkflowContext(
            BudgetRevisionId: 77,
            BudgetVersionId: 42,
            RevisionNo: 1,
            Kind: BudgetRevisionKind.Supplementary,
            Status: BudgetRevisionStatus.Draft,
            NetDeltaAmount: 1000.000m,
            RowVersion: SampleRowVersion);
        var binding = BudgetingService.BuildRevisionApprovalWorkflowBinding(wfContext);
        var policyDef = ActivePolicyDefinition(
            BudgetingService.RevisionApproveWorkflowPolicyKey,
            BudgetingService.RevisionApproveWorkflowSubjectType);
        var approver = Actor(PermissionKeys.BudgetingApprove);
        var ct = TestContext.Current.CancellationToken;

        // 1. Missing workflow -> blocked.
        var missingService = new BudgetingService(
            new RecordingBudgetingStore { RevisionWorkflowContext = wfContext },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, null)));
        var missingEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            missingService.ApproveRevisionAsync(
                approver,
                new ApproveBudgetRevisionCommand(Guid.NewGuid(), 77),
                ct));
        Assert.Equal(BudgetingService.WorkflowApprovalRequiredErrorCode, missingEx.ErrorCode);

        // 2. Pending workflow -> blocked.
        var pendingWorkflow = new WorkflowSnapshot(
            Id: 911,
            CompanyId: 1,
            PolicyKey: BudgetingService.RevisionApproveWorkflowPolicyKey,
            SubjectType: BudgetingService.RevisionApproveWorkflowSubjectType,
            SubjectId: 77,
            State: WorkflowState.Submitted,
            Amount: 1000.000m,
            MakerUserId: 100,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: SampleRowVersion);
        var pendingService = new BudgetingService(
            new RecordingBudgetingStore { RevisionWorkflowContext = wfContext },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, pendingWorkflow)));
        var pendingEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            pendingService.ApproveRevisionAsync(
                approver,
                new ApproveBudgetRevisionCommand(Guid.NewGuid(), 77),
                ct));
        Assert.Equal(BudgetingService.WorkflowApprovalRequiredErrorCode, pendingEx.ErrorCode);

        // 3. Stale workflow -> blocked.
        var staleWorkflow = pendingWorkflow with
        {
            Id = 912,
            State = WorkflowState.Approved,
            PayloadHash = new string('e', 64)
        };
        var staleService = new BudgetingService(
            new RecordingBudgetingStore { RevisionWorkflowContext = wfContext },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, staleWorkflow)));
        var staleEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
            staleService.ApproveRevisionAsync(
                approver,
                new ApproveBudgetRevisionCommand(Guid.NewGuid(), 77),
                ct));
        Assert.Equal(BudgetingService.WorkflowApprovalRequiredErrorCode, staleEx.ErrorCode);

        // 4. Approved workflow -> succeeds and passes workflow ID to store.
        var approvedWorkflow = pendingWorkflow with
        {
            Id = 913,
            State = WorkflowState.Approved,
            Steps =
            [
                new WorkflowStepSnapshot(
                    1,
                    PermissionKeys.WorkflowApproveSupervisor,
                    WorkflowDecisionKind.Approve,
                    200,
                    null,
                    DateTime.UtcNow,
                    "Approved revision")
            ]
        };
        var store = new RecordingBudgetingStore { RevisionWorkflowContext = wfContext };
        var service = new BudgetingService(
            store,
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, approvedWorkflow)));

        var approved = await service.ApproveRevisionAsync(
            approver,
            new ApproveBudgetRevisionCommand(Guid.NewGuid(), 77),
            ct);

        Assert.Equal(BudgetRevisionStatus.Approved, approved.Status);
        Assert.Equal(913, store.LastApprovedRevisionWorkflowRequestId);
    }

    [Fact]
    public async Task PrintModelServiceEnforcesIndependentPrintAndExportPermissions()
    {
        var store = new RecordingBudgetingStore();
        var budgetingService = new BudgetingService(store);
        var companySettingsService = new CompanySettingsService(new StubCompanySettingsStore());
        var printService = new BudgetingPrintModelService(
            companySettingsService,
            budgetingService,
            TimeProvider.System);
        var varianceQuery = new BudgetVarianceQuery(BudgetVersionId: 1);
        var forecastQuery = new RollingForecastQuery(BudgetVersionId: 1);
        var ct = TestContext.Current.CancellationToken;

        var printActor = new ReportPrintActor(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>([PermissionKeys.BudgetingView, PermissionKeys.ReportsPrint], StringComparer.Ordinal));
        var exportActor = new ReportPrintActor(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>([PermissionKeys.BudgetingView, PermissionKeys.ReportsExport], StringComparer.Ordinal));
        var viewOnlyActor = new ReportPrintActor(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>([PermissionKeys.BudgetingView], StringComparer.Ordinal));
        var printWithoutViewActor = new ReportPrintActor(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>([PermissionKeys.ReportsPrint], StringComparer.Ordinal));

        // Print actor can print, but CANNOT export.
        var variancePrint = await printService.BudgetVarianceAsync(printActor, varianceQuery, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Success, variancePrint.Status);
        Assert.NotNull(variancePrint.Value);
        Assert.Equal(ReportPrintModelTypes.BudgetVarianceReport, variancePrint.Value.Context.ReportType);

        var variancePrintExportDenied = await printService.BudgetVarianceAsync(printActor, varianceQuery, ct, ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Forbidden, variancePrintExportDenied.Status);

        var forecastPrint = await printService.RollingForecastAsync(printActor, forecastQuery, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Success, forecastPrint.Status);
        Assert.NotNull(forecastPrint.Value);
        Assert.Equal(ReportPrintModelTypes.RollingForecastReport, forecastPrint.Value.Context.ReportType);

        var forecastPrintExportDenied = await printService.RollingForecastAsync(printActor, forecastQuery, ct, ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Forbidden, forecastPrintExportDenied.Status);

        // Export actor can export, but CANNOT print.
        var varianceExport = await printService.BudgetVarianceAsync(exportActor, varianceQuery, ct, ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Success, varianceExport.Status);
        Assert.NotNull(varianceExport.Value);

        var varianceExportPrintDenied = await printService.BudgetVarianceAsync(exportActor, varianceQuery, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Forbidden, varianceExportPrintDenied.Status);

        var forecastExport = await printService.RollingForecastAsync(exportActor, forecastQuery, ct, ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Success, forecastExport.Status);
        Assert.NotNull(forecastExport.Value);

        var forecastExportPrintDenied = await printService.RollingForecastAsync(exportActor, forecastQuery, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Forbidden, forecastExportPrintDenied.Status);

        // View-only actor cannot print or export; print-without-view actor is rejected by BudgetingService.
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.BudgetVarianceAsync(viewOnlyActor, varianceQuery, ct, ReportOutputPurpose.Print)).Status);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.BudgetVarianceAsync(viewOnlyActor, varianceQuery, ct, ReportOutputPurpose.Export)).Status);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.RollingForecastAsync(viewOnlyActor, forecastQuery, ct, ReportOutputPurpose.Print)).Status);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.RollingForecastAsync(viewOnlyActor, forecastQuery, ct, ReportOutputPurpose.Export)).Status);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.BudgetVarianceAsync(printWithoutViewActor, varianceQuery, ct, ReportOutputPurpose.Print)).Status);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.RollingForecastAsync(printWithoutViewActor, forecastQuery, ct, ReportOutputPurpose.Print)).Status);
    }

    private static BudgetingActor Actor(params string[] permissions) =>
        new(
            UserId: 10,
            CompanyId: 1,
            Permissions: new HashSet<string>(permissions, StringComparer.Ordinal),
            ClientMachine: "unit-test-host");

    private static WorkflowPolicyDefinition ActivePolicyDefinition(string policyKey, string subjectType) =>
        new(
            policyKey,
            subjectType,
            RequireMakerCheckerSeparation: true,
            [
                new WorkflowThresholdRoute(
                    0m,
                    null,
                    [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])
            ]);

    private sealed class RecordingBudgetingStore : IBudgetingStore
    {
        public BudgetVersionApprovalWorkflowContext? VersionWorkflowContext { get; init; }
        public BudgetRevisionApprovalWorkflowContext? RevisionWorkflowContext { get; init; }
        public long? LastApprovedVersionWorkflowRequestId { get; private set; }
        public string? LastApprovedVersionExpectedSha256 { get; private set; }
        public long? LastApprovedRevisionWorkflowRequestId { get; private set; }

        public Task<IReadOnlyList<BudgetVersionSummaryDto>> ListVersionsAsync(
            long companyId,
            long? fiscalYearId,
            string? budgetCode,
            BudgetVersionStatus? status,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BudgetVersionSummaryDto>>([]);

        public Task<BudgetVersionDetailDto?> GetVersionDetailAsync(
            long companyId,
            long budgetVersionId,
            CancellationToken cancellationToken) =>
            Task.FromResult<BudgetVersionDetailDto?>(null);

        public Task<BudgetVersionApprovalWorkflowContext?> GetVersionApprovalWorkflowContextAsync(
            long companyId,
            long budgetVersionId,
            CancellationToken cancellationToken) =>
            Task.FromResult(VersionWorkflowContext);

        public Task<BudgetRevisionApprovalWorkflowContext?> GetRevisionApprovalWorkflowContextAsync(
            long companyId,
            long budgetRevisionId,
            CancellationToken cancellationToken) =>
            Task.FromResult(RevisionWorkflowContext);

        public Task<BudgetVersionDetailDto> CreateVersionDraftAsync(
            long companyId,
            CreateBudgetVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            Task.FromResult(SampleVersionDetail(companyId, 1, BudgetVersionStatus.Draft, null));

        public Task<BudgetVersionDetailDto> ReplaceVersionDraftLinesAsync(
            long companyId,
            ReplaceBudgetVersionLinesCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            Task.FromResult(SampleVersionDetail(companyId, command.BudgetVersionId, BudgetVersionStatus.Draft, null));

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
            LastApprovedVersionWorkflowRequestId = resolvedWorkflowRequestId;
            LastApprovedVersionExpectedSha256 = expectedContentSha256;
            return Task.FromResult(SampleVersionDetail(companyId, command.BudgetVersionId, BudgetVersionStatus.Approved, resolvedWorkflowRequestId));
        }

        public Task<BudgetVersionDetailDto> LockVersionAsync(
            long companyId,
            LockBudgetVersionCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            Task.FromResult(SampleVersionDetail(companyId, command.BudgetVersionId, BudgetVersionStatus.Locked, null));

        public Task<BudgetRevisionDto> CreateRevisionDraftAsync(
            long companyId,
            CreateBudgetRevisionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            Task.FromResult(SampleRevision(companyId, 1, command.BudgetVersionId, BudgetRevisionStatus.Draft, null));

        public Task<BudgetRevisionDto> ApproveRevisionAsync(
            long companyId,
            ApproveBudgetRevisionCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            LastApprovedRevisionWorkflowRequestId = resolvedWorkflowRequestId;
            return Task.FromResult(SampleRevision(companyId, command.BudgetRevisionId, 42, BudgetRevisionStatus.Approved, resolvedWorkflowRequestId));
        }

        public Task<BudgetVarianceReportDto> GetBudgetVarianceReportAsync(
            long companyId,
            BudgetVarianceQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BudgetVarianceReportDto(
                CompanyId: companyId,
                BudgetVersionId: query.BudgetVersionId,
                BudgetCode: "OP-2026",
                BudgetNameEn: "FY2026 Operating Budget",
                BudgetNameAr: "الموازنة التشغيلية 2026",
                Kind: BudgetVersionKind.OriginalBudget,
                VersionNumber: 1,
                Status: BudgetVersionStatus.Approved,
                FiscalYearId: 1,
                FiscalYearCode: "FY2026",
                FromPeriodNo: 1,
                ToPeriodNo: 12,
                WarningThresholdPercent: 85.00m,
                ExceededThresholdPercent: 100.00m,
                BaseCurrencyCode: "JOD",
                BaseCurrencyScale: 3,
                Lines: [],
                TotalBudget: 12000.000m,
                TotalBudgetedActuals: 0.000m,
                TotalUnbudgetedActuals: 0.000m,
                TotalGlActuals: 0.000m,
                ReconciliationDifference: 0.000m,
                ExceededCount: 0,
                WarningCount: 0,
                UnbudgetedCount: 0,
                IsReconciled: true));

        public Task<RollingForecastReportDto> GetRollingForecastReportAsync(
            long companyId,
            RollingForecastQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(new RollingForecastReportDto(
                CompanyId: companyId,
                BudgetVersionId: query.BudgetVersionId,
                BudgetCode: "OP-2026",
                BudgetNameEn: "FY2026 Operating Budget",
                BudgetNameAr: "الموازنة التشغيلية 2026",
                Kind: BudgetVersionKind.OriginalBudget,
                VersionNumber: 1,
                Status: BudgetVersionStatus.Approved,
                FiscalYearId: 1,
                FiscalYearCode: "FY2026",
                ClosedThroughPeriodNo: 1,
                BaseCurrencyCode: "JOD",
                BaseCurrencyScale: 3,
                Lines: [],
                TotalBudget: 12000.000m,
                TotalActualToDate: 1000.000m,
                TotalRemainingForecast: 11000.000m,
                TotalFullYearForecast: 12000.000m,
                TotalVarianceToBudget: 0.000m));

        private static BudgetVersionDetailDto SampleVersionDetail(
            long companyId,
            long id,
            BudgetVersionStatus status,
            long? workflowRequestId) =>
            new(
                Summary: new BudgetVersionSummaryDto(
                    Id: id,
                    CompanyId: companyId,
                    FiscalYearId: 1,
                    FiscalYearCode: "FY2026",
                    BudgetCode: "OP-2026",
                    NameEn: "FY2026 Operating Budget",
                    NameAr: "الموازنة التشغيلية 2026",
                    Kind: BudgetVersionKind.OriginalBudget,
                    VersionNumber: 1,
                    Status: status,
                    WarningThresholdPercent: 85.00m,
                    ExceededThresholdPercent: 100.00m,
                    TotalPlannedAmount: 12000.000m,
                    EffectiveTotalAmount: 12000.000m,
                    ContentSha256: SampleSha256,
                    Notes: null,
                    WorkflowApprovalRequestId: workflowRequestId,
                    CommandId: Guid.NewGuid(),
                    CreatedByUserId: 10,
                    CreatedAtUtc: DateTimeOffset.UtcNow,
                    ApprovedByUserId: status >= BudgetVersionStatus.Approved ? 10 : null,
                    ApprovedAtUtc: status >= BudgetVersionStatus.Approved ? DateTimeOffset.UtcNow : null,
                    LockedByUserId: status == BudgetVersionStatus.Locked ? 10 : null,
                    LockedAtUtc: status == BudgetVersionStatus.Locked ? DateTimeOffset.UtcNow : null,
                    SupersededAtUtc: null,
                    RowVersion: Convert.ToBase64String(SampleRowVersion)),
                Lines: [],
                Revisions: []);

        private static BudgetRevisionDto SampleRevision(
            long companyId,
            long id,
            long budgetVersionId,
            BudgetRevisionStatus status,
            long? workflowRequestId) =>
            new(
                Id: id,
                CompanyId: companyId,
                BudgetVersionId: budgetVersionId,
                RevisionNo: 1,
                Kind: BudgetRevisionKind.Supplementary,
                Status: status,
                NetDeltaAmount: 1000.000m,
                Reason: "Supplement",
                WorkflowApprovalRequestId: workflowRequestId,
                CommandId: Guid.NewGuid(),
                CreatedByUserId: 10,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                ApprovedByUserId: status == BudgetRevisionStatus.Approved ? 10 : null,
                ApprovedAtUtc: status == BudgetRevisionStatus.Approved ? DateTimeOffset.UtcNow : null,
                RowVersion: Convert.ToBase64String(SampleRowVersion),
                Lines: []);
    }

    private sealed class StubCompanySettingsStore : ICompanySettingsStore
    {
        public Task<CompanyProfileSnapshot?> GetCompanyAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<CompanyProfileSnapshot?>(new CompanyProfileSnapshot(
                Id: companyId,
                Code: "BG-CO",
                NameEn: "Budgeting Test Company",
                NameAr: "شركة اختبار الموازنة",
                TaxRegistrationNo: "123456789",
                NationalOrCompanyNo: "987654321",
                BaseCurrencyCode: "JOD",
                CurrencyScale: 3,
                IsActive: true,
                RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]));

        public Task<CompanySettingsSnapshot?> GetSettingsAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<CompanySettingsSnapshot?>(null);

        public Task<CompanySettingsStoreUpdateResult> UpdateSettingsAsync(
            long companyId,
            long actorUserId,
            Guid correlationId,
            DateTime occurredAtUtc,
            CompanySettingsMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubWorkflowStore(
        WorkflowPolicyDefinition? policyDefinition,
        WorkflowSnapshot? latestWorkflow) : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(policyDefinition);

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);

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
}
