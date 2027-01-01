using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;

using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class JournalServiceTests
{
    [Fact]
    public async Task CreateDraftAllowsUnbalancedJournalAndLockedPeriodWithoutOfficialNumber()
    {
        var journalStore = new RecordingJournalStore();
        var service = Service(
            journalStore,
            accounts: [],
            parties: [],
            periodStatus: AccountingPeriodStatus.Locked);

        var result = await service.CreateDraftAsync(
            Actor(PermissionKeys.JournalCreate),
            new CreateJournalDraftCommand(
                JournalType.General,
                new DateOnly(2026, 12, 6),
                new DateOnly(2026, 12, 6),
                "ADJ-1",
                "Accrual",
                [
                    Line(1, 101, debit: 100.000m),
                    Line(2, 202, credit: 80.000m)
                ]),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Success, result.Status);
        Assert.Equal(1, journalStore.CreateCalls);
        Assert.Null(result.Value?.JournalNo);
        Assert.Equal(JournalStatus.Draft, result.Value?.Status);
        Assert.Equal(100.000m, result.Value?.TotalDebit);
        Assert.Equal(80.000m, result.Value?.TotalCredit);
    }

    [Fact]
    public async Task CreateDraftRequiresJournalCreatePermissionAtApplicationBoundary()
    {
        var journalStore = new RecordingJournalStore();
        var service = Service(journalStore, [], []);

        var result = await service.CreateDraftAsync(
            Actor(PermissionKeys.JournalView),
            NewDraftCommand(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, journalStore.CreateCalls);
    }

    [Fact]
    public async Task PostedJournalCannotBeReplacedOrDiscarded()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Posted)
        };
        var service = Service(journalStore, [], []);

        var replace = await service.ReplaceDraftAsync(
            Actor(PermissionKeys.JournalEditDraft),
            1,
            new ReplaceJournalDraftCommand(
                JournalType.General,
                new DateOnly(2026, 12, 6),
                new DateOnly(2026, 12, 6),
                null,
                "Changed",
                [Line(1, 101, debit: 10.000m), Line(2, 202, credit: 10.000m)],
                RowVersion()),
            TestContext.Current.CancellationToken);

        var discard = await service.DiscardDraftAsync(
            Actor(PermissionKeys.JournalEditDraft),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Conflict, replace.Status);
        Assert.Contains(replace.Issues, issue => issue.Code == JournalIssueCodes.JournalAlreadyPosted);
        Assert.Equal(JournalOperationStatus.Conflict, discard.Status);
        Assert.Equal(0, journalStore.ReplaceCalls);
        Assert.Equal(0, journalStore.DiscardCalls);
    }

    [Fact]
    public async Task PostingRejectsLockedPeriod()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Draft)
        };
        var service = Service(
            journalStore,
            [PostingAccount(101), PostingAccount(202)],
            [],
            periodStatus: AccountingPeriodStatus.Locked);

        var result = await service.ValidateForPostingAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.PeriodLocked, result.Status);
        Assert.Contains(result.Issues, issue => issue.Code == JournalIssueCodes.PeriodLocked);
    }

    [Fact]
    public async Task PostingRejectsInactiveAndNonPostingAccounts()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Draft)
        };
        var invalidAccount = PostingAccount(101) with
        {
            IsActive = false,
            IsPostingAccount = false
        };
        var service = Service(
            journalStore,
            [invalidAccount, PostingAccount(202)],
            []);

        var result = await service.ValidateForPostingAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(result.Issues, issue => issue.Code == JournalIssueCodes.AccountInactive && issue.LineNo == 1);
        Assert.Contains(result.Issues, issue => issue.Code == JournalIssueCodes.AccountNotPosting && issue.LineNo == 1);
    }

    [Fact]
    public async Task PostingRejectsArControlWithoutParty()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(
                JournalStatus.Draft,
                [
                    SnapshotLine(1, 112, debit: 100.000m),
                    SnapshotLine(2, 202, credit: 100.000m)
                ])
        };
        var service = Service(
            journalStore,
            [
                PostingAccount(
                    112,
                    requiresParty: true,
                    partyRole: PartyRoleRequirement.CustomerOrBoth,
                    isControl: true,
                    controlType: ControlAccountType.AccountsReceivable),
                PostingAccount(202)
            ],
            []);

        var result = await service.ValidateForPostingAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Issues,
            issue => issue.Code == JournalIssueCodes.AccountPartyRequired && issue.LineNo == 1);
    }

    [Fact]
    public async Task PostingRejectsApControlWithCustomerParty()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(
                JournalStatus.Draft,
                [
                    SnapshotLine(1, 211, partyId: 300, debit: 100.000m),
                    SnapshotLine(2, 202, credit: 100.000m)
                ])
        };
        var service = Service(
            journalStore,
            [
                PostingAccount(
                    211,
                    requiresParty: true,
                    partyRole: PartyRoleRequirement.SupplierOrBoth,
                    isControl: true,
                    controlType: ControlAccountType.AccountsPayable),
                PostingAccount(202)
            ],
            [Party(300, PartyType.Customer)]);

        var result = await service.ValidateForPostingAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Issues,
            issue => issue.Code == JournalIssueCodes.PartyInvalidRole && issue.LineNo == 1);
    }

    [Fact]
    public async Task PostIsBlockedWhenManualJournalPolicyRequiresApprovalAndNoWorkflowExists()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Draft)
        };
        var workflowStore = new PolicyWorkflowStore();
        var service = Service(
            journalStore,
            [PostingAccount(101), PostingAccount(202)],
            [],
            workflowStore: workflowStore);

        var result = await service.PostAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            Guid.Parse("985d636e-e1e0-44a0-b6ff-6fc0592b3d72"),
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Conflict, result.Status);
        Assert.Contains(
            result.Issues,
            issue => issue.Code == JournalIssueCodes.WorkflowApprovalRequired);
        Assert.Equal(0, journalStore.PostCalls);
    }

    [Fact]
    public async Task PostDelegatesOnlyAfterSuccessfulPreparation()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Draft)
        };
        var service = Service(
            journalStore,
            [PostingAccount(101), PostingAccount(202)],
            []);

        var result = await service.PostAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            Guid.Parse("d8c0944a-6220-4565-ab27-2e68269f55b8"),
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Success, result.Status);
        Assert.Equal(1, journalStore.PostCalls);
        Assert.Equal(JournalStatus.Posted, result.Value?.Status);
        Assert.Equal("JV-2026-000001", result.Value?.JournalNo);
    }

    [Fact]
    public async Task SuccessfulExistingCommandReturnsOriginalOutcomeBeforePostedLifecycleValidation()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Posted),
            ResolvedPostCommand = new JournalPostStoreResult(
                JournalPostStoreStatus.Success,
                PostedOutcome(),
                [])
        };
        var service = Service(journalStore, [], []);

        var result = await service.PostAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            Guid.Parse("616c54a9-8315-40b3-b812-225f08f6ab11"),
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Success, result.Status);
        Assert.Equal("JV-2026-000001", result.Value?.JournalNo);
        Assert.Equal(1, journalStore.ResolvePostCalls);
        Assert.Equal(0, journalStore.PostCalls);
    }

    [Fact]
    public async Task ConcurrentRetryCompletedDuringPreparationReturnsDurableOutcome()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Posted),
            ResolvedPostCommandAfterGet = new JournalPostStoreResult(
                JournalPostStoreStatus.Success,
                PostedOutcome(),
                [])
        };
        var service = Service(journalStore, [], []);

        var result = await service.PostAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            Guid.Parse("26f2e2e1-84dc-4cb0-ac79-06155a3ac72d"),
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Success, result.Status);
        Assert.Equal("JV-2026-000001", result.Value?.JournalNo);
        Assert.Equal(2, journalStore.ResolvePostCalls);
        Assert.Equal(1, journalStore.GetCalls);
        Assert.Equal(0, journalStore.PostCalls);
    }

    [Fact]
    public async Task ExistingCommandWithDifferentMaterialReturnsStableMismatchBeforeLifecycleValidation()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Posted),
            ResolvedPostCommand = new JournalPostStoreResult(
                JournalPostStoreStatus.CommandConflict,
                null,
                [new JournalIssue(
                    JournalIssueCodes.CommandIdReuseMismatch,
                    "CommandId was previously used with different material request data.")])
        };
        var service = Service(journalStore, [], []);

        var result = await service.PostAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            Guid.Parse("fbf70cf1-8f90-446c-adc4-6871f0441e80"),
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Conflict, result.Status);
        Assert.Contains(result.Issues, issue => issue.Code == JournalIssueCodes.CommandIdReuseMismatch);
        Assert.Equal(0, journalStore.PostCalls);
    }

    [Fact]
    public async Task ReversalRequiresReasonBeforePersistence()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Posted)
        };
        var service = Service(journalStore, [], []);

        var result = await service.ReverseAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            new ReverseJournalCommand(
                Guid.Parse("6b1c1c15-506f-4e48-b425-7693c2d64a77"),
                new DateOnly(2026, 12, 6),
                "   "),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(result.Issues, issue => issue.Code == JournalIssueCodes.ReversalReasonRequired);
        Assert.Equal(0, journalStore.ReverseCalls);
    }

    [Fact]
    public async Task ReversalRejectsLockedPostingPeriod()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Posted)
        };
        var service = Service(
            journalStore,
            [],
            [],
            periodStatus: AccountingPeriodStatus.Locked);

        var result = await service.ReverseAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            new ReverseJournalCommand(
                Guid.Parse("34aa3989-548b-4cd2-8bea-5672eb7b50ec"),
                new DateOnly(2026, 12, 6),
                "Correct classification"),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.PeriodLocked, result.Status);
        Assert.Contains(result.Issues, issue => issue.Code == JournalIssueCodes.PeriodLocked);
        Assert.Equal(0, journalStore.ReverseCalls);
    }

    [Fact]
    public async Task ReversalDelegatesWithResolvedPeriodAndNormalizedReason()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Posted)
        };
        var service = Service(journalStore, [], []);

        var result = await service.ReverseAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            new ReverseJournalCommand(
                Guid.Parse("f195f730-a080-4c06-bcd8-3f956e4ce7cb"),
                new DateOnly(2026, 12, 6),
                "  Correct classification  "),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Success, result.Status);
        Assert.Equal(1, journalStore.ReverseCalls);
        Assert.Equal("RX-2026-000001", result.Value?.JournalNo);
        Assert.Equal("Correct classification", result.Value?.Reason);
    }

    [Fact]
    public async Task SuccessfulExistingReversalCommandReturnsOriginalOutcomeBeforeLifecycleChecks()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Posted),
            ResolvedReverseCommand = new JournalReverseStoreResult(
                JournalReverseStoreStatus.Success,
                ReversalOutcome(),
                [])
        };
        var service = Service(journalStore, [], []);

        var result = await service.ReverseAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            new ReverseJournalCommand(
                Guid.Parse("84716ae2-2687-47e0-b60a-c0971d5464f2"),
                new DateOnly(2026, 12, 6),
                "Correct classification"),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Success, result.Status);
        Assert.Equal("RX-2026-000001", result.Value?.JournalNo);
        Assert.Equal(1, journalStore.ResolveReverseCalls);
        Assert.Equal(0, journalStore.ReverseCalls);
    }

    [Fact]
    public async Task BalancedEligibleManualJournalPassesPostingPreparation()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Draft)
        };
        var service = Service(
            journalStore,
            [PostingAccount(101), PostingAccount(202)],
            []);

        var result = await service.ValidateForPostingAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Success, result.Status);
        Assert.Empty(result.Issues);
        Assert.Equal(1, result.Value?.FiscalYearId);
        Assert.Equal(10, result.Value?.AccountingPeriodId);
        Assert.Equal(100.000m, result.Value?.TotalDebit);
        Assert.Equal(100.000m, result.Value?.TotalCredit);
    }

    [Fact]
    public async Task EligibleManualJournalCanBeSubmittedThroughReusableWorkflow()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Draft)
        };
        var workflowStore = new PolicyWorkflowStore();
        var service = Service(
            journalStore,
            [PostingAccount(101), PostingAccount(202)],
            [],
            workflowStore: workflowStore);

        var result = await service.SubmitForApprovalAsync(
            Actor(
                PermissionKeys.JournalPost,
                PermissionKeys.WorkflowSubmit),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Success, result.Status);
        Assert.NotNull(result.Value);
        Assert.Equal(WorkflowState.Submitted, result.Value!.State);
        Assert.Equal(JournalService.ManualJournalPolicyKey, result.Value.PolicyKey);
        Assert.Equal(JournalService.ManualJournalSubjectType, result.Value.SubjectType);
        Assert.Equal(1, result.Value.SubjectId);
        Assert.Equal(10, result.Value.MakerUserId);
        Assert.Equal(1, workflowStore.SubmitCalls);
        Assert.NotNull(workflowStore.LastSubmission);
        Assert.Equal(100.000m, workflowStore.LastSubmission!.Amount);
    }

    [Fact]
    public async Task PostingRejectsApprovedWorkflowWithInsufficientAmountForLargeJournal()
    {
        var largeJournal = Journal(JournalStatus.Draft) with
        {
            TotalDebit = 1_000_000.000m,
            TotalCredit = 1_000_000.000m,
            Lines =
            [
                new JournalLineSnapshot(1, 1, 101, null, 1_000_000.000m, 0m, "Large debit", null),
                new JournalLineSnapshot(2, 2, 202, null, 0m, 1_000_000.000m, "Large credit", null)
            ]
        };

        var journalStore = new RecordingJournalStore
        {
            Current = largeJournal
        };
        var workflowStore = new PolicyWorkflowStore();
        var service = Service(
            journalStore,
            [PostingAccount(101), PostingAccount(202)],
            [],
            workflowStore: workflowStore);

        // Submit to compute exact payload binding, then simulate an attacker-forged approved workflow with Amount = 1m.
        var submitted = await service.SubmitForApprovalAsync(
            Actor(PermissionKeys.JournalPost, PermissionKeys.WorkflowSubmit),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);
        Assert.Equal(JournalOperationStatus.Success, submitted.Status);

        workflowStore.LatestApproved = submitted.Value! with
        {
            State = WorkflowState.Approved,
            Amount = 1m
        };

        var postResult = await service.PostAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            Guid.NewGuid(),
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.Conflict, postResult.Status);
        Assert.Contains(
            postResult.Issues,
            issue => issue.Message.Contains("less than the required transaction amount", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PostingRejectsMissingRequiredOrganizationalDimension()
    {
        var journalStore = new RecordingJournalStore
        {
            Current = Journal(JournalStatus.Draft)
        };
        var dimensionStore = new RequiredCostCenterDimensionStore();
        var service = Service(
            journalStore,
            [PostingAccount(101), PostingAccount(202)],
            [],
            dimensionStore: dimensionStore);

        var result = await service.ValidateForPostingAsync(
            Actor(PermissionKeys.JournalPost),
            1,
            RowVersion(),
            TestContext.Current.CancellationToken);

        Assert.Equal(JournalOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Issues,
            issue =>
                issue.Code == JournalIssueCodes.DimensionInvalid &&
                issue.LineNo == 1 &&
                issue.Message.Contains("CostCenter", StringComparison.Ordinal));
    }

    private static JournalService Service(
        RecordingJournalStore journalStore,
        IReadOnlyList<AccountSnapshot> accounts,
        IReadOnlyList<PartySnapshot> parties,
        AccountingPeriodStatus periodStatus = AccountingPeriodStatus.Open,
        IOrganizationalDimensionStore? dimensionStore = null,
        IWorkflowStore? workflowStore = null)
    {
        var fiscalPeriodService = new FiscalPeriodService(
            new PostingPeriodStore(periodStatus));
        var accountStore = new LookupAccountStore(accounts);
        var dimensionService = dimensionStore is null
            ? null
            : new OrganizationalDimensionService(dimensionStore, accountStore);

        workflowStore ??= new NoWorkflowPolicyStore();
        return new JournalService(
            journalStore,
            accountStore,
            new LookupPartyStore(parties),
            fiscalPeriodService,
            new WorkflowService(workflowStore),
            new WorkflowApprovalGate(workflowStore),
            dimensionService);
    }

    private sealed class PolicyWorkflowStore : IWorkflowStore
    {
        public int SubmitCalls { get; private set; }
        public WorkflowSubmissionMutation? LastSubmission { get; private set; }
        public WorkflowSnapshot? LatestApproved { get; set; }

        private static readonly WorkflowPolicyDefinition Policy = new(
            JournalService.ManualJournalPolicyKey,
            JournalService.ManualJournalSubjectType,
            true,
            [
                new WorkflowThresholdRoute(
                    0m,
                    null,
                    [new WorkflowApprovalStepDefinition(
                        1,
                        PermissionKeys.WorkflowApproveSupervisor)])
            ]);

        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowPolicyDefinition?>(
                string.Equals(
                    policyKey,
                    JournalService.ManualJournalPolicyKey,
                    StringComparison.Ordinal)
                    ? Policy
                    : null);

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
            Task.FromResult<WorkflowSnapshot?>(LatestApproved);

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
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SubmitCalls++;
            LastSubmission = mutation;
            return Task.FromResult(new WorkflowStoreWriteResult(
                WorkflowStoreWriteStatus.Success,
                new WorkflowSnapshot(
                    700,
                    companyId,
                    mutation.PolicyKey,
                    mutation.SubjectType,
                    mutation.SubjectId,
                    WorkflowState.Submitted,
                    mutation.Amount,
                    mutation.MakerUserId,
                    mutation.PayloadVersion,
                    mutation.PayloadHash,
                    mutation.Steps[0].Sequence,
                    mutation.RequireMakerCheckerSeparation,
                    mutation.Steps,
                    BitConverter.GetBytes(700L))));
        }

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

    private static JournalActor Actor(params string[] permissions) =>
        new(
            1,
            10,
            new HashSet<string>(permissions, StringComparer.Ordinal),
            Guid.Parse("c88b21ad-a672-4d82-a0e2-12f1181fe90c"),
            new DateTime(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc));

    private static CreateJournalDraftCommand NewDraftCommand() =>
        new(
            JournalType.General,
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            null,
            "Draft",
            [Line(1, 101, debit: 100.000m), Line(2, 202, credit: 100.000m)]);

    private static JournalLineCommand Line(
        int lineNo,
        long accountId,
        long? partyId = null,
        decimal debit = 0,
        decimal credit = 0) =>
        new(lineNo, accountId, partyId, debit, credit, null, null);

    private static JournalLineSnapshot SnapshotLine(
        int lineNo,
        long accountId,
        long? partyId = null,
        decimal debit = 0,
        decimal credit = 0) =>
        new(lineNo, lineNo, accountId, partyId, debit, credit, null, null);

    private static JournalSnapshot Journal(
        JournalStatus status,
        IReadOnlyList<JournalLineSnapshot>? lines = null) =>
        new(
            1,
            1,
            status == JournalStatus.Draft ? null : "JV-2026-000001",
            JournalType.General,
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            1,
            10,
            null,
            "Manual journal",
            status,
            100.000m,
            100.000m,
            10,
            new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc),
            status == JournalStatus.Draft ? null : 10,
            status == JournalStatus.Draft
                ? null
                : new DateTime(2026, 12, 6, 15, 30, 0, DateTimeKind.Utc),
            null,
            null,
            RowVersion(),
            lines ??
            [
                SnapshotLine(1, 101, debit: 100.000m),
                SnapshotLine(2, 202, credit: 100.000m)
            ]);

    private static AccountSnapshot PostingAccount(
        long id,
        bool requiresParty = false,
        PartyRoleRequirement partyRole = PartyRoleRequirement.None,
        bool isControl = false,
        ControlAccountType controlType = ControlAccountType.None) =>
        new(
            id,
            1,
            id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"Account {id}",
            null,
            null,
            AccountClass.Asset,
            NormalBalance.Debit,
            true,
            true,
            requiresParty,
            partyRole,
            false,
            false,
            isControl,
            controlType,
            BitConverter.GetBytes(id));

    private static PartySnapshot Party(long id, PartyType partyType) =>
        new(
            id,
            1,
            $"P{id}",
            partyType,
            $"Party {id}",
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            true,
            null,
            BitConverter.GetBytes(id));

    private static byte[] RowVersion() => BitConverter.GetBytes(1L);

    private static JournalPostOutcomeSnapshot PostedOutcome() =>
        new(
            1,
            "JV-2026-000001",
            JournalStatus.Posted,
            new DateOnly(2026, 12, 6),
            100.000m,
            100.000m,
            10,
            new DateTime(2026, 12, 6, 15, 30, 0, DateTimeKind.Utc),
            BitConverter.GetBytes(2L));

    private static JournalReversalOutcomeSnapshot ReversalOutcome() =>
        new(
            1,
            2,
            "RX-2026-000001",
            JournalStatus.Posted,
            new DateOnly(2026, 12, 6),
            100.000m,
            100.000m,
            "Correct classification",
            10,
            new DateTime(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc),
            BitConverter.GetBytes(3L));

    private sealed class RecordingJournalStore : IJournalStore
    {
        public JournalSnapshot? Current { get; set; }

        public int CreateCalls { get; private set; }

        public int GetCalls { get; private set; }

        public int ReplaceCalls { get; private set; }

        public int DiscardCalls { get; private set; }

        public int PostCalls { get; private set; }

        public int ResolvePostCalls { get; private set; }

        public int ReverseCalls { get; private set; }

        public int ResolveReverseCalls { get; private set; }

        public JournalPostStoreResult? ResolvedPostCommand { get; set; }

        public JournalPostStoreResult? ResolvedPostCommandAfterGet { get; set; }

        public JournalReverseStoreResult? ResolvedReverseCommand { get; set; }

        public Task<JournalSnapshot?> GetAsync(
            long companyId,
            long journalId,
            CancellationToken cancellationToken)
        {
            GetCalls++;
            return Task.FromResult(
                Current is { CompanyId: var storedCompanyId, Id: var storedId } &&
                storedCompanyId == companyId &&
                storedId == journalId
                    ? Current
                    : null);
        }

        public Task<JournalStoreWriteResult> CreateDraftAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            JournalDraftMutation mutation,
            CancellationToken cancellationToken)
        {
            CreateCalls++;
            Current = new JournalSnapshot(
                1,
                companyId,
                null,
                mutation.JournalType,
                mutation.DocumentDate,
                mutation.PostingDate,
                mutation.FiscalYearId,
                mutation.AccountingPeriodId,
                mutation.ReferenceNo,
                mutation.Description,
                JournalStatus.Draft,
                mutation.TotalDebit,
                mutation.TotalCredit,
                userId,
                occurredAtUtc,
                null,
                null,
                null,
                null,
                RowVersion(),
                mutation.Lines.Select(
                        line => new JournalLineSnapshot(
                            line.LineNo,
                            line.LineNo,
                            line.AccountId,
                            line.PartyId,
                            line.Debit,
                            line.Credit,
                            line.Description,
                            line.ReferenceNo))
                    .ToArray());

            return Task.FromResult(
                new JournalStoreWriteResult(JournalStoreWriteStatus.Success, Current));
        }

        public Task<JournalStoreWriteResult> ReplaceDraftAsync(
            long companyId,
            long journalId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            JournalDraftMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            ReplaceCalls++;
            return Task.FromResult(
                new JournalStoreWriteResult(JournalStoreWriteStatus.Success, Current));
        }

        public Task<JournalStoreWriteResult> DiscardDraftAsync(
            long companyId,
            long journalId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            DiscardCalls++;
            Current = null;
            return Task.FromResult(
                new JournalStoreWriteResult(JournalStoreWriteStatus.Success, null));
        }

        public Task<JournalPostStoreResult?> ResolvePostCommandAsync(
            long companyId,
            long journalId,
            Guid commandId,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            ResolvePostCalls++;
            return Task.FromResult(
                GetCalls > 0 && ResolvedPostCommandAfterGet is not null
                    ? ResolvedPostCommandAfterGet
                    : ResolvedPostCommand);
        }

        public Task<JournalPostStoreResult> PostDraftAsync(
            long companyId,
            long journalId,
            long userId,
            Guid commandId,
            Guid correlationId,
            DateTime occurredAtUtc,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            PostCalls++;
            if (Current is null)
            {
                return Task.FromResult(
                    new JournalPostStoreResult(JournalPostStoreStatus.NotFound, null, []));
            }

            Current = Current with
            {
                JournalNo = "JV-2026-000001",
                Status = JournalStatus.Posted,
                PostedByUserId = userId,
                PostedAtUtc = occurredAtUtc,
                RowVersion = BitConverter.GetBytes(2L)
            };

            return Task.FromResult(
                new JournalPostStoreResult(
                    JournalPostStoreStatus.Success,
                    new JournalPostOutcomeSnapshot(
                        Current.Id,
                        Current.JournalNo!,
                        Current.Status,
                        Current.PostingDate,
                        Current.TotalDebit,
                        Current.TotalCredit,
                        userId,
                        occurredAtUtc,
                        Current.RowVersion.ToArray()),
                    []));
        }
        public Task<JournalReverseStoreResult?> ResolveReverseCommandAsync(
            long companyId,
            long journalId,
            Guid commandId,
            DateOnly postingDate,
            string reason,
            CancellationToken cancellationToken)
        {
            ResolveReverseCalls++;
            return Task.FromResult(ResolvedReverseCommand);
        }

        public Task<JournalReverseStoreResult> ReversePostedAsync(
            long companyId,
            long journalId,
            long userId,
            Guid commandId,
            Guid correlationId,
            DateTime occurredAtUtc,
            DateOnly postingDate,
            long fiscalYearId,
            long accountingPeriodId,
            string reason,
            CancellationToken cancellationToken)
        {
            ReverseCalls++;
            return Task.FromResult(
                new JournalReverseStoreResult(
                    JournalReverseStoreStatus.Success,
                    new JournalReversalOutcomeSnapshot(
                        journalId,
                        2,
                        "RX-2026-000001",
                        JournalStatus.Posted,
                        postingDate,
                        Current?.TotalCredit ?? 0m,
                        Current?.TotalDebit ?? 0m,
                        reason,
                        userId,
                        occurredAtUtc,
                        BitConverter.GetBytes(3L)),
                    []));
        }

    }

    private sealed class RequiredCostCenterDimensionStore
        : IOrganizationalDimensionStore
    {
        public Task<IReadOnlyList<DimensionPolicySnapshot>> ListEffectivePoliciesAsync(
            long companyId,
            DateOnly effectiveDate,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DimensionPolicySnapshot>>(
                [
                    new DimensionPolicySnapshot(
                        1,
                        companyId,
                        DimensionPolicyTargetType.Account,
                        101,
                        null,
                        OrganizationalDimensionType.CostCenter,
                        DimensionRequirement.Required,
                        new DateOnly(2026, 1, 1),
                        null,
                        true,
                        BitConverter.GetBytes(1L))
                ]);

        public Task<OrganizationalDimensionSnapshot?> GetAsync(
            long companyId,
            OrganizationalDimensionType dimensionType,
            long dimensionId,
            CancellationToken cancellationToken) =>
            Task.FromResult<OrganizationalDimensionSnapshot?>(null);

        public Task<OrganizationalDimensionPage> SearchAsync(
            long companyId,
            OrganizationalDimensionSearchCriteria criteria,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionStoreWriteResult> CreateAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            OrganizationalDimensionMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionStoreWriteResult> UpdateAsync(
            long companyId,
            long dimensionId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            OrganizationalDimensionMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionStoreWriteResult> SetActiveAsync(
            long companyId,
            long dimensionId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyPage> SearchPoliciesAsync(
            long companyId,
            DimensionPolicySearchCriteria criteria,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyStoreWriteResult> CreatePolicyAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            DimensionPolicyMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyStoreWriteResult> UpdatePolicyAsync(
            long companyId,
            long policyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            DimensionPolicyMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyStoreWriteResult> SetPolicyActiveAsync(
            long companyId,
            long policyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class LookupAccountStore(
        IReadOnlyList<AccountSnapshot> accounts) : IAccountStore
    {
        public Task<AccountSnapshot?> GetAsync(
            long companyId,
            long accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<AccountSnapshot?>(
                accounts.SingleOrDefault(
                    account => account.CompanyId == companyId && account.Id == accountId));

        public Task<PagedResult<AccountSnapshot>> SearchAsync(
            long companyId,
            AccountSearchCriteria criteria,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<AccountSnapshot>> ListAllAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountStoreWriteResult> CreateAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            AccountMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountStoreWriteResult> UpdateAsync(
            long companyId,
            long accountId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            AccountMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountStoreWriteResult> SetActiveAsync(
            long companyId,
            long accountId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class LookupPartyStore(
        IReadOnlyList<PartySnapshot> parties) : IPartyStore
    {
        public Task<PartySnapshot?> GetAsync(
            long companyId,
            long partyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<PartySnapshot?>(
                parties.SingleOrDefault(
                    party => party.CompanyId == companyId && party.Id == partyId));

        public Task<PagedResult<PartySnapshot>> SearchAsync(
            long companyId,
            PartySearchCriteria criteria,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyStoreWriteResult> CreateAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            PartyMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyStoreWriteResult> UpdateAsync(
            long companyId,
            long partyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            PartyMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyStoreWriteResult> SetActiveAsync(
            long companyId,
            long partyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class PostingPeriodStore(
        AccountingPeriodStatus periodStatus) : IFiscalPeriodStore
    {
        public Task<IReadOnlyList<PostingPeriodCandidate>> FindPostingPeriodCandidatesAsync(
            long companyId,
            DateOnly postingDate,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PostingPeriodCandidate>>(
                [
                    new PostingPeriodCandidate(
                        new AccountingPeriodSnapshot(
                            10,
                            companyId,
                            1,
                            12,
                            "Period 12",
                            new DateOnly(2026, 12, 1),
                            new DateOnly(2026, 12, 31),
                            periodStatus,
                            periodStatus == AccountingPeriodStatus.Locked
                                ? new DateTime(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc)
                                : null,
                            periodStatus == AccountingPeriodStatus.Locked ? 10 : null,
                            periodStatus == AccountingPeriodStatus.Locked ? "Close" : null,
                            BitConverter.GetBytes(10L)),
                        FiscalYearStatus.Open)
                ]);

        public Task<IReadOnlyList<FiscalYearSnapshot>> ListFiscalYearsAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<AccountingPeriodSnapshot>> ListPeriodsAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<FiscalYearSnapshot?> GetFiscalYearAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<FiscalYearStoreResult> CreateFiscalYearAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            CreateFiscalYearCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PeriodSetStoreResult> CreatePeriodsAsync(
            long companyId,
            long fiscalYearId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            IReadOnlyList<AccountingPeriodDefinition> periods,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountingPeriodSnapshot?> GetPeriodAsync(
            long companyId,
            long periodId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PeriodStoreResult> SetPeriodLockStateAsync(
            long companyId,
            long periodId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool locked,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
