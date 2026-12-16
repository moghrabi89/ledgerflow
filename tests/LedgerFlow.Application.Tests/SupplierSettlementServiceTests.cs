using LedgerFlow.Application.Purchasing;
using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Application.Tests;

public sealed class SupplierSettlementServiceTests
{
    private static readonly PurchasingActor Actor = new(10, 20, Guid.Parse("2f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0001"), new DateTime(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc));
    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0, 3];
    private static readonly byte[] TruncatedRowVersion = [3];

    [Fact]
    public async Task ValidAllocationIsDelegatedToTheStore()
    {
        var store = new RecordingStore();
        var result = await new SupplierSettlementService(store).AllocateAsync(
            Actor,
            new AllocateSupplierSettlementCommand(
                Guid.Parse("2f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0010"),
                5,
                SupplierSettlementSourceKind.Payment,
                7,
                10m,
                new DateOnly(2026, 12, 12),
                RowVersion),
            CancellationToken.None);

        Assert.Equal(SupplierSettlementOperationStatus.Success, result.Status);
        Assert.Equal(1, store.AllocateCalls);
    }

    [Fact]
    public async Task InvalidAllocationIsRejectedBeforeTheStore()
    {
        var store = new RecordingStore();
        var result = await new SupplierSettlementService(store).AllocateAsync(
            Actor,
            new AllocateSupplierSettlementCommand(
                Guid.Empty,
                0,
                (SupplierSettlementSourceKind)9,
                0,
                0m,
                default,
                TruncatedRowVersion),
            CancellationToken.None);

        Assert.Equal(SupplierSettlementOperationStatus.ValidationFailed, result.Status);
        Assert.Equal(7, result.Issues.Count);
        Assert.Contains(result.Issues, issue => issue.Code == SupplierSettlementIssueCodes.ConcurrencyConflict);
        Assert.Equal(0, store.AllocateCalls);
    }

    [Fact]
    public async Task CreditNoteCannotSettleItself()
    {
        var result = await new SupplierSettlementService(new RecordingStore()).AllocateAsync(
            Actor,
            new AllocateSupplierSettlementCommand(
                Guid.Parse("2f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0011"),
                5,
                SupplierSettlementSourceKind.CreditNote,
                5,
                1m,
                new DateOnly(2026, 12, 12)),
            CancellationToken.None);

        Assert.Contains(result.Issues, issue => issue.Message.Contains("cannot settle itself", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReleaseRequiresIdentityDateAndRowVersion()
    {
        var store = new RecordingStore();
        var service = new SupplierSettlementService(store);

        var invalid = await service.ReleaseAsync(Actor, 0, new ReleaseSupplierAllocationCommand(default, TruncatedRowVersion), CancellationToken.None);
        Assert.Equal(SupplierSettlementOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(3, invalid.Issues.Count);
        Assert.Contains(invalid.Issues, issue => issue.Code == SupplierSettlementIssueCodes.ConcurrencyConflict);

        var valid = await service.ReleaseAsync(Actor, 4, new ReleaseSupplierAllocationCommand(new DateOnly(2026, 12, 15), RowVersion), CancellationToken.None);
        Assert.Equal(SupplierSettlementOperationStatus.Success, valid.Status);
        Assert.Equal(1, store.ReleaseCalls);
    }

    [Fact]
    public async Task AgingRequiresAnAsOfDate()
    {
        var service = new SupplierSettlementService(new RecordingStore());

        await Assert.ThrowsAsync<ArgumentException>(() => service.AgingAsync(10, new PayablesAgingQuery(default, null), CancellationToken.None));
        var report = await service.AgingAsync(10, new PayablesAgingQuery(new DateOnly(2026, 12, 31), null), CancellationToken.None);
        Assert.True(report.IsReconciled);
    }

    [Fact]
    public void ReportIsNotReconciledWhenAnyRowDiffers()
    {
        var totals = new PayablesAgingTotals(0m, 0m, 0m, 0m, 0m);
        var row = new PayablesAgingRow(1, "S-1", "Supplier", totals, 0m, 0m, 0m, 5m, 5m, []);
        var offsetting = row with { SupplierPartyId = 2, LedgerBalance = -5m, Difference = -5m };

        Assert.False(new PayablesAgingReport(new DateOnly(2026, 12, 31), totals, 0m, 0m, 0m, 0m, 0m, [row, offsetting]).IsReconciled);
    }

    private sealed class RecordingStore : ISupplierSettlementStore
    {
        public int AllocateCalls { get; private set; }

        public int ReleaseCalls { get; private set; }

        public Task<SupplierSettlementResult<SupplierAllocationSnapshot>> AllocateAsync(
            PurchasingActor actor,
            AllocateSupplierSettlementCommand command,
            CancellationToken cancellationToken)
        {
            AllocateCalls++;
            return Task.FromResult(Success(command.SupplierDocumentId));
        }

        public Task<SupplierSettlementResult<SupplierAllocationSnapshot>> ReleaseAsync(
            PurchasingActor actor,
            long allocationId,
            ReleaseSupplierAllocationCommand command,
            CancellationToken cancellationToken)
        {
            ReleaseCalls++;
            return Task.FromResult(Success(allocationId));
        }

        public Task<PayablesAgingReport> AgingAsync(long companyId, PayablesAgingQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new PayablesAgingReport(query.AsOfDate, new PayablesAgingTotals(0m, 0m, 0m, 0m, 0m), 0m, 0m, 0m, 0m, 0m, []));

        private static SupplierSettlementResult<SupplierAllocationSnapshot> Success(long id) =>
            new(
                SupplierSettlementOperationStatus.Success,
                new SupplierAllocationSnapshot(id, 1, 5, SupplierSettlementSourceKind.Payment, 7, null, 10m, new DateOnly(2026, 12, 12), SupplierAllocationStatus.Active, null, RowVersion),
                []);
    }
}
