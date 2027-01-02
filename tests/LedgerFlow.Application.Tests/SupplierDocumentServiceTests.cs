using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Tests;

public sealed class SupplierDocumentServiceTests
{
    private static readonly PurchasingActor Actor = new(10, 20, Guid.Parse("6d1f2a7c-3b4e-4f50-8a61-7b8c9d0e0001"), new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc));
    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0, 7];
    private static readonly byte[] TruncatedRowVersion = [1, 2];

    [Fact]
    public async Task ValidDraftIsDelegatedToTheStore()
    {
        var store = new RecordingStore();
        var service = new SupplierDocumentService(store, new FixedGate(true));

        var result = await service.CreateDraftAsync(Actor, Draft(), CancellationToken.None);

        Assert.Equal(SupplierDocumentOperationStatus.Success, result.Status);
        Assert.Equal(1, store.DraftCalls);
    }

    [Fact]
    public async Task InvalidDraftIsRejectedBeforeReachingTheStore()
    {
        var store = new RecordingStore();
        var service = new SupplierDocumentService(store, new FixedGate(true));
        var command = Draft() with
        {
            SupplierPartyId = 0,
            SupplierInvoiceNumber = " - ",
            SettlementAccountId = 0,
            Lines =
            [
                new SupplierDocumentLineCommand(1, null, 0, 0, 1m, null, 0m, null),
                new SupplierDocumentLineCommand(1, 5, 7, 8, null, null, 10m, null)
            ]
        };

        var result = await service.CreateDraftAsync(Actor, command, CancellationToken.None);

        Assert.Equal(SupplierDocumentOperationStatus.ValidationFailed, result.Status);
        Assert.Equal(0, store.DraftCalls);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("supplier Party", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("invoice number", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("unique", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("only on order-matched lines", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("reference the purchase order", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("positive quantity", StringComparison.Ordinal));
    }

    [Fact]
    public void AdjustmentRulesFollowTheDocumentKind()
    {
        Assert.Contains(
            SupplierDocumentService.ValidateDraft(Draft() with { OriginalSupplierDocumentId = 3 }),
            issue => issue.Message.Contains("must not reference", StringComparison.Ordinal));
        Assert.Contains(
            SupplierDocumentService.ValidateDraft(Draft() with { Kind = SupplierDocumentKind.CreditNote }),
            issue => issue.Message.Contains("must reference the original", StringComparison.Ordinal));
        Assert.Contains(
            SupplierDocumentService.ValidateDraft(Draft() with
            {
                Kind = SupplierDocumentKind.CreditNote,
                Settlement = PurchaseSettlementTerms.Cash,
                OriginalSupplierDocumentId = 3
            }),
            issue => issue.Message.Contains("cash settlement", StringComparison.Ordinal));
        Assert.Empty(SupplierDocumentService.ValidateDraft(Draft() with
        {
            Kind = SupplierDocumentKind.CreditNote,
            OriginalSupplierDocumentId = 3
        }));
    }

    [Fact]
    public async Task PostingRequiresAnApprovedWorkflowWhenTheGateBlocks()
    {
        var store = new RecordingStore();
        var service = new SupplierDocumentService(store, new FixedGate(false, "Pending approval."));

        var result = await service.PostAsync(Actor, 1, Post(), CancellationToken.None);

        Assert.Equal(SupplierDocumentOperationStatus.LifecycleConflict, result.Status);
        Assert.Equal(SupplierDocumentIssueCodes.ApprovalRequired, Assert.Single(result.Issues).Code);
        Assert.Equal("Pending approval.", result.Issues[0].Message);
        Assert.Equal(0, store.PostCalls);
    }

    [Fact]
    public async Task ApprovedOrUngatedDraftIsPostedAndAPostedDocumentSkipsTheGateForReplay()
    {
        var store = new RecordingStore();
        var service = new SupplierDocumentService(store, new FixedGate(true));

        var posted = await service.PostAsync(Actor, 1, Post(), CancellationToken.None);
        Assert.Equal(SupplierDocumentOperationStatus.Success, posted.Status);
        Assert.Equal(1, store.PostCalls);

        store.Status = SupplierDocumentStatus.Posted;
        var gated = new SupplierDocumentService(store, new FixedGate(false));
        var replay = await gated.PostAsync(Actor, 1, Post(), CancellationToken.None);
        Assert.Equal(SupplierDocumentOperationStatus.Success, replay.Status);
        Assert.Equal(2, store.PostCalls);
    }

    [Fact]
    public async Task PostingValidatesCommandIdentityAndExistence()
    {
        var store = new RecordingStore();
        var service = new SupplierDocumentService(store, new FixedGate(true));

        var invalid = await service.PostAsync(
            Actor,
            1,
            new PostSupplierDocumentCommand(Guid.Empty, default, TruncatedRowVersion),
            CancellationToken.None);
        Assert.Equal(SupplierDocumentOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(3, invalid.Issues.Count);

        var missing = await service.PostAsync(Actor, 404, Post(), CancellationToken.None);
        Assert.Equal(SupplierDocumentOperationStatus.NotFound, missing.Status);
        Assert.Equal(0, store.PostCalls);
    }

    [Fact]
    public async Task ReversalRequiresATrimmedReason()
    {
        var store = new RecordingStore();
        var service = new SupplierDocumentService(store, new FixedGate(true));

        var missingReason = await service.ReverseAsync(
            Actor,
            1,
            new ReverseSupplierDocumentCommand(Guid.NewGuid(), new DateOnly(2026, 12, 20), "  ", RowVersion),
            CancellationToken.None);
        Assert.Equal(SupplierDocumentOperationStatus.ValidationFailed, missingReason.Status);
        Assert.Equal(SupplierDocumentIssueCodes.ReversalReasonRequired, Assert.Single(missingReason.Issues).Code);

        var reversed = await service.ReverseAsync(
            Actor,
            1,
            new ReverseSupplierDocumentCommand(Guid.NewGuid(), new DateOnly(2026, 12, 20), "  Returned goods  ", RowVersion),
            CancellationToken.None);
        Assert.Equal(SupplierDocumentOperationStatus.Success, reversed.Status);
        Assert.Equal("Returned goods", store.LastReason);
    }

    [Fact]
    public async Task WorkflowGateAllowsPostingWhenNoPolicyIsConfigured()
    {
        var gate = new WorkflowSupplierDocumentApprovalGate(new WorkflowApprovalGate(new NoWorkflowPolicyStore()));

        var result = await gate.CheckPostingAsync(10, Snapshot(SupplierDocumentStatus.Draft), Actor.OccurredAtUtc, CancellationToken.None);

        Assert.True(result.IsAllowed);
    }

    [Fact]
    public void WorkflowBindingIsSensitiveToTheApprovedPayload()
    {
        var baseline = WorkflowSupplierDocumentApprovalGate.Binding(Snapshot(SupplierDocumentStatus.Draft));
        var changedAmount = WorkflowSupplierDocumentApprovalGate.Binding(Snapshot(SupplierDocumentStatus.Draft) with { GrossAmount = 116.001m });
        var changedAccount = WorkflowSupplierDocumentApprovalGate.Binding(Snapshot(SupplierDocumentStatus.Draft) with { SettlementAccountId = 99 });

        Assert.Equal(baseline, WorkflowSupplierDocumentApprovalGate.Binding(Snapshot(SupplierDocumentStatus.Draft)));
        Assert.NotEqual(baseline.PayloadHash, changedAmount.PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, changedAccount.PayloadHash);
    }

    private static CreateSupplierDocumentCommand Draft() =>
        new(
            7,
            SupplierDocumentKind.Invoice,
            PurchaseSettlementTerms.Credit,
            "INV-100",
            new DateOnly(2026, 12, 1),
            null,
            null,
            600,
            TaxPricingBasis.Exclusive,
            [new SupplierDocumentLineCommand(1, null, 400, 5, null, null, 100.000m, "Office supplies")]);

    private static PostSupplierDocumentCommand Post() =>
        new(Guid.Parse("6d1f2a7c-3b4e-4f50-8a61-7b8c9d0e0002"), new DateOnly(2026, 12, 10), RowVersion);

    private static SupplierDocumentSnapshot Snapshot(SupplierDocumentStatus status) =>
        new(
            1,
            7,
            SupplierDocumentKind.Invoice,
            PurchaseSettlementTerms.Credit,
            "INV-100",
            "INV100",
            new string('a', 64),
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 31),
            null,
            null,
            600,
            "JOD",
            116.000m,
            status,
            status == SupplierDocumentStatus.Draft ? null : 55,
            RowVersion);

    private sealed class FixedGate(bool allowed, string? message = null) : ISupplierDocumentApprovalGate
    {
        public Task<SupplierDocumentApprovalResult> CheckPostingAsync(
            long companyId,
            SupplierDocumentSnapshot document,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SupplierDocumentApprovalResult(allowed, message));
    }

    private sealed class RecordingStore : ISupplierDocumentStore
    {
        public int DraftCalls { get; private set; }

        public int PostCalls { get; private set; }

        public string? LastReason { get; private set; }

        public SupplierDocumentStatus Status { get; set; } = SupplierDocumentStatus.Draft;

        public Task<SupplierDocumentResult<SupplierDocumentSnapshot>> CreateDraftAsync(
            PurchasingActor actor,
            CreateSupplierDocumentCommand command,
            CancellationToken cancellationToken)
        {
            DraftCalls++;
            return Task.FromResult(new SupplierDocumentResult<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.Success,
                Snapshot(SupplierDocumentStatus.Draft),
                []));
        }

        public Task<SupplierDocumentSnapshot?> GetAsync(long companyId, long documentId, CancellationToken cancellationToken) =>
            Task.FromResult(documentId == 404 ? null : Snapshot(Status));

        public Task<IReadOnlyList<SupplierDocumentSnapshot>> ListAsync(long companyId, long? supplierPartyId, SupplierDocumentStatus? status, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SupplierDocumentSnapshot>>([]);

        public Task<SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
            PurchasingActor actor,
            long documentId,
            PostSupplierDocumentCommand command,
            CancellationToken cancellationToken)
        {
            PostCalls++;
            return Task.FromResult(new SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                SupplierDocumentOperationStatus.Success,
                new TaxDocumentPostOutcomeSnapshot(55, "TX-2026-000001", command.PostingDate, 116m, 116m, 100m, 16m, 116m, 1, actor.UserId, actor.OccurredAtUtc),
                []));
        }

        public Task<SupplierDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
            PurchasingActor actor,
            long documentId,
            ReverseSupplierDocumentCommand command,
            CancellationToken cancellationToken)
        {
            LastReason = command.Reason;
            return Task.FromResult(new SupplierDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                SupplierDocumentOperationStatus.Success,
                new TaxDocumentReversalOutcomeSnapshot(55, "TX-2026-000001", 56, "RX-2026-000001", command.PostingDate, 116m, 116m, 1, command.Reason, actor.UserId, actor.OccurredAtUtc),
                []));
        }
    }
}
