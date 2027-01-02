using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class CustomerDocumentServiceTests
{
    private static readonly SalesActor Actor = new(
        10,
        20,
        Guid.Parse("8e2f3b8d-4c5f-4a60-9b72-8c9d0e1f0001"),
        new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc));
    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0, 7];
    private static readonly byte[] AlternateRowVersion = [0, 0, 0, 0, 0, 0, 0, 8];
    private static readonly byte[] TruncatedRowVersion = [1, 2];

    [Fact]
    public async Task ValidDraftIsDelegatedToTheStore()
    {
        var store = new RecordingStore();
        var service = new CustomerDocumentService(store, new FixedGate(true));

        var result = await service.CreateDraftAsync(Actor, Draft(), CancellationToken.None);

        Assert.Equal(CustomerDocumentOperationStatus.Success, result.Status);
        Assert.Equal(1, store.DraftCalls);
    }

    [Fact]
    public async Task InvalidDraftIsRejectedBeforeReachingTheStore()
    {
        var store = new RecordingStore();
        var service = new CustomerDocumentService(store, new FixedGate(true));
        var command = Draft() with
        {
            CustomerPartyId = 0,
            DocumentNumber = "   ",
            SettlementAccountId = 0,
            Lines =
            [
                new CustomerDocumentLineCommand(1, null, 0, 0, 1m, null, 0m, null),
                new CustomerDocumentLineCommand(1, 5, 7, 8, null, null, 10m, null)
            ]
        };

        var result = await service.CreateDraftAsync(Actor, command, CancellationToken.None);

        Assert.Equal(CustomerDocumentOperationStatus.ValidationFailed, result.Status);
        Assert.Equal(0, store.DraftCalls);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("customer Party", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("document number", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("unique", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("only on order-linked lines", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("reference the sales order", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("positive quantity", StringComparison.Ordinal));
    }

    [Fact]
    public void AdjustmentRulesFollowTheDocumentKind()
    {
        Assert.Contains(
            CustomerDocumentService.ValidateDraft(Draft() with { OriginalCustomerDocumentId = 3 }),
            issue => issue.Message.Contains("must not reference", StringComparison.Ordinal));
        Assert.Contains(
            CustomerDocumentService.ValidateDraft(Draft() with { Kind = CustomerDocumentKind.CreditNote }),
            issue => issue.Message.Contains("must reference the original", StringComparison.Ordinal));
        Assert.Contains(
            CustomerDocumentService.ValidateDraft(Draft() with { Kind = CustomerDocumentKind.SalesReturn }),
            issue => issue.Message.Contains("must reference the original", StringComparison.Ordinal));
        Assert.Contains(
            CustomerDocumentService.ValidateDraft(Draft() with { Kind = CustomerDocumentKind.DebitNote }),
            issue => issue.Message.Contains("must reference the original", StringComparison.Ordinal));
        Assert.Contains(
            CustomerDocumentService.ValidateDraft(Draft() with
            {
                Kind = CustomerDocumentKind.CreditNote,
                Settlement = CustomerDocumentSettlement.Cash,
                OriginalCustomerDocumentId = 3
            }),
            issue => issue.Message.Contains("cash settlement", StringComparison.Ordinal));
        Assert.Contains(
            CustomerDocumentService.ValidateDraft(Draft() with
            {
                Kind = CustomerDocumentKind.SalesReturn,
                Settlement = CustomerDocumentSettlement.Cash,
                OriginalCustomerDocumentId = 3
            }),
            issue => issue.Message.Contains("cash settlement", StringComparison.Ordinal));
        Assert.Empty(CustomerDocumentService.ValidateDraft(Draft() with
        {
            Kind = CustomerDocumentKind.SalesReturn,
            OriginalCustomerDocumentId = 3
        }));
    }

    [Fact]
    public async Task PostingRequiresAnApprovedWorkflowWhenTheGateBlocks()
    {
        var store = new RecordingStore();
        var service = new CustomerDocumentService(store, new FixedGate(false, "Pending approval."));

        var result = await service.PostAsync(Actor, 1, Post(), CancellationToken.None);

        Assert.Equal(CustomerDocumentOperationStatus.LifecycleConflict, result.Status);
        Assert.Equal(CustomerDocumentIssueCodes.ApprovalRequired, Assert.Single(result.Issues).Code);
        Assert.Equal("Pending approval.", result.Issues[0].Message);
        Assert.Equal(0, store.PostCalls);
    }

    [Fact]
    public async Task ApprovedOrUngatedDraftIsPostedAndAPostedDocumentSkipsTheGateForReplay()
    {
        var store = new RecordingStore();
        var service = new CustomerDocumentService(store, new FixedGate(true));

        var posted = await service.PostAsync(Actor, 1, Post(), CancellationToken.None);
        Assert.Equal(CustomerDocumentOperationStatus.Success, posted.Status);
        Assert.Equal(1, store.PostCalls);

        store.Status = CustomerDocumentStatus.Posted;
        var gated = new CustomerDocumentService(store, new FixedGate(false));
        var replay = await gated.PostAsync(Actor, 1, Post(), CancellationToken.None);
        Assert.Equal(CustomerDocumentOperationStatus.Success, replay.Status);
        Assert.Equal(2, store.PostCalls);
    }

    [Fact]
    public async Task PostingValidatesCommandIdentityAndExistence()
    {
        var store = new RecordingStore();
        var service = new CustomerDocumentService(store, new FixedGate(true));

        var invalid = await service.PostAsync(
            Actor,
            1,
            new PostCustomerDocumentCommand(Guid.Empty, default, TruncatedRowVersion),
            CancellationToken.None);
        Assert.Equal(CustomerDocumentOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(3, invalid.Issues.Count);

        var missing = await service.PostAsync(Actor, 404, Post(), CancellationToken.None);
        Assert.Equal(CustomerDocumentOperationStatus.NotFound, missing.Status);
        Assert.Equal(0, store.PostCalls);
    }

    [Fact]
    public async Task ReversalRequiresATrimmedReason()
    {
        var store = new RecordingStore();
        var service = new CustomerDocumentService(store, new FixedGate(true));

        var missingReason = await service.ReverseAsync(
            Actor,
            1,
            new ReverseCustomerDocumentCommand(Guid.NewGuid(), new DateOnly(2026, 12, 20), "  ", RowVersion),
            CancellationToken.None);
        Assert.Equal(CustomerDocumentOperationStatus.ValidationFailed, missingReason.Status);
        Assert.Equal(CustomerDocumentIssueCodes.ReversalReasonRequired, Assert.Single(missingReason.Issues).Code);

        var reversed = await service.ReverseAsync(
            Actor,
            1,
            new ReverseCustomerDocumentCommand(Guid.NewGuid(), new DateOnly(2026, 12, 20), "  Customer cancelled  ", RowVersion),
            CancellationToken.None);
        Assert.Equal(CustomerDocumentOperationStatus.Success, reversed.Status);
        Assert.Equal("Customer cancelled", store.LastReason);
    }

    [Fact]
    public async Task WorkflowGateAllowsPostingWhenNoPolicyIsConfigured()
    {
        var gate = new WorkflowCustomerDocumentApprovalGate(new WorkflowApprovalGate(new NoWorkflowPolicyStore()));

        var result = await gate.CheckPostingAsync(10, Snapshot(CustomerDocumentStatus.Draft), Actor.OccurredAtUtc, CancellationToken.None);

        Assert.True(result.IsAllowed);
    }

    [Fact]
    public void WorkflowBindingIsSensitiveToTheApprovedPayload()
    {
        var baseline = WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft));
        var changedAmount = WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft) with { GrossAmount = 116.001m });
        var changedAccount = WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft) with { SettlementAccountId = 99 });
        var changedDueDate = WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft) with { DueDate = new DateOnly(2027, 1, 15) });

        Assert.Equal(baseline, WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft)));
        Assert.NotEqual(baseline.PayloadHash, changedAmount.PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, changedAccount.PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, changedDueDate.PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft) with { Fingerprint = new string('b', 64) }).PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft) with { Kind = CustomerDocumentKind.DebitNote }).PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft) with { Settlement = CustomerDocumentSettlement.Cash }).PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, WorkflowCustomerDocumentApprovalGate.Binding(Snapshot(CustomerDocumentStatus.Draft) with { CustomerPartyId = 99 }).PayloadHash);
    }

    [Theory]
    [InlineData(WorkflowState.Approved, true)]
    [InlineData(WorkflowState.Submitted, false)]
    [InlineData(WorkflowState.Rejected, false)]
    [InlineData(WorkflowState.Returned, false)]
    public async Task WorkflowCustomerDocumentGateEnforcesConfiguredPolicyState(WorkflowState state, bool expectedAllowed)
    {
        var document = Snapshot(CustomerDocumentStatus.Draft);
        var binding = WorkflowCustomerDocumentApprovalGate.Binding(document);
        var store = new ConfiguredWorkflowStore(
            WorkflowCustomerDocumentApprovalGate.PostingPolicyKey,
            WorkflowCustomerDocumentApprovalGate.SubjectType,
            document.Id,
            binding,
            state);
        var gate = new WorkflowCustomerDocumentApprovalGate(new WorkflowApprovalGate(store));

        var result = await gate.CheckPostingAsync(10, document, Actor.OccurredAtUtc, CancellationToken.None);

        Assert.Equal(expectedAllowed, result.IsAllowed);
        if (expectedAllowed)
        {
            Assert.Null(result.Message);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(result.Message));
        }
    }

    [Fact]
    public async Task WorkflowCustomerDocumentGateBlocksWhenWorkflowIsMissingOrPayloadHashIsStale()
    {
        var document = Snapshot(CustomerDocumentStatus.Draft);
        var missingStore = new ConfiguredWorkflowStore(
            WorkflowCustomerDocumentApprovalGate.PostingPolicyKey,
            WorkflowCustomerDocumentApprovalGate.SubjectType,
            document.Id,
            null,
            null);
        var missingGate = new WorkflowCustomerDocumentApprovalGate(new WorkflowApprovalGate(missingStore));
        var missingResult = await missingGate.CheckPostingAsync(10, document, Actor.OccurredAtUtc, CancellationToken.None);
        Assert.False(missingResult.IsAllowed);
        Assert.Contains("No approval workflow", missingResult.Message, StringComparison.Ordinal);

        var staleBinding = WorkflowCustomerDocumentApprovalGate.Binding(document with { GrossAmount = 999m });
        var staleStore = new ConfiguredWorkflowStore(
            WorkflowCustomerDocumentApprovalGate.PostingPolicyKey,
            WorkflowCustomerDocumentApprovalGate.SubjectType,
            document.Id,
            staleBinding,
            WorkflowState.Approved);
        var staleGate = new WorkflowCustomerDocumentApprovalGate(new WorkflowApprovalGate(staleStore));
        var staleResult = await staleGate.CheckPostingAsync(10, document, Actor.OccurredAtUtc, CancellationToken.None);
        Assert.False(staleResult.IsAllowed);
        Assert.Contains("older payload", staleResult.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdditionalDraftPostingReversalAndReadValidationBranchesAreEnforced()
    {
        var store = new RecordingStore();
        var service = new CustomerDocumentService(store, new FixedGate(false, null));

        var invalidEnumsAndHeader = CustomerDocumentService.ValidateDraft(Draft() with
        {
            Kind = (CustomerDocumentKind)99,
            Settlement = (CustomerDocumentSettlement)99,
            PricingBasis = (TaxPricingBasis)99,
            DocumentNumber = new string('N', CustomerDocumentIdentityRules.MaximumNumberLength + 1),
            DocumentDate = default,
            SalesOrderId = 0,
            Lines = []
        });
        Assert.Contains(invalidEnumsAndHeader, issue => issue.Message.Contains("kind is invalid", StringComparison.Ordinal));
        Assert.Contains(invalidEnumsAndHeader, issue => issue.Message.Contains("settlement terms are invalid", StringComparison.Ordinal));
        Assert.Contains(invalidEnumsAndHeader, issue => issue.Message.Contains("Pricing basis is invalid", StringComparison.Ordinal));
        Assert.Contains(invalidEnumsAndHeader, issue => issue.Message.Contains("Document date is required", StringComparison.Ordinal));
        Assert.Contains(invalidEnumsAndHeader, issue => issue.Message.Contains("Sales order must be greater than zero", StringComparison.Ordinal));
        Assert.Contains(invalidEnumsAndHeader, issue => issue.Message.Contains("between 1 and", StringComparison.Ordinal));

        var invalidLines = CustomerDocumentService.ValidateDraft(Draft() with
        {
            SalesOrderId = 42,
            Lines =
            [
                new CustomerDocumentLineCommand(0, 0, 4100, 5, 1m, -1m, 100m, new string('D', 501)),
                new CustomerDocumentLineCommand(1, 10, 4100, 5, 1m, 100m, 100m, "First"),
                new CustomerDocumentLineCommand(2, 10, 4100, 5, 1m, 100m, 100m, "Duplicate order line"),
                new CustomerDocumentLineCommand(3, null, 4100, 5, null, 10m, 100m, "Unit price without order line")
            ]
        });
        Assert.Contains(invalidLines, issue => issue.Message.Contains("Line description must not exceed", StringComparison.Ordinal));
        Assert.Contains(invalidLines, issue => issue.Message.Contains("Sales order line must be greater than zero", StringComparison.Ordinal));
        Assert.Contains(invalidLines, issue => issue.Message.Contains("appear only once", StringComparison.Ordinal));
        Assert.Contains(invalidLines, issue => issue.Message.Contains("only on order-linked lines", StringComparison.Ordinal) && issue.LineNo == 3);

        var blockedDefaultMessage = await service.PostAsync(Actor, 1, Post(), CancellationToken.None);
        Assert.Equal(CustomerDocumentOperationStatus.LifecycleConflict, blockedDefaultMessage.Status);
        Assert.Contains("maker/checker workflow", Assert.Single(blockedDefaultMessage.Issues).Message, StringComparison.Ordinal);

        var invalidReversal = await service.ReverseAsync(
            Actor,
            1,
            new ReverseCustomerDocumentCommand(Guid.Empty, default, new string('R', 501), TruncatedRowVersion),
            CancellationToken.None);
        Assert.Equal(CustomerDocumentOperationStatus.ValidationFailed, invalidReversal.Status);
        Assert.Equal(4, invalidReversal.Issues.Count);

        Assert.NotNull(await service.GetByIdAsync(10, 1, CancellationToken.None));
        Assert.Null(await service.GetByIdAsync(10, 404, CancellationToken.None));
    }

    [Fact]
    public void CustomerDocumentCommandHashesAreDeterministicAndSensitiveToInputs()
    {
        var post1 = FinancialCommandRequestHash.ForCustomerDocumentPost(42, new DateOnly(2026, 12, 10), RowVersion);
        var post2 = FinancialCommandRequestHash.ForCustomerDocumentPost(42, new DateOnly(2026, 12, 10), RowVersion);
        var postDifferentDate = FinancialCommandRequestHash.ForCustomerDocumentPost(42, new DateOnly(2026, 12, 11), RowVersion);
        var postDifferentVersion = FinancialCommandRequestHash.ForCustomerDocumentPost(42, new DateOnly(2026, 12, 10), AlternateRowVersion);

        Assert.Equal(post1, post2);
        Assert.NotEqual(post1, postDifferentDate);
        Assert.NotEqual(post1, postDifferentVersion);

        var rev1 = FinancialCommandRequestHash.ForCustomerDocumentReversal(42, RowVersion, new DateOnly(2026, 12, 20), "Duplicate billing");
        var rev2 = FinancialCommandRequestHash.ForCustomerDocumentReversal(42, RowVersion, new DateOnly(2026, 12, 20), "  Duplicate billing  ");
        var revDifferentReason = FinancialCommandRequestHash.ForCustomerDocumentReversal(42, RowVersion, new DateOnly(2026, 12, 20), "Wrong customer");
        var revDifferentVersion = FinancialCommandRequestHash.ForCustomerDocumentReversal(42, AlternateRowVersion, new DateOnly(2026, 12, 20), "Duplicate billing");

        Assert.Equal(rev1, rev2);
        Assert.NotEqual(rev1, revDifferentReason);
        Assert.NotEqual(rev1, revDifferentVersion);
    }

    private static CreateCustomerDocumentCommand Draft() =>
        new(
            7,
            CustomerDocumentKind.Invoice,
            CustomerDocumentSettlement.Credit,
            "SI-100",
            new DateOnly(2026, 12, 1),
            null,
            null,
            1200,
            TaxPricingBasis.Exclusive,
            [new CustomerDocumentLineCommand(1, null, 4100, 5, null, null, 100.000m, "Consulting services")]);

    private static PostCustomerDocumentCommand Post() =>
        new(Guid.Parse("8e2f3b8d-4c5f-4a60-9b72-8c9d0e1f0002"), new DateOnly(2026, 12, 10), RowVersion);

    private static CustomerDocumentSnapshot Snapshot(CustomerDocumentStatus status) =>
        new(
            1,
            7,
            CustomerDocumentKind.Invoice,
            CustomerDocumentSettlement.Credit,
            "SI-100",
            "SI-100",
            new string('a', 64),
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 31),
            null,
            null,
            1200,
            "JOD",
            116.000m,
            status,
            status == CustomerDocumentStatus.Draft ? null : 55,
            status == CustomerDocumentStatus.Reversed ? 56 : null,
            RowVersion);

    private sealed class FixedGate(bool allowed, string? message = null) : ICustomerDocumentApprovalGate
    {
        public Task<CustomerDocumentApprovalResult> CheckPostingAsync(
            long companyId,
            CustomerDocumentSnapshot document,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(new CustomerDocumentApprovalResult(allowed, message));
    }

    private sealed class ConfiguredWorkflowStore(
        string policyKey,
        string subjectType,
        long subjectId,
        WorkflowPayloadBinding? binding,
        WorkflowState? state) : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(long companyId, string requestedPolicyKey, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowPolicyDefinition?>(
                requestedPolicyKey == policyKey
                    ? new WorkflowPolicyDefinition(
                        policyKey,
                        subjectType,
                        true,
                        [new WorkflowThresholdRoute(0m, null, [new WorkflowApprovalStepDefinition(1, "Sales.Documents.Post")])])
                    : null);

        public Task<WorkflowSnapshot?> GetAsync(long companyId, long workflowId, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowSnapshot?>(null);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(long companyId, string requestedPolicyKey, string requestedSubjectType, long requestedSubjectId, CancellationToken cancellationToken) =>
            Task.FromResult(
                binding is not null && state is not null && requestedPolicyKey == policyKey && requestedSubjectType == subjectType && requestedSubjectId == subjectId
                    ? new WorkflowSnapshot(
                        60,
                        companyId,
                        policyKey,
                        subjectType,
                        subjectId,
                        state.Value,
                        116m,
                        20,
                        binding.PayloadVersion,
                        binding.PayloadHash,
                        1,
                        true,
                        [new WorkflowStepSnapshot(1, "Sales.Documents.Post", null, null, null, null, null)],
                        RowVersion)
                    : null);

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(long companyId, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(long companyId, long delegateUserId, string requiredPermission, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);

        public Task<WorkflowStoreWriteResult> SubmitAsync(long companyId, Guid correlationId, DateTime occurredAtUtc, WorkflowSubmissionMutation mutation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> DecideAsync(long companyId, long workflowId, Guid correlationId, WorkflowDecisionMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> OverrideAsync(long companyId, long workflowId, Guid correlationId, WorkflowOverrideMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingStore : ICustomerDocumentStore
    {
        public int DraftCalls { get; private set; }

        public int PostCalls { get; private set; }

        public string? LastReason { get; private set; }

        public CustomerDocumentStatus Status { get; set; } = CustomerDocumentStatus.Draft;

        public Task<CustomerDocumentResult<CustomerDocumentSnapshot>> CreateDraftAsync(
            SalesActor actor,
            CreateCustomerDocumentCommand command,
            CancellationToken cancellationToken)
        {
            DraftCalls++;
            return Task.FromResult(new CustomerDocumentResult<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.Success,
                Snapshot(CustomerDocumentStatus.Draft),
                []));
        }

        public Task<CustomerDocumentSnapshot?> GetByIdAsync(long companyId, long documentId, CancellationToken cancellationToken) =>
            Task.FromResult(documentId == 404 ? null : Snapshot(Status));

        public Task<IReadOnlyList<CustomerDocumentSnapshot>> ListAsync(long companyId, long? customerPartyId, CustomerDocumentStatus? status, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CustomerDocumentSnapshot>>([]);

        public Task<CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
            SalesActor actor,
            long documentId,
            PostCustomerDocumentCommand command,
            CancellationToken cancellationToken)
        {
            PostCalls++;
            return Task.FromResult(new CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                CustomerDocumentOperationStatus.Success,
                new TaxDocumentPostOutcomeSnapshot(55, "TX-2026-000001", command.PostingDate, 116m, 116m, 100m, 16m, 116m, 1, actor.UserId, actor.OccurredAtUtc),
                []));
        }

        public Task<CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
            SalesActor actor,
            long documentId,
            ReverseCustomerDocumentCommand command,
            CancellationToken cancellationToken)
        {
            LastReason = command.Reason;
            return Task.FromResult(new CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                CustomerDocumentOperationStatus.Success,
                new TaxDocumentReversalOutcomeSnapshot(55, "TX-2026-000001", 56, "RX-2026-000001", command.PostingDate, 116m, 116m, 1, command.Reason, actor.UserId, actor.OccurredAtUtc),
                []));
        }
    }
}
