using LedgerFlow.Application.Closing;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests.Closing;

public sealed class PeriodCloseServiceTests
{
    [Fact]
    public async Task ReadOperationsRequireClosingViewPermission()
    {
        var store = new RecordingPeriodCloseStore();
        var service = new PeriodCloseService(store);
        var unauthorized = Actor(PermissionKeys.ClosingManage, PermissionKeys.ClosingReopen, PermissionKeys.ClosingYearEnd);
        var ct = TestContext.Current.CancellationToken;

        var evalEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.EvaluateChecklistAsync(unauthorized, new EvaluatePeriodCloseChecklistQuery(1), ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, evalEx.ErrorCode);

        var wsEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.GetWorkspaceSummaryAsync(unauthorized, 1, ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, wsEx.ErrorCode);

        var listRunsEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.ListPeriodCloseRunsAsync(unauthorized, 1, null, ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, listRunsEx.ErrorCode);

        var getRunEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.GetPeriodCloseRunAsync(unauthorized, 1, ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, getRunEx.ErrorCode);

        var listYeEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.ListYearEndCloseRunsAsync(unauthorized, 1, ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, listYeEx.ErrorCode);

        var snapEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.GetOpeningBalanceSnapshotAsync(unauthorized, 1, ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, snapEx.ErrorCode);

        var evidenceEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.ListAuditEvidenceAsync(unauthorized, 1, null, ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, evidenceEx.ErrorCode);
    }

    [Fact]
    public async Task CloseReopenAndYearEndOperationsEnforceDedicatedPermissions()
    {
        var store = new RecordingPeriodCloseStore();
        var service = new PeriodCloseService(store);
        var viewOnly = Actor(PermissionKeys.ClosingView);
        var manageOnly = Actor(PermissionKeys.ClosingView, PermissionKeys.ClosingManage);
        var ct = TestContext.Current.CancellationToken;

        var softEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.SoftClosePeriodAsync(viewOnly, new SoftClosePeriodCommand(1, Guid.NewGuid()), ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, softEx.ErrorCode);

        var hardEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.HardClosePeriodAsync(viewOnly, new HardClosePeriodCommand(1, Guid.NewGuid()), ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, hardEx.ErrorCode);

        var reopenEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.ReopenPeriodAsync(manageOnly, new ReopenPeriodCommand(1, Guid.NewGuid(), "Audit adjustment required"), ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, reopenEx.ErrorCode);

        var yeEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.ExecuteYearEndCloseAsync(manageOnly, new ExecuteYearEndCloseCommand(1, 10, Guid.NewGuid()), ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, yeEx.ErrorCode);

        var revYeEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.ReverseYearEndCloseAsync(manageOnly, new ReverseYearEndCloseCommand(1, Guid.NewGuid(), "Audit adjustment"), ct));
        Assert.Equal(PeriodCloseService.PermissionDeniedErrorCode, revYeEx.ErrorCode);
    }

    [Fact]
    public async Task ReopenLockedPeriodPassesApprovedWorkflowFromApprovalGate()
    {
        var rowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 42 };
        var reopenContext = new PeriodReopenContext(
            FiscalYearId: 10,
            AccountingPeriodId: 25,
            PeriodNumber: 2,
            Status: AccountingPeriodStatus.Locked,
            RowVersion: rowVersion);

        var binding = PeriodCloseService.BuildReopenWorkflowBinding(reopenContext);
        var approvedWorkflow = new WorkflowSnapshot(
            Id: 777,
            CompanyId: 1,
            PolicyKey: PeriodCloseService.PeriodReopenWorkflowPolicyKey,
            SubjectType: PeriodCloseService.PeriodReopenWorkflowSubjectType,
            SubjectId: 25,
            State: WorkflowState.Approved,
            Amount: 0m,
            MakerUserId: 100,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps:
            [
                new WorkflowStepSnapshot(
                    1,
                    PermissionKeys.WorkflowApproveSupervisor,
                    WorkflowDecisionKind.Approve,
                    200,
                    null,
                    DateTime.UtcNow,
                    "Approved")
            ],
            RowVersion: rowVersion);

        var store = new RecordingPeriodCloseStore { ReopenContext = reopenContext };
        var workflowStore = new StubWorkflowStore(approvedWorkflow);
        var service = new PeriodCloseService(store, new WorkflowApprovalGate(workflowStore));

        var result = await service.ReopenPeriodAsync(
            Actor(PermissionKeys.ClosingReopen),
            new ReopenPeriodCommand(25, Guid.NewGuid(), "Approved audit adjustment"),
            TestContext.Current.CancellationToken);

        Assert.Equal(PeriodCloseRunStatus.Reopened, result.Status);
        Assert.True(store.LastHasApprovedReopenWorkflow);
        Assert.Equal(777, store.LastResolvedWorkflowRequestId);
    }

    [Fact]
    public async Task ReopenLockedPeriodRejectsWhenWorkflowIsMissingPendingOrStale()
    {
        var rowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 42 };
        var reopenContext = new PeriodReopenContext(
            FiscalYearId: 10,
            AccountingPeriodId: 25,
            PeriodNumber: 2,
            Status: AccountingPeriodStatus.Locked,
            RowVersion: rowVersion);
        var binding = PeriodCloseService.BuildReopenWorkflowBinding(reopenContext);
        var ct = TestContext.Current.CancellationToken;

        // Missing workflow
        var missingStore = new RecordingPeriodCloseStore { ReopenContext = reopenContext, EnforceReopenRules = true };
        var missingService = new PeriodCloseService(missingStore, new WorkflowApprovalGate(new StubWorkflowStore(null)));
        var missingEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            missingService.ReopenPeriodAsync(
                Actor(PermissionKeys.ClosingReopen),
                new ReopenPeriodCommand(25, Guid.NewGuid(), "Approved audit adjustment"),
                ct));
        Assert.Equal(PeriodCloseRules.ReopenApprovalRequiredErrorCode, missingEx.ErrorCode);
        Assert.False(missingStore.LastHasApprovedReopenWorkflow);

        // Pending (Submitted) workflow
        var pendingWorkflow = new WorkflowSnapshot(
            Id: 778,
            CompanyId: 1,
            PolicyKey: PeriodCloseService.PeriodReopenWorkflowPolicyKey,
            SubjectType: PeriodCloseService.PeriodReopenWorkflowSubjectType,
            SubjectId: 25,
            State: WorkflowState.Submitted,
            Amount: 0m,
            MakerUserId: 100,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: rowVersion);
        var pendingStore = new RecordingPeriodCloseStore { ReopenContext = reopenContext, EnforceReopenRules = true };
        var pendingService = new PeriodCloseService(pendingStore, new WorkflowApprovalGate(new StubWorkflowStore(pendingWorkflow)));
        var pendingEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            pendingService.ReopenPeriodAsync(
                Actor(PermissionKeys.ClosingReopen),
                new ReopenPeriodCommand(25, Guid.NewGuid(), "Approved audit adjustment"),
                ct));
        Assert.Equal(PeriodCloseRules.ReopenApprovalRequiredErrorCode, pendingEx.ErrorCode);
        Assert.False(pendingStore.LastHasApprovedReopenWorkflow);

        // Stale workflow (different PayloadHash)
        var staleWorkflow = pendingWorkflow with
        {
            Id = 779,
            State = WorkflowState.Approved,
            PayloadHash = new string('0', 64)
        };
        var staleStore = new RecordingPeriodCloseStore { ReopenContext = reopenContext, EnforceReopenRules = true };
        var staleService = new PeriodCloseService(staleStore, new WorkflowApprovalGate(new StubWorkflowStore(staleWorkflow)));
        var staleEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            staleService.ReopenPeriodAsync(
                Actor(PermissionKeys.ClosingReopen),
                new ReopenPeriodCommand(25, Guid.NewGuid(), "Approved audit adjustment"),
                ct));
        Assert.Equal(PeriodCloseRules.ReopenApprovalRequiredErrorCode, staleEx.ErrorCode);
        Assert.False(staleStore.LastHasApprovedReopenWorkflow);
    }

    [Fact]
    public async Task ReopenSoftClosedPeriodDoesNotRequireWorkflowApproval()
    {
        var rowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 7 };
        var reopenContext = new PeriodReopenContext(
            FiscalYearId: 10,
            AccountingPeriodId: 25,
            PeriodNumber: 1,
            Status: AccountingPeriodStatus.SoftClosed,
            RowVersion: rowVersion);

        var store = new RecordingPeriodCloseStore { ReopenContext = reopenContext, EnforceReopenRules = true };
        var service = new PeriodCloseService(store, new WorkflowApprovalGate(new StubWorkflowStore(null)));

        var result = await service.ReopenPeriodAsync(
            Actor(PermissionKeys.ClosingReopen),
            new ReopenPeriodCommand(25, Guid.NewGuid(), "Reopen soft close"),
            TestContext.Current.CancellationToken);

        Assert.Equal(PeriodCloseRunStatus.Reopened, result.Status);
        Assert.False(store.LastHasApprovedReopenWorkflow);
    }

    [Fact]
    public async Task CommandsRejectEmptyCommandIdAndInvalidArguments()
    {
        var store = new RecordingPeriodCloseStore();
        var service = new PeriodCloseService(store);
        var allPerms = Actor(
            PermissionKeys.ClosingView,
            PermissionKeys.ClosingManage,
            PermissionKeys.ClosingReopen,
            PermissionKeys.ClosingYearEnd);
        var ct = TestContext.Current.CancellationToken;

        var emptyCmdEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.HardClosePeriodAsync(allPerms, new HardClosePeriodCommand(1, Guid.Empty), ct));
        Assert.Equal(PeriodCloseService.InvalidCommandErrorCode, emptyCmdEx.ErrorCode);

        var blankReasonEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.ReverseYearEndCloseAsync(allPerms, new ReverseYearEndCloseCommand(1, Guid.NewGuid(), "   "), ct));
        Assert.Equal(PeriodCloseService.InvalidCommandErrorCode, blankReasonEx.ErrorCode);

        var missingOwnerEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
            service.ListAuditEvidenceAsync(allPerms, null, null, ct));
        Assert.Equal(PeriodCloseService.InvalidCommandErrorCode, missingOwnerEx.ErrorCode);
    }

    private static PeriodCloseActor Actor(params string[] permissions) =>
        new(
            UserId: 10,
            CompanyId: 1,
            Permissions: new HashSet<string>(permissions, StringComparer.Ordinal),
            ClientMachine: "unit-test-host");

    private sealed class RecordingPeriodCloseStore : IPeriodCloseStore
    {
        public PeriodReopenContext? ReopenContext { get; init; }
        public bool EnforceReopenRules { get; init; }
        public bool LastHasApprovedReopenWorkflow { get; private set; }
        public long? LastResolvedWorkflowRequestId { get; private set; }

        public Task<PeriodCloseChecklistResult> EvaluateChecklistAsync(
            long companyId,
            EvaluatePeriodCloseChecklistQuery query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ClosingWorkspaceSummary?> GetWorkspaceSummaryAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<ClosingWorkspaceSummary?>(null);

        public Task<IReadOnlyList<PeriodCloseRunSummary>> ListPeriodCloseRunsAsync(
            long companyId,
            long? fiscalYearId,
            long? accountingPeriodId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PeriodCloseRunSummary>>([]);

        public Task<PeriodCloseRunSummary?> GetPeriodCloseRunAsync(
            long companyId,
            long periodCloseRunId,
            CancellationToken cancellationToken) =>
            Task.FromResult<PeriodCloseRunSummary?>(null);

        public Task<IReadOnlyList<YearEndCloseRunSummary>> ListYearEndCloseRunsAsync(
            long companyId,
            long? fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<YearEndCloseRunSummary>>([]);

        public Task<OpeningBalanceSnapshotView?> GetOpeningBalanceSnapshotAsync(
            long companyId,
            long yearEndCloseRunId,
            CancellationToken cancellationToken) =>
            Task.FromResult<OpeningBalanceSnapshotView?>(null);

        public Task<IReadOnlyList<PeriodCloseEvidenceView>> ListAuditEvidenceAsync(
            long companyId,
            long? periodCloseRunId,
            long? yearEndCloseRunId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PeriodCloseEvidenceView>>([]);

        public Task<PeriodReopenContext?> GetPeriodReopenContextAsync(
            long companyId,
            long accountingPeriodId,
            CancellationToken cancellationToken) =>
            Task.FromResult(ReopenContext);

        public Task<PeriodCloseRunSummary> SoftClosePeriodAsync(
            long companyId,
            SoftClosePeriodCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PeriodCloseRunSummary> HardClosePeriodAsync(
            long companyId,
            HardClosePeriodCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PeriodCloseRunSummary> ReopenPeriodAsync(
            long companyId,
            ReopenPeriodCommand command,
            bool hasApprovedReopenWorkflow,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            byte[]? expectedRowVersion = null)
        {
            LastHasApprovedReopenWorkflow = hasApprovedReopenWorkflow;
            LastResolvedWorkflowRequestId = resolvedWorkflowRequestId;

            if (EnforceReopenRules && ReopenContext is not null)
            {
                PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                    TargetPeriodId: ReopenContext.AccountingPeriodId,
                    ReopenReason: command.Reason,
                    HasApprovedReopenWorkflow: hasApprovedReopenWorkflow,
                    FiscalYearPeriods:
                    [
                        new PeriodSequenceSnapshot(
                            ReopenContext.AccountingPeriodId,
                            ReopenContext.PeriodNumber,
                            ReopenContext.Status,
                            IsYearClosed: false,
                            HasActiveYearEndClose: false)
                    ]));
            }

            return Task.FromResult(new PeriodCloseRunSummary(
                Id: 1,
                CompanyId: companyId,
                FiscalYearId: ReopenContext?.FiscalYearId ?? 1,
                AccountingPeriodId: command.AccountingPeriodId,
                Mode: PeriodCloseMode.HardClose,
                Status: PeriodCloseRunStatus.Reopened,
                CommandId: command.CommandId,
                BlockingCount: 0,
                WarningCount: 0,
                InitiatedByUserId: userId,
                InitiatedAtUtc: occurredAtUtc,
                CompletedByUserId: userId,
                CompletedAtUtc: occurredAtUtc,
                ReopenedByUserId: userId,
                ReopenedAtUtc: occurredAtUtc,
                ReopenReason: command.Reason,
                ReopenWorkflowRequestId: resolvedWorkflowRequestId,
                Notes: null,
                RowVersion: Convert.ToBase64String(new byte[8]),
                Items: []));
        }

        public Task<YearEndCloseRunSummary> ExecuteYearEndCloseAsync(
            long companyId,
            ExecuteYearEndCloseCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<YearEndCloseRunSummary> ReverseYearEndCloseAsync(
            long companyId,
            ReverseYearEndCloseCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubWorkflowStore(WorkflowSnapshot? latestWorkflow) : IWorkflowStore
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
