using LedgerFlow.Application.Sales;
using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Application.Tests;

public sealed class CustomerSettlementServiceTests
{
    private static readonly SalesActor Actor = new(
        10,
        20,
        Guid.Parse("4f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0001"),
        new DateTime(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc));

    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0, 3];
    private static readonly byte[] TruncatedRowVersion = [3];

    [Fact]
    public async Task ValidAllocationIsDelegatedToTheStore()
    {
        var store = new RecordingStore();
        var result = await new CustomerSettlementService(store).AllocateAsync(
            Actor,
            new AllocateCustomerSettlementCommand(
                Guid.Parse("4f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0010"),
                5,
                CustomerSettlementSourceKind.ReceiptVoucher,
                7,
                10m,
                new DateOnly(2026, 12, 12),
                RowVersion),
            CancellationToken.None);

        Assert.Equal(CustomerSettlementOperationStatus.Success, result.Status);
        Assert.Equal(1, store.AllocateCalls);
    }

    [Fact]
    public async Task InvalidAllocationIsRejectedBeforeTheStore()
    {
        var store = new RecordingStore();
        var result = await new CustomerSettlementService(store).AllocateAsync(
            Actor,
            new AllocateCustomerSettlementCommand(
                Guid.Empty,
                0,
                (CustomerSettlementSourceKind)9,
                0,
                0m,
                default,
                TruncatedRowVersion),
            CancellationToken.None);

        Assert.Equal(CustomerSettlementOperationStatus.ValidationFailed, result.Status);
        Assert.Equal(7, result.Issues.Count);
        Assert.Contains(result.Issues, issue => issue.Code == CustomerSettlementIssueCodes.ConcurrencyConflict);
        Assert.Equal(0, store.AllocateCalls);
    }

    [Theory]
    [InlineData(CustomerSettlementSourceKind.CreditNote)]
    [InlineData(CustomerSettlementSourceKind.SalesReturn)]
    public async Task CreditDocumentCannotSettleItself(CustomerSettlementSourceKind sourceKind)
    {
        var result = await new CustomerSettlementService(new RecordingStore()).AllocateAsync(
            Actor,
            new AllocateCustomerSettlementCommand(
                Guid.Parse("4f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0011"),
                5,
                sourceKind,
                5,
                1m,
                new DateOnly(2026, 12, 12)),
            CancellationToken.None);

        Assert.Equal(CustomerSettlementOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("cannot settle itself", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReleaseRequiresIdentityReasonAndRowVersion()
    {
        var store = new RecordingStore();
        var service = new CustomerSettlementService(store);

        var invalid = await service.ReleaseAsync(
            Actor,
            0,
            new ReleaseCustomerSettlementCommand("   ", TruncatedRowVersion),
            CancellationToken.None);
        Assert.Equal(CustomerSettlementOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(3, invalid.Issues.Count);
        Assert.Contains(invalid.Issues, issue => issue.Code == CustomerSettlementIssueCodes.ConcurrencyConflict);
        Assert.Equal(0, store.ReleaseCalls);

        var valid = await service.ReleaseAsync(
            Actor,
            4,
            new ReleaseCustomerSettlementCommand("Applied to wrong invoice", RowVersion),
            CancellationToken.None);
        Assert.Equal(CustomerSettlementOperationStatus.Success, valid.Status);
        Assert.Equal(1, store.ReleaseCalls);
    }

    [Fact]
    public async Task AgingRequiresAnAsOfDate()
    {
        var service = new CustomerSettlementService(new RecordingStore());

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetAgingAsync(10, new ReceivablesAgingQuery(default, null), CancellationToken.None));
        var report = await service.GetAgingAsync(10, new ReceivablesAgingQuery(new DateOnly(2026, 12, 31), null), CancellationToken.None);
        Assert.True(report.IsReconciled);
    }

    [Fact]
    public void ReportIsNotReconciledWhenAnyRowDiffers()
    {
        var totals = new ReceivablesAgingTotals(0m, 0m, 0m, 0m, 0m);
        var row = new ReceivablesAgingRow(1, "C-1", "Customer", totals, 0m, 0m, 0m, 5m, -5m, []);
        var offsetting = row with { CustomerPartyId = 2, LedgerBalance = -5m, Difference = 5m };

        Assert.False(new ReceivablesAgingReport(new DateOnly(2026, 12, 31), totals, 0m, 0m, 0m, 0m, 0m, [row, offsetting]).IsReconciled);
        Assert.False(new ReceivablesAgingReport(new DateOnly(2026, 12, 31), totals, 0m, 0m, 0m, 10m, -10m, []).IsReconciled);
        Assert.True(new ReceivablesAgingReport(new DateOnly(2026, 12, 31), totals, 0m, 0m, 0m, 0m, 0m, [row with { LedgerBalance = 0m, Difference = 0m }]).IsReconciled);
    }

    [Fact]
    public async Task AllocateAllowsReceiptAndAdvanceWithMatchingIdsAndNullRowVersionAndRejectsNegativeAmount()
    {
        var store = new RecordingStore();
        var service = new CustomerSettlementService(store);

        var receiptResult = await service.AllocateAsync(
            Actor,
            new AllocateCustomerSettlementCommand(
                Guid.Parse("4f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0012"),
                5,
                CustomerSettlementSourceKind.ReceiptVoucher,
                5,
                25m,
                new DateOnly(2026, 12, 12),
                null),
            CancellationToken.None);
        Assert.Equal(CustomerSettlementOperationStatus.Success, receiptResult.Status);

        var advanceResult = await service.AllocateAsync(
            Actor,
            new AllocateCustomerSettlementCommand(
                Guid.Parse("4f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0013"),
                5,
                CustomerSettlementSourceKind.CustomerAdvance,
                5,
                25m,
                new DateOnly(2026, 12, 12),
                null),
            CancellationToken.None);
        Assert.Equal(CustomerSettlementOperationStatus.Success, advanceResult.Status);
        Assert.Equal(2, store.AllocateCalls);

        var negativeAmount = await service.AllocateAsync(
            Actor,
            new AllocateCustomerSettlementCommand(
                Guid.Parse("4f8e6a1c-5b3d-4e7f-9a0b-1c2d3e4f0014"),
                5,
                CustomerSettlementSourceKind.CreditNote,
                8,
                -5m,
                new DateOnly(2026, 12, 12)),
            CancellationToken.None);
        Assert.Equal(CustomerSettlementOperationStatus.ValidationFailed, negativeAmount.Status);
        Assert.Contains(negativeAmount.Issues, issue => issue.Message.Contains("greater than zero", StringComparison.Ordinal));
        Assert.Equal(2, store.AllocateCalls);
    }

    [Fact]
    public async Task AgingRejectsNullQueryAndReleaseRejectsNullRowVersion()
    {
        var store = new RecordingStore();
        var service = new CustomerSettlementService(store);

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.GetAgingAsync(10, null!, CancellationToken.None));

        var invalidRelease = await service.ReleaseAsync(
            Actor,
            -1,
            new ReleaseCustomerSettlementCommand(string.Empty, null!),
            CancellationToken.None);
        Assert.Equal(CustomerSettlementOperationStatus.ValidationFailed, invalidRelease.Status);
        Assert.Equal(3, invalidRelease.Issues.Count);
        Assert.Equal(0, store.ReleaseCalls);
    }

    private sealed class RecordingStore : ICustomerSettlementStore
    {
        public int AllocateCalls { get; private set; }

        public int ReleaseCalls { get; private set; }

        public Task<CustomerSettlementResult<CustomerAllocationSnapshot>> AllocateAsync(
            SalesActor actor,
            AllocateCustomerSettlementCommand command,
            CancellationToken cancellationToken)
        {
            AllocateCalls++;
            return Task.FromResult(Success(command.TargetCustomerDocumentId));
        }

        public Task<CustomerSettlementResult<CustomerAllocationSnapshot>> ReleaseAsync(
            SalesActor actor,
            long allocationId,
            ReleaseCustomerSettlementCommand command,
            CancellationToken cancellationToken)
        {
            ReleaseCalls++;
            return Task.FromResult(Success(allocationId));
        }

        public Task<ReceivablesAgingReport> GetAgingAsync(
            long companyId,
            ReceivablesAgingQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ReceivablesAgingReport(
                query.AsOfDate,
                new ReceivablesAgingTotals(0m, 0m, 0m, 0m, 0m),
                0m,
                0m,
                0m,
                0m,
                0m,
                []));

        private static CustomerSettlementResult<CustomerAllocationSnapshot> Success(long id) =>
            new(
                CustomerSettlementOperationStatus.Success,
                new CustomerAllocationSnapshot(
                    id,
                    1,
                    5,
                    CustomerSettlementSourceKind.ReceiptVoucher,
                    7,
                    null,
                    10m,
                    new DateOnly(2026, 12, 12),
                    CustomerAllocationStatus.Active,
                    null,
                    RowVersion),
                []);
    }
}
