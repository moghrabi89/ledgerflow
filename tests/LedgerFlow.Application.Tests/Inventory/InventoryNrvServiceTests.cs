using LedgerFlow.Application.Inventory;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Application.Tests.Inventory;

public sealed class InventoryNrvServiceTests
{
    private const long CompanyId = 301;
    private const long UserId = 41;
    private const long ItemId = 1001;
    private const long WarehouseId = 2001;
    private const long ContraInventoryAccountId = 1390;
    private const long ExpenseOrRecoveryAccountId = 5190;
    private const byte JodCurrencyScale = 3;

    private static readonly InventoryActor FullAccessActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.InventoryView,
            PermissionKeys.InventoryManage,
            PermissionKeys.InventoryTransact,
            PermissionKeys.InventoryAdjust
        },
        "NRV-TEST-HOST");

    private static readonly InventoryActor ViewOnlyActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.InventoryView
        },
        "NRV-TEST-HOST");

    private static readonly InventoryActor NoPermissionsActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal),
        "NRV-TEST-HOST");

    [Fact]
    public async Task PostAdjustmentWhenNrvBelowCostPostsWriteDownAndIsIdempotentOnCommandId()
    {
        var store = new InMemoryInventoryNrvStore(
            quantityOnHand: 100m,
            historicalUnitCost: 10.000m,
            currencyScale: JodCurrencyScale);
        var service = new InventoryNrvService(store);
        var commandId = Guid.NewGuid();

        var command = new PostInventoryNrvAdjustmentCommand(
            CommandId: commandId,
            InventoryItemId: ItemId,
            WarehouseId: WarehouseId,
            AdjustmentDate: new DateOnly(2026, 6, 30),
            EstimatedSellingPricePerUnit: 8.500m,
            EstimatedCompletionCostPerUnit: 0.500m,
            EstimatedSellingCostPerUnit: 0.500m,
            ContraInventoryAccountId: ContraInventoryAccountId,
            ExpenseOrRecoveryAccountId: ExpenseOrRecoveryAccountId,
            Notes: "Q2 NRV write-down");

        // NRV per unit = 8.500 - 0.500 - 0.500 = 7.500; Total NRV = 750.000; Cost = 1000.000 -> WriteDown = 250.000
        var posted = await service.PostAdjustmentAsync(FullAccessActor, command, CancellationToken.None);

        Assert.NotNull(posted);
        Assert.Equal(InventoryNrvAdjustmentKind.WriteDown, posted.Kind);
        Assert.Equal(100m, posted.QuantityOnHand);
        Assert.Equal(10.000m, posted.HistoricalUnitCost);
        Assert.Equal(7.500m, posted.NetRealizableValuePerUnit);
        Assert.Equal(250.000m, posted.AdjustmentAmount);
        Assert.Equal(250.000m, posted.CumulativeWriteDownAfter);
        Assert.Equal(InventoryNrvAdjustmentStatus.Posted, posted.Status);
        Assert.True(posted.JournalEntryId > 0);
        Assert.Null(posted.ReversalJournalEntryId);
        Assert.Equal(1, store.PostCallCount);

        // Idempotent retry with the same CommandId returns the existing adjustment without re-posting
        var retry = await service.PostAdjustmentAsync(FullAccessActor, command, CancellationToken.None);
        Assert.NotNull(retry);
        Assert.Equal(posted.Id, retry.Id);
        Assert.Equal(posted.AdjustmentNo, retry.AdjustmentNo);
        Assert.Equal(1, store.PostCallCount);
    }

    [Fact]
    public async Task PostAdjustmentWhenNrvRecoversAfterWriteDownPostsIas233ReversalCappedAtHistoricalCost()
    {
        var store = new InMemoryInventoryNrvStore(
            quantityOnHand: 50m,
            historicalUnitCost: 20.000m,
            currencyScale: JodCurrencyScale);
        var service = new InventoryNrvService(store);

        // Step 1: Write down from 1000.000 (50 * 20) to 700.000 (50 * 14) -> WriteDown = 300.000
        var writeDown = await service.PostAdjustmentAsync(
            FullAccessActor,
            new PostInventoryNrvAdjustmentCommand(
                Guid.NewGuid(),
                ItemId,
                WarehouseId,
                new DateOnly(2026, 3, 31),
                EstimatedSellingPricePerUnit: 16.000m,
                EstimatedCompletionCostPerUnit: 1.000m,
                EstimatedSellingCostPerUnit: 1.000m,
                ContraInventoryAccountId,
                ExpenseOrRecoveryAccountId,
                "Q1 write-down"),
            CancellationToken.None);

        Assert.NotNull(writeDown);
        Assert.Equal(InventoryNrvAdjustmentKind.WriteDown, writeDown.Kind);
        Assert.Equal(300.000m, writeDown.AdjustmentAmount);
        Assert.Equal(300.000m, writeDown.CumulativeWriteDownAfter);

        // Step 2: NRV recovers to 25.000/unit (above historical cost 20.000/unit)
        // IAS 2.33 caps reversal at prior cumulative write-down (300.000), bringing cumulative write-down back to 0.000
        var reversal = await service.PostAdjustmentAsync(
            FullAccessActor,
            new PostInventoryNrvAdjustmentCommand(
                Guid.NewGuid(),
                ItemId,
                WarehouseId,
                new DateOnly(2026, 6, 30),
                EstimatedSellingPricePerUnit: 26.000m,
                EstimatedCompletionCostPerUnit: 0.500m,
                EstimatedSellingCostPerUnit: 0.500m,
                ContraInventoryAccountId,
                ExpenseOrRecoveryAccountId,
                "Q2 IAS 2.33 recovery"),
            CancellationToken.None);

        Assert.NotNull(reversal);
        Assert.Equal(InventoryNrvAdjustmentKind.Reversal, reversal.Kind);
        Assert.Equal(25.000m, reversal.NetRealizableValuePerUnit);
        Assert.Equal(300.000m, reversal.AdjustmentAmount);
        Assert.Equal(0.000m, reversal.CumulativeWriteDownAfter);
        Assert.Equal(InventoryNrvAdjustmentStatus.Posted, reversal.Status);
    }

    [Fact]
    public async Task PostAdjustmentWhenNrvGreaterOrEqualToCostWithNoPriorWriteDownReturnsNullNoOp()
    {
        var store = new InMemoryInventoryNrvStore(
            quantityOnHand: 40m,
            historicalUnitCost: 12.000m,
            currencyScale: JodCurrencyScale);
        var service = new InventoryNrvService(store);

        var result = await service.PostAdjustmentAsync(
            FullAccessActor,
            new PostInventoryNrvAdjustmentCommand(
                Guid.NewGuid(),
                ItemId,
                WarehouseId,
                new DateOnly(2026, 6, 30),
                EstimatedSellingPricePerUnit: 15.000m,
                EstimatedCompletionCostPerUnit: 1.000m,
                EstimatedSellingCostPerUnit: 1.000m,
                ContraInventoryAccountId,
                ExpenseOrRecoveryAccountId,
                "NRV exceeds cost"),
            CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, store.PostCallCount);
        Assert.Empty(await service.ListAdjustmentsAsync(ViewOnlyActor, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task ReverseAdjustmentReversesPostedAdjustmentAndRejectsSecondReversal()
    {
        var store = new InMemoryInventoryNrvStore(
            quantityOnHand: 25m,
            historicalUnitCost: 10.000m,
            currencyScale: JodCurrencyScale);
        var service = new InventoryNrvService(store);

        var posted = await service.PostAdjustmentAsync(
            FullAccessActor,
            new PostInventoryNrvAdjustmentCommand(
                Guid.NewGuid(),
                ItemId,
                WarehouseId,
                new DateOnly(2026, 5, 31),
                EstimatedSellingPricePerUnit: 8.000m,
                EstimatedCompletionCostPerUnit: 0m,
                EstimatedSellingCostPerUnit: 0m,
                ContraInventoryAccountId,
                ExpenseOrRecoveryAccountId,
                "Initial write-down"),
            CancellationToken.None);

        Assert.NotNull(posted);

        var reversed = await service.ReverseAdjustmentAsync(
            FullAccessActor,
            new ReverseInventoryNrvAdjustmentCommand(
                posted.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 6, 1),
                "Entered against wrong warehouse"),
            CancellationToken.None);

        Assert.Equal(InventoryNrvAdjustmentStatus.Reversed, reversed.Status);
        Assert.NotNull(reversed.ReversalJournalEntryId);
        Assert.NotEqual(reversed.JournalEntryId, reversed.ReversalJournalEntryId);
        Assert.Equal(UserId, reversed.ReversedByUserId);
        Assert.NotNull(reversed.ReversedAtUtc);

        var doubleReverseEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ReverseAdjustmentAsync(
                FullAccessActor,
                new ReverseInventoryNrvAdjustmentCommand(
                    posted.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 2),
                    "Attempt second reversal"),
                CancellationToken.None));
        Assert.Equal(InventoryNrvService.AdjustmentAlreadyReversedErrorCode, doubleReverseEx.ErrorCode);
    }

    [Fact]
    public async Task ListAdjustmentsEnforcesPermissionAndFiltersByItemAndWarehouse()
    {
        var store = new InMemoryInventoryNrvStore(
            quantityOnHand: 10m,
            historicalUnitCost: 10.000m,
            currencyScale: JodCurrencyScale);
        var service = new InventoryNrvService(store);

        await service.PostAdjustmentAsync(
            FullAccessActor,
            new PostInventoryNrvAdjustmentCommand(
                Guid.NewGuid(),
                ItemId,
                WarehouseId,
                new DateOnly(2026, 4, 30),
                EstimatedSellingPricePerUnit: 7.000m,
                EstimatedCompletionCostPerUnit: 0m,
                EstimatedSellingCostPerUnit: 0m,
                ContraInventoryAccountId,
                ExpenseOrRecoveryAccountId,
                null),
            CancellationToken.None);

        var matching = await service.ListAdjustmentsAsync(
            ViewOnlyActor,
            ItemId,
            WarehouseId,
            CancellationToken.None);
        Assert.Single(matching);

        var nonMatching = await service.ListAdjustmentsAsync(
            ViewOnlyActor,
            ItemId + 1,
            WarehouseId,
            CancellationToken.None);
        Assert.Empty(nonMatching);

        var deniedEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ListAdjustmentsAsync(NoPermissionsActor, null, null, CancellationToken.None));
        Assert.Equal(InventoryService.PermissionDeniedErrorCode, deniedEx.ErrorCode);
    }

    [Fact]
    public async Task ValidationAndAuthorizationErrorsFailClosedWithExpectedErrorCodes()
    {
        var store = new InMemoryInventoryNrvStore(
            quantityOnHand: 10m,
            historicalUnitCost: 10.000m,
            currencyScale: JodCurrencyScale);
        var service = new InventoryNrvService(store);

        // Missing Inventory.Adjust permission
        var permEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostAdjustmentAsync(
                ViewOnlyActor,
                new PostInventoryNrvAdjustmentCommand(
                    Guid.NewGuid(),
                    ItemId,
                    WarehouseId,
                    new DateOnly(2026, 6, 30),
                    5m,
                    0m,
                    0m,
                    ContraInventoryAccountId,
                    ExpenseOrRecoveryAccountId,
                    null),
                CancellationToken.None));
        Assert.Equal(InventoryService.PermissionDeniedErrorCode, permEx.ErrorCode);

        // Empty CommandId
        var emptyCmdEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostAdjustmentAsync(
                FullAccessActor,
                new PostInventoryNrvAdjustmentCommand(
                    Guid.Empty,
                    ItemId,
                    WarehouseId,
                    new DateOnly(2026, 6, 30),
                    5m,
                    0m,
                    0m,
                    ContraInventoryAccountId,
                    ExpenseOrRecoveryAccountId,
                    null),
                CancellationToken.None));
        Assert.Equal(InventoryService.InvalidCommandErrorCode, emptyCmdEx.ErrorCode);

        // Duplicate contra and expense/recovery account
        var dupAcctEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostAdjustmentAsync(
                FullAccessActor,
                new PostInventoryNrvAdjustmentCommand(
                    Guid.NewGuid(),
                    ItemId,
                    WarehouseId,
                    new DateOnly(2026, 6, 30),
                    5m,
                    0m,
                    0m,
                    ContraInventoryAccountId,
                    ContraInventoryAccountId,
                    null),
                CancellationToken.None));
        Assert.Equal(InventoryNrvService.DuplicateAccountErrorCode, dupAcctEx.ErrorCode);

        // Negative selling price
        var negPriceEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostAdjustmentAsync(
                FullAccessActor,
                new PostInventoryNrvAdjustmentCommand(
                    Guid.NewGuid(),
                    ItemId,
                    WarehouseId,
                    new DateOnly(2026, 6, 30),
                    -1m,
                    0m,
                    0m,
                    ContraInventoryAccountId,
                    ExpenseOrRecoveryAccountId,
                    null),
                CancellationToken.None));
        Assert.Equal(InventoryNrvEngine.InvalidNrvInputErrorCode, negPriceEx.ErrorCode);

        // Missing stock balance
        var missingBalanceEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostAdjustmentAsync(
                FullAccessActor,
                new PostInventoryNrvAdjustmentCommand(
                    Guid.NewGuid(),
                    ItemId + 99,
                    WarehouseId,
                    new DateOnly(2026, 6, 30),
                    5m,
                    0m,
                    0m,
                    ContraInventoryAccountId,
                    ExpenseOrRecoveryAccountId,
                    null),
                CancellationToken.None));
        Assert.Equal(InventoryNrvService.StockBalanceNotFoundErrorCode, missingBalanceEx.ErrorCode);

        // Empty reversal reason
        var emptyReasonEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ReverseAdjustmentAsync(
                FullAccessActor,
                new ReverseInventoryNrvAdjustmentCommand(
                    1,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 30),
                    "   "),
                CancellationToken.None));
        Assert.Equal(InventoryService.InvalidCommandErrorCode, emptyReasonEx.ErrorCode);
    }

    private sealed class InMemoryInventoryNrvStore(
        decimal quantityOnHand,
        decimal historicalUnitCost,
        byte currencyScale) : IInventoryNrvStore
    {
        private readonly List<InventoryNrvAdjustment> _adjustments = [];
        private long _nextAdjustmentId = 1;
        private long _nextJournalId = 5000;

        public int PostCallCount { get; private set; }

        public Task<IReadOnlyList<InventoryNrvAdjustment>> ListAdjustmentsAsync(
            long companyId,
            long? itemId,
            long? warehouseId,
            CancellationToken cancellationToken)
        {
            IEnumerable<InventoryNrvAdjustment> query = _adjustments.Where(x => x.CompanyId == companyId);
            if (itemId.HasValue)
            {
                query = query.Where(x => x.InventoryItemId == itemId.Value);
            }

            if (warehouseId.HasValue)
            {
                query = query.Where(x => x.WarehouseId == warehouseId.Value);
            }

            IReadOnlyList<InventoryNrvAdjustment> result = query
                .OrderByDescending(x => x.AdjustmentDate)
                .ThenByDescending(x => x.Id)
                .ToArray();
            return Task.FromResult(result);
        }

        public Task<InventoryNrvAdjustment?> FindByCommandIdAsync(
            long companyId,
            Guid commandId,
            CancellationToken cancellationToken)
        {
            var found = _adjustments.SingleOrDefault(x => x.CompanyId == companyId && x.CommandId == commandId);
            return Task.FromResult(found);
        }

        public Task<InventoryNrvAssessmentContext?> GetAssessmentContextAsync(
            long companyId,
            long itemId,
            long warehouseId,
            CancellationToken cancellationToken)
        {
            if (companyId != CompanyId || itemId != ItemId || warehouseId != WarehouseId)
            {
                return Task.FromResult<InventoryNrvAssessmentContext?>(null);
            }

            var priorWriteDown = ComputePriorCumulativeWriteDown(companyId, itemId, warehouseId);
            return Task.FromResult<InventoryNrvAssessmentContext?>(new InventoryNrvAssessmentContext(
                companyId,
                currencyScale,
                itemId,
                warehouseId,
                quantityOnHand,
                historicalUnitCost,
                priorWriteDown));
        }

        public Task<InventoryNrvAdjustment?> PostAdjustmentAsync(
            InventoryNrvPostRequest request,
            CancellationToken cancellationToken)
        {
            PostCallCount++;

            var existing = _adjustments.SingleOrDefault(x =>
                x.CompanyId == request.CompanyId && x.CommandId == request.CommandId);
            if (existing is not null)
            {
                return Task.FromResult<InventoryNrvAdjustment?>(existing);
            }

            var priorWriteDown = ComputePriorCumulativeWriteDown(
                request.CompanyId,
                request.InventoryItemId,
                request.WarehouseId);

            var assessment = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
                quantityOnHand,
                historicalUnitCost,
                priorWriteDown,
                request.EstimatedSellingPricePerUnit,
                request.EstimatedCompletionCostPerUnit,
                request.EstimatedSellingCostPerUnit,
                currencyScale));

            if (!assessment.RequiresPosting || !assessment.Kind.HasValue)
            {
                return Task.FromResult<InventoryNrvAdjustment?>(null);
            }

            var id = _nextAdjustmentId++;
            var adjustment = new InventoryNrvAdjustment
            {
                Id = id,
                CompanyId = request.CompanyId,
                InventoryItemId = request.InventoryItemId,
                WarehouseId = request.WarehouseId,
                AdjustmentNo = $"NRV-2026-{id:D6}",
                AdjustmentDate = request.AdjustmentDate,
                Kind = (byte)assessment.Kind.Value,
                QuantityOnHand = assessment.QuantityOnHand,
                HistoricalUnitCost = assessment.HistoricalUnitCost,
                NetRealizableValuePerUnit = assessment.NetRealizableValuePerUnit,
                AdjustmentAmount = assessment.AdjustmentAmount,
                CumulativeWriteDownAfter = assessment.NewCumulativeWriteDown,
                ContraInventoryAccountId = request.ContraInventoryAccountId,
                ExpenseOrRecoveryAccountId = request.ExpenseOrRecoveryAccountId,
                JournalEntryId = _nextJournalId++,
                Status = (byte)InventoryNrvAdjustmentStatus.Posted,
                ReversalJournalEntryId = null,
                CommandId = request.CommandId,
                Notes = request.Notes,
                CreatedByUserId = request.UserId,
                CreatedAtUtc = request.OccurredAtUtc,
                RowVersion = [0, 0, 0, 0, 0, 0, 0, (byte)id]
            };

            _adjustments.Add(adjustment);
            return Task.FromResult<InventoryNrvAdjustment?>(adjustment);
        }

        public Task<InventoryNrvAdjustment> ReverseAdjustmentAsync(
            InventoryNrvReverseRequest request,
            CancellationToken cancellationToken)
        {
            var adjustment = _adjustments.SingleOrDefault(x =>
                x.CompanyId == request.CompanyId && x.Id == request.AdjustmentId);
            if (adjustment is null)
            {
                throw new InventoryDomainException(
                    InventoryNrvService.AdjustmentNotFoundErrorCode,
                    $"Inventory NRV adjustment {request.AdjustmentId} was not found.");
            }

            if (adjustment.Status != (byte)InventoryNrvAdjustmentStatus.Posted)
            {
                throw new InventoryDomainException(
                    InventoryNrvService.AdjustmentAlreadyReversedErrorCode,
                    $"Inventory NRV adjustment '{adjustment.AdjustmentNo}' is already reversed.");
            }

            adjustment.Status = (byte)InventoryNrvAdjustmentStatus.Reversed;
            adjustment.ReversalJournalEntryId = _nextJournalId++;
            adjustment.ReversedByUserId = request.UserId;
            adjustment.ReversedAtUtc = request.OccurredAtUtc;
            adjustment.RowVersion = [0, 0, 0, 0, 0, 0, 1, (byte)adjustment.Id];

            return Task.FromResult(adjustment);
        }

        private decimal ComputePriorCumulativeWriteDown(long companyId, long itemId, long warehouseId)
        {
            var cumulative = 0m;
            foreach (var row in _adjustments.Where(x =>
                x.CompanyId == companyId &&
                x.InventoryItemId == itemId &&
                x.WarehouseId == warehouseId &&
                x.Status == (byte)InventoryNrvAdjustmentStatus.Posted))
            {
                cumulative += row.Kind == (byte)InventoryNrvAdjustmentKind.WriteDown
                    ? row.AdjustmentAmount
                    : -row.AdjustmentAmount;
            }

            return CurrencyRules.RoundMonetary(Math.Max(0m, cumulative), currencyScale);
        }
    }
}
