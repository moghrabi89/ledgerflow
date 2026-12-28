using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.Inventory;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests.Inventory;

public sealed class InventoryMandatoryScenariosTests
{
    private const long CompanyId = 201;
    private const long UserId = 29;
    private const string ClientMachine = "INVENTORY-TEST-WORKSTATION";

    private const long InventoryAssetGlId = 1301;
    private const long CogsGlId = 5101;
    private const long VarianceGlId = 5102;
    private const long GrniGlId = 2105;
    private const long ApVendorGlId = 2101;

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
        ClientMachine);

    private static readonly InventoryActor ViewOnlyActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.InventoryView
        },
        ClientMachine);

    private static readonly InventoryActor ManageOnlyActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.InventoryView,
            PermissionKeys.InventoryManage
        },
        ClientMachine);

    private static readonly InventoryActor TransactWithoutAdjustActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.InventoryView,
            PermissionKeys.InventoryManage,
            PermissionKeys.InventoryTransact
        },
        ClientMachine);

    private static readonly InventoryActor NoPermissionsActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal),
        ClientMachine);

    [Fact]
    public async Task NegativeStockPolicyBlocksOverIssueByDefaultAndPermitsWhenExplicitlyEnabled()
    {
        var (store, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-NEG", "Negative Stock Policy Warehouse");
        var item = await CreateItemAsync(service, "SKU-NEG-01", "Policy Widget", "PCS");

        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 2, 1),
                Quantity: 5m,
                UomCode: "PCS",
                UnitCost: 10.000m,
                CurrencyCode: "JOD",
                ExchangeRate: 1m,
                LandedCostBase: 0m,
                OffsetAccountId: GrniGlId,
                BatchOrSerialNumber: null,
                ExpiryDate: null,
                GoodsReceiptLineId: null,
                SupplierDocumentLineId: null,
                Description: "Initial receipt"),
            CancellationToken.None);

        // Default policy disallows negative stock
        var blockedEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostIssueAsync(
                FullAccessActor,
                new PostStockIssueCommand(
                    Guid.NewGuid(),
                    warehouse.Id,
                    item.Id,
                    new DateOnly(2026, 2, 2),
                    Quantity: 8m,
                    UomCode: "PCS",
                    CustomerDocumentLineId: null,
                    BatchOrSerialNumber: null,
                    Description: "Over-issue under default policy"),
                CancellationToken.None));
        Assert.Equal(InventoryCostingEngine.NegativeStockBlockedErrorCode, blockedEx.ErrorCode);

        var balanceAfterBlock = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(balanceAfterBlock);
        Assert.Equal(5m, balanceAfterBlock.QuantityOnHand);
        Assert.Equal(50.000m, balanceAfterBlock.TotalCostValue);

        // Explicit policy with AllowNegativeStock = true effective strictly after last movement date
        var policy = await service.SetValuationPolicyAsync(
            FullAccessActor,
            new SetValuationPolicyCommand(
                new DateOnly(2026, 2, 5),
                InventoryValuationMethod.WeightedAverage,
                AllowNegativeStock: true,
                Notes: "Permit controlled negative stock for backorder dispatch"),
            CancellationToken.None);
        Assert.True(policy.AllowNegativeStock);

        var permittedIssue = await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 2, 6),
                Quantity: 8m,
                UomCode: "PCS",
                CustomerDocumentLineId: null,
                BatchOrSerialNumber: null,
                Description: "Permitted over-issue under explicit policy"),
            CancellationToken.None);

        Assert.Equal(8m, permittedIssue.QuantityBaseUom);
        Assert.Equal(80.000m, permittedIssue.TotalCostBase);

        var balanceAfterAllow = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(balanceAfterAllow);
        Assert.Equal(-3m, balanceAfterAllow.QuantityOnHand);
        Assert.Equal(-30.000m, balanceAfterAllow.TotalCostValue);
    }

    [Fact]
    public async Task ConcurrentIssuesAgainstFiniteStockNeverProduceNegativeStockAndBoundExactQuantity()
    {
        var (store, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-CONC", "Concurrency Warehouse");
        var item = await CreateItemAsync(service, "SKU-CONC-01", "Scarce Component", "PCS");

        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 3, 1),
                Quantity: 10m,
                UomCode: "PCS",
                UnitCost: 12.500m,
                CurrencyCode: "JOD",
                ExchangeRate: 1m,
                LandedCostBase: 0m,
                OffsetAccountId: GrniGlId,
                BatchOrSerialNumber: null,
                ExpiryDate: null,
                GoodsReceiptLineId: null,
                SupplierDocumentLineId: null,
                Description: "Finite opening stock of 10 units"),
            CancellationToken.None);

        const int totalCallers = 25;
        var tasks = Enumerable.Range(1, totalCallers)
            .Select(async callerIndex =>
            {
                try
                {
                    var entry = await service.PostIssueAsync(
                        FullAccessActor,
                        new PostStockIssueCommand(
                            Guid.NewGuid(),
                            warehouse.Id,
                            item.Id,
                            new DateOnly(2026, 3, 2),
                            Quantity: 1m,
                            UomCode: "PCS",
                            CustomerDocumentLineId: callerIndex,
                            BatchOrSerialNumber: null,
                            Description: $"Concurrent issue caller {callerIndex}"),
                        CancellationToken.None);
                    return (Succeeded: true, ErrorCode: (string?)null, Entry: (StockLedgerEntryView?)entry);
                }
                catch (InventoryDomainException ex)
                {
                    return (Succeeded: false, ErrorCode: (string?)ex.ErrorCode, Entry: (StockLedgerEntryView?)null);
                }
            })
            .ToArray();

        var results = await Task.WhenAll(tasks);

        var succeeded = results.Where(r => r.Succeeded).ToArray();
        var failed = results.Where(r => !r.Succeeded).ToArray();

        Assert.Equal(10, succeeded.Length);
        Assert.Equal(15, failed.Length);
        Assert.All(failed, f => Assert.Equal(InventoryCostingEngine.NegativeStockBlockedErrorCode, f.ErrorCode));
        Assert.Equal(10m, succeeded.Sum(s => s.Entry!.QuantityBaseUom));
        Assert.Equal(125.000m, succeeded.Sum(s => s.Entry!.TotalCostBase));

        var finalBalance = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(finalBalance);
        Assert.Equal(0m, finalBalance.QuantityOnHand);
        Assert.Equal(0.000m, finalBalance.TotalCostValue);
        Assert.Equal(0m, finalBalance.AverageUnitCost);
    }

    [Fact]
    public async Task UnitConversionBoxToPiecesUpdatesBaseUomBalanceAccurately()
    {
        var (store, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-UOM", "UOM Warehouse");
        var item = await CreateItemAsync(service, "SKU-UOM-01", "Fastener Pack", "PCS");

        var conversion = await service.AddUomConversionAsync(
            FullAccessActor,
            new AddUomConversionCommand(item.Id, "BOX", 12m),
            CancellationToken.None);
        Assert.Equal("BOX", conversion.UomCode);
        Assert.Equal(12m, conversion.ConversionFactor);

        // Receive 2 BOX (= 24 PCS) at 5.000 JOD per base PCS = 120.000 JOD
        var receipt = await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 3, 5),
                Quantity: 2m,
                UomCode: "BOX",
                UnitCost: 5.000m,
                CurrencyCode: "JOD",
                ExchangeRate: 1m,
                LandedCostBase: 0m,
                OffsetAccountId: GrniGlId,
                BatchOrSerialNumber: null,
                ExpiryDate: null,
                GoodsReceiptLineId: null,
                SupplierDocumentLineId: null,
                Description: "Receive 2 boxes"),
            CancellationToken.None);

        Assert.Equal(24m, receipt.QuantityBaseUom);
        Assert.Equal(2m, receipt.EnteredQuantity);
        Assert.Equal("BOX", receipt.EnteredUomCode);
        Assert.Equal(120.000m, receipt.TotalCostBase);

        // Issue 5 PCS -> remaining 19 PCS @ 5.000 JOD = 95.000 JOD
        var issue = await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 3, 6),
                Quantity: 5m,
                UomCode: "PCS",
                CustomerDocumentLineId: null,
                BatchOrSerialNumber: null,
                Description: "Issue 5 loose pieces"),
            CancellationToken.None);

        Assert.Equal(5m, issue.QuantityBaseUom);
        Assert.Equal("PCS", issue.EnteredUomCode);
        Assert.Equal(25.000m, issue.TotalCostBase);

        var balance = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(balance);
        Assert.Equal(19m, balance.QuantityOnHand);
        Assert.Equal(95.000m, balance.TotalCostValue);
        Assert.Equal(5.000000m, balance.AverageUnitCost);
    }

    [Fact]
    public async Task PartialSalesReturnAndPurchaseReturnUpdateStockValueAndEnforceOnHandLimit()
    {
        var (store, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-RET", "Returns Warehouse");
        var item = await CreateItemAsync(service, "SKU-RET-01", "Returnable Motor", "PCS");

        // Receive 10 units @ 20.000 JOD = 200.000 JOD
        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 4, 1),
                Quantity: 10m,
                UomCode: "PCS",
                UnitCost: 20.000m,
                CurrencyCode: "JOD",
                ExchangeRate: 1m,
                LandedCostBase: 0m,
                OffsetAccountId: GrniGlId,
                BatchOrSerialNumber: null,
                ExpiryDate: null,
                GoodsReceiptLineId: null,
                SupplierDocumentLineId: null,
                Description: "Initial purchase"),
            CancellationToken.None);

        // Issue 6 units -> COGS = 120.000 JOD, remaining = 4 units @ 20.000 = 80.000 JOD
        var issue = await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 4, 2),
                Quantity: 6m,
                UomCode: "PCS",
                CustomerDocumentLineId: 901,
                BatchOrSerialNumber: null,
                Description: "Customer shipment"),
            CancellationToken.None);
        Assert.Equal(20.000000m, issue.UnitCostBase);

        // Partial SalesReturn: customer returns 2 units at original COGS unit cost (20.000 JOD)
        var salesReturn = await service.PostPartialReturnAsync(
            FullAccessActor,
            new PostPartialReturnCommand(
                Guid.NewGuid(),
                StockMovementType.SalesReturn,
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 4, 3),
                Quantity: 2m,
                UomCode: "PCS",
                OriginalUnitCostBase: issue.UnitCostBase,
                OffsetAccountId: CogsGlId,
                ReferenceDocumentLineId: 901,
                Description: "Partial customer return"),
            CancellationToken.None);

        Assert.Equal(nameof(StockMovementType.SalesReturn), salesReturn.MovementType);
        Assert.Equal(2m, salesReturn.QuantityBaseUom);
        Assert.Equal(40.000m, salesReturn.TotalCostBase);
        Assert.Equal(20.000000m, salesReturn.UnitCostBase);

        var balanceAfterSalesReturn = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(balanceAfterSalesReturn);
        Assert.Equal(6m, balanceAfterSalesReturn.QuantityOnHand);
        Assert.Equal(120.000m, balanceAfterSalesReturn.TotalCostValue);

        // PurchaseReturn exceeding on-hand (7 > 6) must be blocked with INV_RETURN_EXCEEDS_ON_HAND
        var exceedsEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostPartialReturnAsync(
                FullAccessActor,
                new PostPartialReturnCommand(
                    Guid.NewGuid(),
                    StockMovementType.PurchaseReturn,
                    warehouse.Id,
                    item.Id,
                    new DateOnly(2026, 4, 4),
                    Quantity: 7m,
                    UomCode: "PCS",
                    OriginalUnitCostBase: 20.000m,
                    OffsetAccountId: GrniGlId,
                    ReferenceDocumentLineId: 501,
                    Description: "Over-return to vendor"),
                CancellationToken.None));
        Assert.Equal(InventoryCostingEngine.ReturnExceedsOnHandErrorCode, exceedsEx.ErrorCode);

        // Valid partial PurchaseReturn of 3 units @ 20.000 JOD -> reduces stock to 3 units / 60.000 JOD
        var purchaseReturn = await service.PostPartialReturnAsync(
            FullAccessActor,
            new PostPartialReturnCommand(
                Guid.NewGuid(),
                StockMovementType.PurchaseReturn,
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 4, 5),
                Quantity: 3m,
                UomCode: "PCS",
                OriginalUnitCostBase: 20.000m,
                OffsetAccountId: GrniGlId,
                ReferenceDocumentLineId: 501,
                Description: "Partial vendor return"),
            CancellationToken.None);

        Assert.Equal(nameof(StockMovementType.PurchaseReturn), purchaseReturn.MovementType);
        Assert.Equal(3m, purchaseReturn.QuantityBaseUom);
        Assert.Equal(60.000m, purchaseReturn.TotalCostBase);

        var balanceAfterPurchaseReturn = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(balanceAfterPurchaseReturn);
        Assert.Equal(3m, balanceAfterPurchaseReturn.QuantityOnHand);
        Assert.Equal(60.000m, balanceAfterPurchaseReturn.TotalCostValue);
    }

    [Fact]
    public async Task ValuationInvariantsCoverWacResidualAbsorptionFifoDepletionAndRetroactivePolicyBlock()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 5, 1, 9, 0, 0, TimeSpan.Zero));
        var (store, service) = CreateHarness(clock);
        var warehouse = await CreateWarehouseAsync(service, "WH-VAL", "Valuation Warehouse");
        var wacItem = await CreateItemAsync(service, "SKU-WAC-01", "WAC Residual Item", "PCS");
        var fifoItem = await CreateItemAsync(service, "SKU-FIFO-01", "FIFO Layered Item", "PCS");

        // Part A: WAC Last-Unit Residual Absorption (3 units for 10.000 JOD -> 0 qty == 0.000 JOD)
        // 3 * 3.333 = 9.999 + 0.001 landed cost = exact 10.000 JOD
        var wacReceipt = await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(),
                warehouse.Id,
                wacItem.Id,
                new DateOnly(2026, 5, 1),
                Quantity: 3m,
                UomCode: "PCS",
                UnitCost: 3.333m,
                CurrencyCode: "JOD",
                ExchangeRate: 1m,
                LandedCostBase: 0.001m,
                OffsetAccountId: GrniGlId,
                BatchOrSerialNumber: null,
                ExpiryDate: null,
                GoodsReceiptLineId: null,
                SupplierDocumentLineId: null,
                Description: "3 units for exact 10.000 JOD"),
            CancellationToken.None);
        Assert.Equal(10.000m, wacReceipt.TotalCostBase);

        var issue1 = await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(Guid.NewGuid(), warehouse.Id, wacItem.Id, new DateOnly(2026, 5, 2), 1m, "PCS", null, null, "WAC issue 1"),
            CancellationToken.None);
        var issue2 = await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(Guid.NewGuid(), warehouse.Id, wacItem.Id, new DateOnly(2026, 5, 3), 1m, "PCS", null, null, "WAC issue 2"),
            CancellationToken.None);
        var issue3 = await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(Guid.NewGuid(), warehouse.Id, wacItem.Id, new DateOnly(2026, 5, 4), 1m, "PCS", null, null, "WAC issue 3 (last unit)"),
            CancellationToken.None);

        Assert.Equal(10.000m, issue1.TotalCostBase + issue2.TotalCostBase + issue3.TotalCostBase);
        var wacZeroBalance = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, wacItem.Id, CancellationToken.None);
        Assert.NotNull(wacZeroBalance);
        Assert.Equal(0m, wacZeroBalance.QuantityOnHand);
        Assert.Equal(0.000m, wacZeroBalance.TotalCostValue);
        Assert.Equal(0m, wacZeroBalance.AverageUnitCost);

        // Part B: Retroactive policy change rejection (last posted movement is 2026-05-04)
        var sameDayPolicyEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.SetValuationPolicyAsync(
                FullAccessActor,
                new SetValuationPolicyCommand(
                    new DateOnly(2026, 5, 4),
                    InventoryValuationMethod.Fifo,
                    AllowNegativeStock: false,
                    Notes: "Retroactive on last movement date"),
                CancellationToken.None));
        Assert.Equal(ValuationPolicyRules.RetroactivePolicyChangeBlockedErrorCode, sameDayPolicyEx.ErrorCode);

        var earlierPolicyEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.SetValuationPolicyAsync(
                FullAccessActor,
                new SetValuationPolicyCommand(
                    new DateOnly(2026, 5, 1),
                    InventoryValuationMethod.Fifo,
                    AllowNegativeStock: false,
                    Notes: "Retroactive before last movement date"),
                CancellationToken.None));
        Assert.Equal(ValuationPolicyRules.RetroactivePolicyChangeBlockedErrorCode, earlierPolicyEx.ErrorCode);

        // Part C: Prospective FIFO policy effective 2026-05-10 + FIFO layer depletion
        var fifoPolicy = await service.SetValuationPolicyAsync(
            FullAccessActor,
            new SetValuationPolicyCommand(
                new DateOnly(2026, 5, 10),
                InventoryValuationMethod.Fifo,
                AllowNegativeStock: false,
                Notes: "Switch to FIFO prospectively"),
            CancellationToken.None);
        Assert.Equal(nameof(InventoryValuationMethod.Fifo), fifoPolicy.ValuationMethod);

        clock.SetUtcNow(new DateTimeOffset(2026, 5, 10, 9, 0, 0, TimeSpan.Zero));
        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), warehouse.Id, fifoItem.Id, new DateOnly(2026, 5, 10),
                5m, "PCS", 10.000m, "JOD", 1m, 0m, GrniGlId, "LOT-1", null, null, null, "FIFO Layer 1"),
            CancellationToken.None);

        clock.SetUtcNow(new DateTimeOffset(2026, 5, 11, 9, 0, 0, TimeSpan.Zero));
        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), warehouse.Id, fifoItem.Id, new DateOnly(2026, 5, 11),
                5m, "PCS", 20.000m, "JOD", 1m, 0m, GrniGlId, "LOT-2", null, null, null, "FIFO Layer 2"),
            CancellationToken.None);

        // Issue 7 units -> consumes 5 @ 10.000 (50.000) + 2 @ 20.000 (40.000) = 90.000 JOD COGS
        clock.SetUtcNow(new DateTimeOffset(2026, 5, 12, 9, 0, 0, TimeSpan.Zero));
        var fifoIssue = await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(
                Guid.NewGuid(), warehouse.Id, fifoItem.Id, new DateOnly(2026, 5, 12),
                7m, "PCS", null, null, "FIFO multi-layer issue"),
            CancellationToken.None);

        Assert.Equal(7m, fifoIssue.QuantityBaseUom);
        Assert.Equal(90.000m, fifoIssue.TotalCostBase);

        var fifoBalance = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, fifoItem.Id, CancellationToken.None);
        Assert.NotNull(fifoBalance);
        Assert.Equal(3m, fifoBalance.QuantityOnHand);
        Assert.Equal(60.000m, fifoBalance.TotalCostValue);
        Assert.Equal(20.000000m, fifoBalance.AverageUnitCost);

        var remainingLayers = store.GetCostLayers(warehouse.Id, fifoItem.Id);
        Assert.Equal(2, remainingLayers.Length);
        Assert.Equal(0m, remainingLayers[0].RemainingQuantity);
        Assert.Equal(0m, remainingLayers[0].RemainingValueBase);
        Assert.Equal(3m, remainingLayers[1].RemainingQuantity);
        Assert.Equal(60.000m, remainingLayers[1].RemainingValueBase);
    }

    [Fact]
    public async Task PhysicalCountAdjustmentPostsSurplusAndShortageVariancesCleanly()
    {
        var (store, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-CNT", "Cycle Count Warehouse");
        var item = await CreateItemAsync(service, "SKU-CNT-01", "Counted Valve", "PCS");

        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), warehouse.Id, item.Id, new DateOnly(2026, 6, 1),
                10m, "PCS", 15.000m, "JOD", 1m, 0m, GrniGlId, null, null, null, null, "Opening stock"),
            CancellationToken.None);

        // Surplus count: system = 10, counted = 12 (+2 units = +30.000 JOD)
        var surplus = await service.RecordPhysicalCountAsync(
            FullAccessActor,
            new RecordPhysicalCountCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 6, 10),
                CountedQuantity: 12m,
                Notes: "Found 2 extra units in bin B2"),
            CancellationToken.None);

        Assert.Equal(nameof(PhysicalCountStatus.Posted), surplus.Status);
        Assert.Equal(10m, surplus.SystemQuantity);
        Assert.Equal(12m, surplus.CountedQuantity);
        Assert.Equal(2m, surplus.VarianceQuantity);
        Assert.Equal(30.000m, surplus.VarianceValueBase);
        Assert.NotNull(surplus.AdjustmentLedgerEntryId);
        Assert.NotNull(surplus.JournalEntryId);

        var surplusJournal = store.GetJournal(surplus.JournalEntryId.Value);
        Assert.Equal(30.000m, surplusJournal.TotalDebit);
        Assert.Equal(30.000m, surplusJournal.TotalCredit);
        Assert.Contains(surplusJournal.Lines, l => l.AccountId == InventoryAssetGlId && l.Debit == 30.000m);
        Assert.Contains(surplusJournal.Lines, l => l.AccountId == VarianceGlId && l.Credit == 30.000m);

        // Shortage count: system = 12, counted = 9 (-3 units = -45.000 JOD)
        var shortage = await service.RecordPhysicalCountAsync(
            FullAccessActor,
            new RecordPhysicalCountCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 6, 20),
                CountedQuantity: 9m,
                Notes: "Damaged shrinkage of 3 units"),
            CancellationToken.None);

        Assert.Equal(nameof(PhysicalCountStatus.Posted), shortage.Status);
        Assert.Equal(12m, shortage.SystemQuantity);
        Assert.Equal(9m, shortage.CountedQuantity);
        Assert.Equal(-3m, shortage.VarianceQuantity);
        Assert.Equal(-45.000m, shortage.VarianceValueBase);
        Assert.NotNull(shortage.AdjustmentLedgerEntryId);
        Assert.NotNull(shortage.JournalEntryId);

        var shortageJournal = store.GetJournal(shortage.JournalEntryId.Value);
        Assert.Equal(45.000m, shortageJournal.TotalDebit);
        Assert.Equal(45.000m, shortageJournal.TotalCredit);
        Assert.Contains(shortageJournal.Lines, l => l.AccountId == VarianceGlId && l.Debit == 45.000m);
        Assert.Contains(shortageJournal.Lines, l => l.AccountId == InventoryAssetGlId && l.Credit == 45.000m);

        var finalBalance = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(finalBalance);
        Assert.Equal(9m, finalBalance.QuantityOnHand);
        Assert.Equal(135.000m, finalBalance.TotalCostValue);
    }

    [Fact]
    public async Task CogsIssueProducesBalancedJournalMatchingExactCostAndHonorsCommandIdIdempotency()
    {
        var (store, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-COGS", "COGS Warehouse");
        var item = await CreateItemAsync(service, "SKU-COGS-01", "Hydraulic Pump", "PCS");

        // Receive 4 @ 100.000 = 400.000, then 6 @ 150.000 = 900.000 -> 10 units = 1300.000 (WAC = 130.000)
        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), warehouse.Id, item.Id, new DateOnly(2026, 7, 1),
                4m, "PCS", 100.000m, "JOD", 1m, 0m, GrniGlId, null, null, null, null, "Batch 1"),
            CancellationToken.None);
        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), warehouse.Id, item.Id, new DateOnly(2026, 7, 2),
                6m, "PCS", 150.000m, "JOD", 1m, 0m, GrniGlId, null, null, null, null, "Batch 2"),
            CancellationToken.None);

        var issueCommandId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var issueCommand = new PostStockIssueCommand(
            issueCommandId,
            warehouse.Id,
            item.Id,
            new DateOnly(2026, 7, 3),
            Quantity: 3m,
            UomCode: "PCS",
            CustomerDocumentLineId: 777,
            BatchOrSerialNumber: null,
            Description: "Sales dispatch COGS");

        var firstIssue = await service.PostIssueAsync(FullAccessActor, issueCommand, CancellationToken.None);
        var replayIssue = await service.PostIssueAsync(FullAccessActor, issueCommand, CancellationToken.None);

        Assert.Equal(firstIssue.Id, replayIssue.Id);
        Assert.Equal(firstIssue.DocumentNumber, replayIssue.DocumentNumber);
        Assert.Equal(firstIssue.JournalEntryId, replayIssue.JournalEntryId);
        Assert.Equal(390.000m, firstIssue.TotalCostBase);
        Assert.Equal(130.000000m, firstIssue.UnitCostBase);
        Assert.NotNull(firstIssue.JournalEntryId);

        // Exactly 3 journals total (2 receipts + 1 issue, no duplicate from replay)
        Assert.Equal(3, store.PostedJournals.Length);
        var cogsJournal = store.GetJournal(firstIssue.JournalEntryId.Value);
        Assert.Equal(390.000m, cogsJournal.TotalDebit);
        Assert.Equal(390.000m, cogsJournal.TotalCredit);
        Assert.Contains(cogsJournal.Lines, l => l.AccountId == CogsGlId && l.Debit == 390.000m && l.Credit == 0m);
        Assert.Contains(cogsJournal.Lines, l => l.AccountId == InventoryAssetGlId && l.Credit == 390.000m && l.Debit == 0m);

        var balance = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(balance);
        Assert.Equal(7m, balance.QuantityOnHand);
        Assert.Equal(910.000m, balance.TotalCostValue);
    }

    [Fact]
    public async Task TaxExclusiveCostingAndTransferSymmetryMoveExactQuantityAndCostAcrossWarehouses()
    {
        var (store, service) = CreateHarness();
        var sourceWh = await CreateWarehouseAsync(service, "WH-MAIN", "Main Distribution Hub");
        var destWh = await CreateWarehouseAsync(service, "WH-BR01", "Amman Branch Warehouse");
        var item = await CreateItemAsync(service, "SKU-XFER-01", "Control Panel", "PCS");

        // Supplier invoice gross = 1,160.000 JOD (includes 16% recoverable VAT of 160.000 JOD).
        // Tax-exclusive inventory cost = 1,000.000 JOD for 10 units (100.000 JOD/unit net) + 50.000 JOD freight = 1,050.000 JOD.
        var receipt = await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(),
                sourceWh.Id,
                item.Id,
                new DateOnly(2026, 8, 1),
                Quantity: 10m,
                UomCode: "PCS",
                UnitCost: 100.000m,
                CurrencyCode: "JOD",
                ExchangeRate: 1m,
                LandedCostBase: 50.000m,
                OffsetAccountId: GrniGlId,
                BatchOrSerialNumber: null,
                ExpiryDate: null,
                GoodsReceiptLineId: null,
                SupplierDocumentLineId: null,
                Description: "Tax-exclusive net purchase + freight"),
            CancellationToken.None);

        Assert.Equal(1050.000m, receipt.TotalCostBase);
        Assert.Equal(105.000000m, receipt.UnitCostBase);

        // Same-warehouse transfer must be rejected
        var sameWhEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostTransferAsync(
                FullAccessActor,
                new PostStockTransferCommand(
                    Guid.NewGuid(),
                    sourceWh.Id,
                    sourceWh.Id,
                    item.Id,
                    new DateOnly(2026, 8, 2),
                    2m,
                    "PCS",
                    "Invalid self-transfer"),
                CancellationToken.None));
        Assert.Equal(InventoryService.SameWarehouseTransferErrorCode, sameWhEx.ErrorCode);

        // Transfer 4 units from WH-MAIN to WH-BR01 -> exact 420.000 JOD moved
        var transferCmd = new PostStockTransferCommand(
            Guid.NewGuid(),
            sourceWh.Id,
            destWh.Id,
            item.Id,
            new DateOnly(2026, 8, 2),
            Quantity: 4m,
            UomCode: "PCS",
            Description: "Branch replenishment transfer");

        var transfer = await service.PostTransferAsync(FullAccessActor, transferCmd, CancellationToken.None);
        var transferReplay = await service.PostTransferAsync(FullAccessActor, transferCmd, CancellationToken.None);

        Assert.Equal(transfer.TransferOut.Id, transferReplay.TransferOut.Id);
        Assert.Equal(transfer.TransferIn.Id, transferReplay.TransferIn.Id);
        Assert.Equal(nameof(StockMovementType.TransferOut), transfer.TransferOut.MovementType);
        Assert.Equal(nameof(StockMovementType.TransferIn), transfer.TransferIn.MovementType);
        Assert.Equal(4m, transfer.TransferOut.QuantityBaseUom);
        Assert.Equal(4m, transfer.TransferIn.QuantityBaseUom);
        Assert.Equal(420.000m, transfer.TransferOut.TotalCostBase);
        Assert.Equal(420.000m, transfer.TransferIn.TotalCostBase);
        Assert.Equal(transfer.TransferOut.JournalEntryId, transfer.TransferIn.JournalEntryId);

        var sourceBalance = await store.GetStockBalanceAsync(CompanyId, sourceWh.Id, item.Id, CancellationToken.None);
        var destBalance = await store.GetStockBalanceAsync(CompanyId, destWh.Id, item.Id, CancellationToken.None);
        Assert.NotNull(sourceBalance);
        Assert.NotNull(destBalance);
        Assert.Equal(6m, sourceBalance.QuantityOnHand);
        Assert.Equal(630.000m, sourceBalance.TotalCostValue);
        Assert.Equal(4m, destBalance.QuantityOnHand);
        Assert.Equal(420.000m, destBalance.TotalCostValue);
        Assert.Equal(1050.000m, sourceBalance.TotalCostValue + destBalance.TotalCostValue);
    }

    [Fact]
    public async Task ForeignCurrencyPurchaseWithLandedCostAppliesMidpointRoundingToEvenToThreeDecimals()
    {
        var (store, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-FX", "Import Warehouse");
        var item = await CreateItemAsync(service, "SKU-FX-01", "Imported Sensor", "PCS");

        // Receipt 1: 100.50 units * 1.00 USD * 0.709000000000 = 71.2545 JOD -> ToEven rounds to 71.254 JOD
        // Plus 15.500 JOD landed cost -> 86.754 JOD
        var receipt1 = await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 9, 1),
                Quantity: 100.50m,
                UomCode: "PCS",
                UnitCost: 1.00m,
                CurrencyCode: "USD",
                ExchangeRate: 0.709000000000m,
                LandedCostBase: 15.500m,
                OffsetAccountId: GrniGlId,
                BatchOrSerialNumber: null,
                ExpiryDate: null,
                GoodsReceiptLineId: null,
                SupplierDocumentLineId: null,
                Description: "USD import shipment 1 with freight"),
            CancellationToken.None);

        Assert.Equal("USD", receipt1.CurrencyCode);
        Assert.Equal(0.709000000000m, receipt1.ExchangeRate);
        Assert.Equal(15.500m, receipt1.LandedCostBase);
        Assert.Equal(
            Math.Round(100.50m * 0.709000000000m, 3, MidpointRounding.ToEven) + 15.500m,
            receipt1.TotalCostBase);
        Assert.Equal(86.754m, receipt1.TotalCostBase);

        // Receipt 2: 101.50 units * 1.00 USD * 0.709000000000 = 71.9635 JOD -> ToEven rounds to 71.964 JOD
        // Plus 10.000 JOD customs duty -> 81.964 JOD
        var receipt2 = await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(),
                warehouse.Id,
                item.Id,
                new DateOnly(2026, 9, 2),
                Quantity: 101.50m,
                UomCode: "PCS",
                UnitCost: 1.00m,
                CurrencyCode: "USD",
                ExchangeRate: 0.709000000000m,
                LandedCostBase: 10.000m,
                OffsetAccountId: GrniGlId,
                BatchOrSerialNumber: null,
                ExpiryDate: null,
                GoodsReceiptLineId: null,
                SupplierDocumentLineId: null,
                Description: "USD import shipment 2 with customs"),
            CancellationToken.None);

        Assert.Equal(
            Math.Round(101.50m * 0.709000000000m, 3, MidpointRounding.ToEven) + 10.000m,
            receipt2.TotalCostBase);
        Assert.Equal(81.964m, receipt2.TotalCostBase);

        var balance = await store.GetStockBalanceAsync(CompanyId, warehouse.Id, item.Id, CancellationToken.None);
        Assert.NotNull(balance);
        Assert.Equal(202.00m, balance.QuantityOnHand);
        Assert.Equal(168.718m, balance.TotalCostValue);
    }

    [Fact]
    public async Task ValuationReportReconcilesWithGlClassifiesReorderAndAgingAndBlocksConsumedReceiptReversal()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 1, 10, 10, 0, 0, TimeSpan.Zero));
        var (_, service) = CreateHarness(clock);
        var warehouse = await CreateWarehouseAsync(service, "WH-REC", "Reconciliation Warehouse");

        var activeItem = await CreateItemAsync(service, "SKU-ACTIVE", "Fast Moving Item", "PCS", reorderPoint: 10m, reorderQuantity: 50m);
        var slowItem = await CreateItemAsync(service, "SKU-SLOW", "Slow Moving Item", "PCS", reorderPoint: 5m, reorderQuantity: 20m);
        var nonMovingItem = await CreateItemAsync(service, "SKU-DEAD", "Non Moving Item", "PCS", reorderPoint: 2m, reorderQuantity: 10m);

        // Non-moving item received 2026-01-10, never issued -> as of 2026-08-15 is 217 days (>= 180 => NonMoving)
        var deadReceipt = await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), warehouse.Id, nonMovingItem.Id, new DateOnly(2026, 1, 10),
                5m, "PCS", 10.000m, "JOD", 1m, 0m, GrniGlId, null, null, null, null, "Initial dead stock"),
            CancellationToken.None);

        // Slow-moving item received 2026-02-01, last issued 2026-04-15 -> as of 2026-08-15 is 122 days (90..179 => SlowMoving)
        clock.SetUtcNow(new DateTimeOffset(2026, 2, 1, 10, 0, 0, TimeSpan.Zero));
        var slowReceipt = await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), warehouse.Id, slowItem.Id, new DateOnly(2026, 2, 1),
                10m, "PCS", 25.000m, "JOD", 1m, 0m, GrniGlId, null, null, null, null, "Initial slow stock"),
            CancellationToken.None);

        clock.SetUtcNow(new DateTimeOffset(2026, 4, 15, 10, 0, 0, TimeSpan.Zero));
        await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(
                Guid.NewGuid(), warehouse.Id, slowItem.Id, new DateOnly(2026, 4, 15),
                2m, "PCS", null, null, "Consume 2 units of slow item"),
            CancellationToken.None);

        // Active item received 2026-07-01, issued 2026-08-01 -> as of 2026-08-15 is 14 days (< 90 => Active), on-hand 8 <= reorderPoint 10 => NeedsReorder = true
        clock.SetUtcNow(new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero));
        await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), warehouse.Id, activeItem.Id, new DateOnly(2026, 7, 1),
                15m, "PCS", 30.000m, "JOD", 1m, 0m, GrniGlId, null, null, null, null, "Initial active stock"),
            CancellationToken.None);

        clock.SetUtcNow(new DateTimeOffset(2026, 8, 1, 10, 0, 0, TimeSpan.Zero));
        await service.PostIssueAsync(
            FullAccessActor,
            new PostStockIssueCommand(
                Guid.NewGuid(), warehouse.Id, activeItem.Id, new DateOnly(2026, 8, 1),
                7m, "PCS", null, null, "Active sales issue"),
            CancellationToken.None);

        // Verify GL reconciliation + reorder + slow/non-moving classification
        var asOfDate = new DateOnly(2026, 8, 15);
        var report = await service.GetValuationReportAsync(FullAccessActor, asOfDate, CancellationToken.None);

        Assert.Equal("JOD", report.BaseCurrencyCode);
        Assert.Equal(490.000m, report.TotalSubledgerValuation); // 50 + 200 + 240
        Assert.Equal(report.TotalSubledgerValuation, report.GlInventoryControlBalance);
        Assert.Equal(0.000m, report.ReconciliationDifference);
        Assert.True(report.IsReconciled);
        Assert.Equal(3, report.Items.Count);

        var activeRow = Assert.Single(report.Items, i => i.Sku == "SKU-ACTIVE");
        Assert.Equal(8m, activeRow.QuantityOnHand);
        Assert.True(activeRow.NeedsReorder);
        Assert.Equal(nameof(SlowMovingClassification.Active), activeRow.SlowMovingClassification);

        var slowRow = Assert.Single(report.Items, i => i.Sku == "SKU-SLOW");
        Assert.Equal(8m, slowRow.QuantityOnHand);
        Assert.False(slowRow.NeedsReorder);
        Assert.Equal(nameof(SlowMovingClassification.SlowMoving), slowRow.SlowMovingClassification);

        var deadRow = Assert.Single(report.Items, i => i.Sku == "SKU-DEAD");
        Assert.Equal(5m, deadRow.QuantityOnHand);
        Assert.False(deadRow.NeedsReorder);
        Assert.Equal(nameof(SlowMovingClassification.NonMoving), deadRow.SlowMovingClassification);

        // Receipt reversal blocked when stock already partially consumed (slowReceipt = 10, onHand = 8 < 10)
        var reversalBlockedEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ReverseMovementAsync(
                FullAccessActor,
                new ReverseStockMovementCommand(
                    slowReceipt.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 8, 16),
                    "Attempt to reverse partially consumed receipt",
                    slowReceipt.RowVersion),
                CancellationToken.None));
        Assert.Equal(InventoryService.ReversalInsufficientOnHandErrorCode, reversalBlockedEx.ErrorCode);

        // Receipt reversal succeeds when full quantity is still on hand (deadReceipt = 5, onHand = 5)
        clock.SetUtcNow(new DateTimeOffset(2026, 8, 16, 10, 0, 0, TimeSpan.Zero));
        var reversedDead = await service.ReverseMovementAsync(
            FullAccessActor,
            new ReverseStockMovementCommand(
                deadReceipt.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 8, 16),
                "Duplicate supplier receipt",
                deadReceipt.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(InventoryDocumentStatus.Reversed), reversedDead.Status);

        var reportAfterReversal = await service.GetValuationReportAsync(
            FullAccessActor,
            new DateOnly(2026, 8, 16),
            CancellationToken.None);
        Assert.Equal(440.000m, reportAfterReversal.TotalSubledgerValuation);
        Assert.Equal(440.000m, reportAfterReversal.GlInventoryControlBalance);
        Assert.Equal(0.000m, reportAfterReversal.ReconciliationDifference);
        Assert.True(reportAfterReversal.IsReconciled);
    }

    [Fact]
    public async Task ValuationReportPerformanceBaselineCompletesWithin1000MsFor1000ItemWarehouseBalances()
    {
        var (store, service) = CreateHarness();
        var asOfDate = new DateOnly(2026, 10, 15);
        store.SeedPerformanceBalances(warehouseCount: 10, itemsPerWarehouse: 100, asOfDate);

        var stopwatch = Stopwatch.StartNew();
        var report = await service.GetValuationReportAsync(FullAccessActor, asOfDate, CancellationToken.None);
        stopwatch.Stop();

        Assert.Equal(1_000, report.Items.Count);
        Assert.True(report.IsReconciled);
        Assert.Equal(0.000m, report.ReconciliationDifference);
        Assert.Equal(report.TotalSubledgerValuation, report.GlInventoryControlBalance);
        Assert.True(
            stopwatch.ElapsedMilliseconds < 1_000,
            $"Valuation report across 1,000 item-warehouse balances took {stopwatch.ElapsedMilliseconds} ms, exceeding the 1,000 ms baseline.");
    }

    [Fact]
    public async Task ServerSidePermissionsEnforceViewManageTransactAndAdjustBoundaries()
    {
        var (_, service) = CreateHarness();
        var wh1 = await CreateWarehouseAsync(service, "WH-SEC-1", "Security Warehouse 1");
        var wh2 = await CreateWarehouseAsync(service, "WH-SEC-2", "Security Warehouse 2");
        var item = await CreateItemAsync(service, "SKU-SEC-01", "Protected Item", "PCS");

        var receipt = await service.PostReceiptAsync(
            FullAccessActor,
            new PostStockReceiptCommand(
                Guid.NewGuid(), wh1.Id, item.Id, new DateOnly(2026, 11, 1),
                10m, "PCS", 5.000m, "JOD", 1m, 0m, GrniGlId, null, null, null, null, "Seed stock"),
            CancellationToken.None);

        // 1. Inventory.View required for read operations
        await AssertPermissionDeniedAsync(() => service.ListItemsAsync(NoPermissionsActor, CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.ListWarehousesAsync(NoPermissionsActor, CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.GetActiveValuationPolicyAsync(NoPermissionsActor, new DateOnly(2026, 11, 1), CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.GetValuationReportAsync(NoPermissionsActor, new DateOnly(2026, 11, 1), CancellationToken.None));

        // 2. Inventory.Manage required for master data and valuation policy
        await AssertPermissionDeniedAsync(() => service.CreateItemAsync(
            ViewOnlyActor,
            new CreateInventoryItemCommand("SKU-NO", "Unauthorized", null, "PCS", true, InventoryItemTrackingMode.None, InventoryAssetGlId, CogsGlId, VarianceGlId, GrniGlId, 0m, 0m),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.AddUomConversionAsync(
            ViewOnlyActor,
            new AddUomConversionCommand(item.Id, "BOX", 12m),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.CreateWarehouseAsync(
            ViewOnlyActor,
            new CreateWarehouseCommand("WH-NO", "Unauthorized", null, null),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.SetValuationPolicyAsync(
            ViewOnlyActor,
            new SetValuationPolicyCommand(new DateOnly(2026, 12, 1), InventoryValuationMethod.Fifo, false, null),
            CancellationToken.None));

        // 3. Inventory.Transact required for receipts, issues, transfers, returns, and reversals
        await AssertPermissionDeniedAsync(() => service.PostReceiptAsync(
            ManageOnlyActor,
            new PostStockReceiptCommand(Guid.NewGuid(), wh1.Id, item.Id, new DateOnly(2026, 11, 2), 1m, "PCS", 5m, "JOD", 1m, 0m, GrniGlId, null, null, null, null, "Unauthorized receipt"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.PostIssueAsync(
            ManageOnlyActor,
            new PostStockIssueCommand(Guid.NewGuid(), wh1.Id, item.Id, new DateOnly(2026, 11, 2), 1m, "PCS", null, null, "Unauthorized issue"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.PostTransferAsync(
            ManageOnlyActor,
            new PostStockTransferCommand(Guid.NewGuid(), wh1.Id, wh2.Id, item.Id, new DateOnly(2026, 11, 2), 1m, "PCS", "Unauthorized transfer"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.PostPartialReturnAsync(
            ManageOnlyActor,
            new PostPartialReturnCommand(Guid.NewGuid(), StockMovementType.SalesReturn, wh1.Id, item.Id, new DateOnly(2026, 11, 2), 1m, "PCS", 5m, CogsGlId, null, "Unauthorized return"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.ReverseMovementAsync(
            ManageOnlyActor,
            new ReverseStockMovementCommand(receipt.Id, Guid.NewGuid(), new DateOnly(2026, 11, 2), "Unauthorized reversal", receipt.RowVersion),
            CancellationToken.None));

        // 4. Inventory.Adjust required for stock adjustments and physical counts
        await AssertPermissionDeniedAsync(() => service.PostAdjustmentAsync(
            TransactWithoutAdjustActor,
            new PostStockAdjustmentCommand(Guid.NewGuid(), wh1.Id, item.Id, new DateOnly(2026, 11, 2), 1m, "PCS", 5m, "Unauthorized adjustment"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.RecordPhysicalCountAsync(
            TransactWithoutAdjustActor,
            new RecordPhysicalCountCommand(Guid.NewGuid(), wh1.Id, item.Id, new DateOnly(2026, 11, 2), 10m, "Unauthorized count"),
            CancellationToken.None));
    }

    private static async Task AssertPermissionDeniedAsync(Func<Task> action)
    {
        var ex = await Assert.ThrowsAsync<InventoryDomainException>(action);
        Assert.Equal(InventoryService.PermissionDeniedErrorCode, ex.ErrorCode);
    }

    private static (InMemoryInventoryStore Store, InventoryService Service) CreateHarness(
        TimeProvider? timeProvider = null)
    {
        var store = new InMemoryInventoryStore();
        var service = new InventoryService(store, timeProvider ?? TimeProvider.System);
        return (store, service);
    }

    private static Task<WarehouseView> CreateWarehouseAsync(
        InventoryService service,
        string code,
        string name) =>
        service.CreateWarehouseAsync(
            FullAccessActor,
            new CreateWarehouseCommand(code, name, BranchId: 1, CostCenterId: 10),
            CancellationToken.None);

    private static Task<InventoryItemView> CreateItemAsync(
        InventoryService service,
        string sku,
        string name,
        string baseUomCode,
        decimal reorderPoint = 0m,
        decimal reorderQuantity = 0m) =>
        service.CreateItemAsync(
            FullAccessActor,
            new CreateInventoryItemCommand(
                sku,
                name,
                CategoryCode: "STD",
                BaseUomCode: baseUomCode,
                IsStockable: true,
                TrackingMode: InventoryItemTrackingMode.None,
                InventoryAssetAccountId: InventoryAssetGlId,
                CogsAccountId: CogsGlId,
                VarianceAccountId: VarianceGlId,
                GrniAccountId: GrniGlId,
                ReorderPoint: reorderPoint,
                ReorderQuantity: reorderQuantity),
            CancellationToken.None);

    [Fact]
    public async Task BaseCurrencyReceiptRejectsNonUnitExchangeRateAndForeignReceiptRejectsRateMismatch()
    {
        var (store, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-FX", "FX Validation Warehouse");
        var item = await CreateItemAsync(service, "SKU-FX-01", "FX Controlled Part", "PCS");

        var baseRateEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostReceiptAsync(
                FullAccessActor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    warehouse.Id,
                    item.Id,
                    new DateOnly(2026, 6, 10),
                    Quantity: 5m,
                    UomCode: "PCS",
                    UnitCost: 10.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 2.0m,
                    LandedCostBase: 0m,
                    OffsetAccountId: GrniGlId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Invalid base-currency rate"),
                CancellationToken.None));
        Assert.Equal(InventoryService.BaseCurrencyRateMustBeOneErrorCode, baseRateEx.ErrorCode);

        store.SetActiveExchangeRate("USD", 0.709m);

        var mismatchEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostReceiptAsync(
                FullAccessActor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    warehouse.Id,
                    item.Id,
                    new DateOnly(2026, 6, 10),
                    Quantity: 5m,
                    UomCode: "PCS",
                    UnitCost: 10.00m,
                    CurrencyCode: "USD",
                    ExchangeRate: 0.750m,
                    LandedCostBase: 0m,
                    OffsetAccountId: GrniGlId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Mismatched foreign rate"),
                CancellationToken.None));
        Assert.Equal(InventoryService.ExchangeRateMismatchErrorCode, mismatchEx.ErrorCode);
    }

    [Fact]
    public async Task InventoryItemBindingAndReceiptRejectControlAndPartyRequiredAccounts()
    {
        var (_, service) = CreateHarness();
        var warehouse = await CreateWarehouseAsync(service, "WH-CTRL", "Control Guard Warehouse");
        var item = await CreateItemAsync(service, "SKU-CTRL-01", "Guarded Item", "PCS");

        var receiptEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.PostReceiptAsync(
                FullAccessActor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    warehouse.Id,
                    item.Id,
                    new DateOnly(2026, 6, 10),
                    Quantity: 2m,
                    UomCode: "PCS",
                    UnitCost: 10.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 1m,
                    LandedCostBase: 0m,
                    OffsetAccountId: ApVendorGlId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Control account receipt attempt"),
                CancellationToken.None));
        Assert.Equal(InventoryService.ControlAccountNotAllowedErrorCode, receiptEx.ErrorCode);

        var itemEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.CreateItemAsync(
                FullAccessActor,
                new CreateInventoryItemCommand(
                    Sku: "SKU-CTRL-BAD",
                    Name: "Invalid Control Binding",
                    CategoryCode: "CAT",
                    BaseUomCode: "PCS",
                    IsStockable: true,
                    TrackingMode: InventoryItemTrackingMode.None,
                    InventoryAssetAccountId: InventoryAssetGlId,
                    CogsAccountId: CogsGlId,
                    VarianceAccountId: VarianceGlId,
                    GrniAccountId: ApVendorGlId,
                    ReorderPoint: 5m,
                    ReorderQuantity: 10m),
                CancellationToken.None));
        Assert.Equal(InventoryService.ControlAccountNotAllowedErrorCode, itemEx.ErrorCode);
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public void SetUtcNow(DateTimeOffset value) => _utcNow = value;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed record PostedJournalLineRecord(
        long AccountId,
        decimal Debit,
        decimal Credit,
        long? BranchId,
        long? CostCenterId);

    private sealed record PostedJournalRecord(
        long JournalEntryId,
        DateOnly PostingDate,
        IReadOnlyList<PostedJournalLineRecord> Lines,
        string Description)
    {
        public decimal TotalDebit => Lines.Sum(l => l.Debit);
        public decimal TotalCredit => Lines.Sum(l => l.Credit);
    }

    [Fact]
    public async Task PostAdjustmentRequiresWorkflowApprovalWhenPolicyIsActive()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryInventoryStore();
        var setupService = new InventoryService(store, TimeProvider.System);

        await setupService.SetValuationPolicyAsync(
            FullAccessActor,
            new SetValuationPolicyCommand(new DateOnly(2026, 1, 1), InventoryValuationMethod.WeightedAverage, false, "Policy"),
            ct);
        var warehouse = await setupService.CreateWarehouseAsync(
            FullAccessActor,
            new CreateWarehouseCommand("WH-WF-01", "Main Warehouse", null, null),
            ct);
        var item = await setupService.CreateItemAsync(
            FullAccessActor,
            new CreateInventoryItemCommand(
                "SKU-WF-01",
                "Workflow Governed Item",
                "CAT-A",
                "EA",
                true,
                InventoryItemTrackingMode.None,
                InventoryAssetGlId,
                CogsGlId,
                VarianceGlId,
                GrniGlId,
                10m,
                50m,
                90,
                180),
            ct);

        var policy = new WorkflowPolicyDefinition(
            InventoryService.AdjustmentWorkflowPolicyKey,
            InventoryService.AdjustmentWorkflowSubjectType,
            RequireMakerCheckerSeparation: true,
            [new WorkflowThresholdRoute(0m, null, [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])]);

        var adjustmentDate = new DateOnly(2026, 2, 12);
        var command = new PostStockAdjustmentCommand(
            Guid.NewGuid(),
            warehouse.Id,
            item.Id,
            adjustmentDate,
            5m,
            "EA",
            10.000m,
            "Positive stock adjustment requiring approval");

        var blockedService = new InventoryService(
            store,
            TimeProvider.System,
            new WorkflowApprovalGate(new StubInventoryWorkflowStore(policy, null)));

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            blockedService.PostAdjustmentAsync(FullAccessActor, command, ct));
        Assert.Equal(InventoryService.WorkflowApprovalRequiredErrorCode, ex.ErrorCode);

        var binding = InventoryService.BuildAdjustmentWorkflowBinding(
            warehouse.Id,
            item.Id,
            adjustmentDate,
            5m);
        var approvedSnapshot = new WorkflowSnapshot(
            Id: 601,
            CompanyId: CompanyId,
            PolicyKey: InventoryService.AdjustmentWorkflowPolicyKey,
            SubjectType: InventoryService.AdjustmentWorkflowSubjectType,
            SubjectId: item.Id,
            State: WorkflowState.Approved,
            Amount: 50.000m,
            MakerUserId: UserId,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]);

        var approvedService = new InventoryService(
            store,
            TimeProvider.System,
            new WorkflowApprovalGate(new StubInventoryWorkflowStore(policy, approvedSnapshot)));

        var entry = await approvedService.PostAdjustmentAsync(FullAccessActor, command, ct);
        Assert.Equal("Posted", entry.Status);
        Assert.Equal(5m, entry.QuantityBaseUom);
    }

    private sealed class StubInventoryWorkflowStore(
        WorkflowPolicyDefinition? policyDefinition,
        WorkflowSnapshot? latestWorkflow) : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(long companyId, string policyKey, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(policyDefinition);
        public Task<WorkflowSnapshot?> GetAsync(long companyId, long workflowId, CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);
        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(long companyId, string policyKey, string subjectType, long subjectId, CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);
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

    private sealed class InMemoryInventoryStore : IInventoryStore
    {
        private readonly Lock _gate = new();
        private long _nextId = 1;
        private long _nextJournalId = 50_000;
        private long _nextDocSeq = 1;
        private long _rowVersionSeq = 1;

        private readonly Dictionary<string, InventoryCurrencyInfo> _currencies = new(StringComparer.OrdinalIgnoreCase)
        {
            ["JOD"] = new("JOD", 3, true),
            ["USD"] = new("USD", 2, true),
            ["EUR"] = new("EUR", 2, true)
        };

        private readonly Dictionary<long, InventoryGlAccountInfo> _glAccounts = new()
        {
            [InventoryAssetGlId] = new(InventoryAssetGlId, "1301", "Inventory Asset", true, true, false, false),
            [CogsGlId] = new(CogsGlId, "5101", "Cost of Goods Sold", true, true, false, false),
            [VarianceGlId] = new(VarianceGlId, "5102", "Inventory Adjustment Variance", true, true, false, false),
            [GrniGlId] = new(GrniGlId, "2105", "Goods Received Not Invoiced", true, true, false, false),
            [ApVendorGlId] = new(ApVendorGlId, "2101", "Accounts Payable Control", true, true, true, true)
        };

        private readonly Dictionary<long, InventoryItemRecord> _items = [];
        private readonly Dictionary<(long ItemId, string UomCode), InventoryUomConversionRecord> _uomConversions = [];
        private readonly Dictionary<long, WarehouseRecord> _warehouses = [];
        private readonly List<InventoryValuationPolicyRecord> _policies = [];
        private readonly Dictionary<(long WarehouseId, long ItemId), StockBalanceRecord> _balances = [];
        private readonly List<StockCostLayerRecord> _costLayers = [];
        private readonly Dictionary<long, StockLedgerEntryRecord> _ledgerEntries = [];
        private readonly Dictionary<long, PhysicalInventoryCountRecord> _physicalCounts = [];
        private readonly Dictionary<Guid, (string RequestHash, long TargetId)> _commands = [];
        private readonly Dictionary<long, PostedJournalRecord> _journalsById = [];
        private readonly List<PostedJournalRecord> _postedJournals = [];

        public PostedJournalRecord[] PostedJournals
        {
            get
            {
                lock (_gate)
                {
                    return _postedJournals.ToArray();
                }
            }
        }

        public PostedJournalRecord GetJournal(long journalEntryId)
        {
            lock (_gate)
            {
                return _journalsById[journalEntryId];
            }
        }

        public StockCostLayerRecord[] GetCostLayers(long warehouseId, long itemId)
        {
            lock (_gate)
            {
                return _costLayers
                    .Where(l => l.WarehouseId == warehouseId && l.ItemId == itemId)
                    .OrderBy(l => l.ReceivedAtUtc)
                    .ThenBy(l => l.Id)
                    .ToArray();
            }
        }

        public void SeedPerformanceBalances(int warehouseCount, int itemsPerWarehouse, DateOnly asOfDate)
        {
            lock (_gate)
            {
                var now = new DateTimeOffset(asOfDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                var totalGlValue = 0m;

                var warehouseIds = new List<long>(warehouseCount);
                for (var w = 1; w <= warehouseCount; w++)
                {
                    var wh = new WarehouseRecord
                    {
                        Id = _nextId++,
                        CompanyId = CompanyId,
                        Code = $"WH-P{w:D2}",
                        Name = $"Perf Warehouse {w}",
                        IsActive = true,
                        CreatedAtUtc = now,
                        UpdatedAtUtc = now,
                        RowVersion = NextRowVersion()
                    };
                    _warehouses[wh.Id] = wh;
                    warehouseIds.Add(wh.Id);
                }

                for (var i = 1; i <= itemsPerWarehouse; i++)
                {
                    var item = new InventoryItemRecord
                    {
                        Id = _nextId++,
                        CompanyId = CompanyId,
                        Sku = $"SKU-PERF-{i:D4}",
                        Name = $"Perf Item {i}",
                        BaseUomCode = "PCS",
                        IsStockable = true,
                        TrackingMode = (int)InventoryItemTrackingMode.None,
                        InventoryAssetAccountId = InventoryAssetGlId,
                        CogsAccountId = CogsGlId,
                        AdjustmentVarianceAccountId = VarianceGlId,
                        GrniAccountId = GrniGlId,
                        ReorderPoint = 10m,
                        ReorderQuantity = 25m,
                        IsActive = true,
                        CreatedAtUtc = now,
                        UpdatedAtUtc = now,
                        RowVersion = NextRowVersion()
                    };
                    _items[item.Id] = item;

                    foreach (var whId in warehouseIds)
                    {
                        var qty = (decimal)(5 + ((i + whId) % 20));
                        var unitCost = 10.000m + (i * 0.250m);
                        var totalValue = CurrencyRules.RoundMonetary(qty * unitCost, 3);
                        totalGlValue += totalValue;

                        _balances[(whId, item.Id)] = new StockBalanceRecord
                        {
                            Id = _nextId++,
                            CompanyId = CompanyId,
                            WarehouseId = whId,
                            ItemId = item.Id,
                            QuantityOnHand = qty,
                            TotalCostValue = totalValue,
                            AverageUnitCost = decimal.Round(totalValue / qty, InventoryCostingEngine.AverageUnitCostScale, CurrencyRules.MonetaryRounding),
                            LastMovementAtUtc = now.AddDays(-10),
                            LastIssueAtUtc = now.AddDays(-(i % 200)),
                            UpdatedAtUtc = now,
                            RowVersion = NextRowVersion()
                        };
                    }
                }

                PostJournalLocked(
                    asOfDate,
                    "Performance baseline opening inventory balance",
                    [
                        new PostedJournalLineRecord(InventoryAssetGlId, totalGlValue, 0m, null, null),
                        new PostedJournalLineRecord(GrniGlId, 0m, totalGlValue, null, null)
                    ]);
            }
        }

        public Task<InventoryCompanyContext?> GetCompanyContextAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<InventoryCompanyContext?>(
                companyId == CompanyId ? new InventoryCompanyContext(CompanyId, "JOD", 3) : null);

        public Task<InventoryCurrencyInfo?> GetCurrencyAsync(long companyId, string currencyCode, CancellationToken cancellationToken) =>
            Task.FromResult(_currencies.GetValueOrDefault(currencyCode));

        private readonly Dictionary<string, decimal> _activeExchangeRates = new(StringComparer.OrdinalIgnoreCase);

        public void SetActiveExchangeRate(string currencyCode, decimal rate) =>
            _activeExchangeRates[currencyCode.Trim().ToUpperInvariant()] = rate;

        public Task<decimal?> GetActiveExchangeRateAsync(
            long companyId,
            string transactionCurrencyCode,
            string baseCurrencyCode,
            DateOnly effectiveDate,
            CancellationToken cancellationToken) =>
            Task.FromResult(_activeExchangeRates.TryGetValue(transactionCurrencyCode, out var rate) ? (decimal?)rate : null);

        public Task<InventoryGlAccountInfo?> GetGlAccountAsync(long companyId, long glAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(_glAccounts.GetValueOrDefault(glAccountId));

        public Task<InventoryItemRecord?> GetItemByIdAsync(long companyId, long itemId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_items.GetValueOrDefault(itemId));
            }
        }

        public Task<IReadOnlyList<InventoryItemRecord>> ListItemsAsync(long companyId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult<IReadOnlyList<InventoryItemRecord>>(
                    _items.Values.OrderBy(i => i.Sku, StringComparer.Ordinal).ToArray());
            }
        }

        public Task<InventoryItemRecord> CreateItemAsync(
            InventoryItemRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = _nextId++;
                record.RowVersion = NextRowVersion();
                _items[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<InventoryUomConversionRecord?> GetUomConversionAsync(
            long companyId,
            long itemId,
            string uomCode,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_uomConversions.GetValueOrDefault((itemId, uomCode.ToUpperInvariant())));
            }
        }

        public Task<InventoryUomConversionRecord> AddUomConversionAsync(
            InventoryUomConversionRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = _nextId++;
                record.RowVersion = NextRowVersion();
                _uomConversions[(record.ItemId, record.UomCode.ToUpperInvariant())] = record;
                return Task.FromResult(record);
            }
        }

        public Task<WarehouseRecord?> GetWarehouseByIdAsync(long companyId, long warehouseId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_warehouses.GetValueOrDefault(warehouseId));
            }
        }

        public Task<IReadOnlyList<WarehouseRecord>> ListWarehousesAsync(long companyId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult<IReadOnlyList<WarehouseRecord>>(
                    _warehouses.Values.OrderBy(w => w.Code, StringComparer.Ordinal).ToArray());
            }
        }

        public Task<WarehouseRecord> CreateWarehouseAsync(
            WarehouseRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = _nextId++;
                record.RowVersion = NextRowVersion();
                _warehouses[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<IReadOnlyList<InventoryValuationPolicyRecord>> ListValuationPoliciesAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult<IReadOnlyList<InventoryValuationPolicyRecord>>(
                    _policies.OrderBy(p => p.EffectiveFromDate).ToArray());
            }
        }

        public Task<DateOnly?> GetLastPostedMovementDateAsync(long companyId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var postedDates = _ledgerEntries.Values
                    .Where(e => e.Status == (int)InventoryDocumentStatus.Posted)
                    .Select(e => e.MovementDate)
                    .ToArray();
                return Task.FromResult<DateOnly?>(postedDates.Length == 0 ? null : postedDates.Max());
            }
        }

        public Task<InventoryValuationPolicyRecord> SetValuationPolicyAsync(
            InventoryValuationPolicyRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = _nextId++;
                record.RowVersion = NextRowVersion();
                _policies.Add(record);
                return Task.FromResult(record);
            }
        }

        public Task<StockLedgerEntryRecord?> GetLedgerEntryByIdAsync(
            long companyId,
            long entryId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_ledgerEntries.GetValueOrDefault(entryId));
            }
        }

        public Task<StockBalanceRecord?> GetStockBalanceAsync(
            long companyId,
            long warehouseId,
            long itemId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_balances.GetValueOrDefault((warehouseId, itemId)));
            }
        }

        public Task<StockLedgerEntryRecord> PostReceiptAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            DateOnly movementDate,
            decimal quantityBaseUom,
            decimal enteredQuantity,
            string enteredUomCode,
            decimal unitCostInTxCurrency,
            string currencyCode,
            decimal exchangeRate,
            decimal landedCostBase,
            long offsetAccountId,
            string? batchOrSerialNumber,
            DateOnly? expiryDate,
            long? goodsReceiptLineId,
            long? supplierDocumentLineId,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeHash($"RCP|{warehouse.Id}|{item.Id}|{movementDate:yyyy-MM-dd}|{quantityBaseUom.ToString(CultureInfo.InvariantCulture)}|{unitCostInTxCurrency.ToString(CultureInfo.InvariantCulture)}|{currencyCode}|{exchangeRate.ToString(CultureInfo.InvariantCulture)}|{landedCostBase.ToString(CultureInfo.InvariantCulture)}|{offsetAccountId}|{description}");
                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureHashMatch(existing.RequestHash, requestHash);
                    return Task.FromResult(_ledgerEntries[existing.TargetId]);
                }

                var balance = GetOrCreateBalanceLocked(warehouse.Id, item.Id, occurredAtUtc);
                var calc = InventoryCostingEngine.ApplyReceipt(
                    balance.QuantityOnHand,
                    balance.TotalCostValue,
                    quantityBaseUom,
                    unitCostInTxCurrency,
                    exchangeRate,
                    landedCostBase,
                    baseCurrencyScale);

                var unitCostBase = decimal.Round(
                    calc.TotalReceiptCostBase / quantityBaseUom,
                    InventoryCostingEngine.AverageUnitCostScale,
                    CurrencyRules.MonetaryRounding);

                var docNo = $"GRN-{_nextDocSeq++:D6}";
                long? journalId = calc.TotalReceiptCostBase > 0m
                    ? PostJournalLocked(
                        movementDate,
                        description,
                        [
                            new PostedJournalLineRecord(item.InventoryAssetAccountId!.Value, calc.TotalReceiptCostBase, 0m, warehouse.BranchId, warehouse.CostCenterId),
                            new PostedJournalLineRecord(offsetAccountId, 0m, calc.TotalReceiptCostBase, warehouse.BranchId, warehouse.CostCenterId)
                        ])
                    : null;

                balance.QuantityOnHand = calc.QuantityOnHand;
                balance.TotalCostValue = calc.TotalCostValue;
                balance.AverageUnitCost = calc.AverageUnitCost;
                balance.LastMovementAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                var entry = new StockLedgerEntryRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    DocumentNumber = docNo,
                    MovementType = (int)StockMovementType.Receipt,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    MovementDate = movementDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = unitCostBase,
                    TotalCostBase = calc.TotalReceiptCostBase,
                    CurrencyCode = currencyCode,
                    ExchangeRate = exchangeRate,
                    LandedCostBase = calc.LandedCostBase,
                    BatchOrSerialNumber = batchOrSerialNumber,
                    JournalEntryId = journalId,
                    GoodsReceiptLineId = goodsReceiptLineId,
                    SupplierDocumentLineId = supplierDocumentLineId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[entry.Id] = entry;

                _costLayers.Add(new StockCostLayerRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    ReceiptLedgerEntryId = entry.Id,
                    BatchOrSerialNumber = batchOrSerialNumber,
                    ExpiryDate = expiryDate,
                    ReceivedAtUtc = occurredAtUtc,
                    OriginalQuantity = quantityBaseUom,
                    RemainingQuantity = quantityBaseUom,
                    UnitCostBase = unitCostBase,
                    RemainingValueBase = calc.TotalReceiptCostBase,
                    RowVersion = NextRowVersion()
                });

                _commands[commandId] = (requestHash, entry.Id);
                return Task.FromResult(entry);
            }
        }

        public async Task<StockLedgerEntryRecord> PostIssueAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly movementDate,
            decimal quantityBaseUom,
            decimal enteredQuantity,
            string enteredUomCode,
            long? customerDocumentLineId,
            string? batchOrSerialNumber,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            // Yield to exercise genuine thread-pool contention before serializing on the balance lock (matching UPDLOCK, HOLDLOCK).
            await Task.Yield();

            lock (_gate)
            {
                var requestHash = ComputeHash($"ISS|{warehouse.Id}|{item.Id}|{movementDate:yyyy-MM-dd}|{quantityBaseUom.ToString(CultureInfo.InvariantCulture)}|{enteredUomCode}|{customerDocumentLineId}|{description}");
                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureHashMatch(existing.RequestHash, requestHash);
                    return _ledgerEntries[existing.TargetId];
                }

                var balance = GetOrCreateBalanceLocked(warehouse.Id, item.Id, occurredAtUtc);
                var (issueCostBase, effectiveUnitCost) = ApplyOutboundCostingLocked(
                    warehouse.Id,
                    item.Id,
                    balance,
                    effectivePolicy,
                    quantityBaseUom,
                    baseCurrencyScale);

                var docNo = $"ISS-{_nextDocSeq++:D6}";
                long? journalId = issueCostBase > 0m
                    ? PostJournalLocked(
                        movementDate,
                        description,
                        [
                            new PostedJournalLineRecord(item.CogsAccountId!.Value, issueCostBase, 0m, warehouse.BranchId, warehouse.CostCenterId),
                            new PostedJournalLineRecord(item.InventoryAssetAccountId!.Value, 0m, issueCostBase, warehouse.BranchId, warehouse.CostCenterId)
                        ])
                    : null;

                balance.LastMovementAtUtc = occurredAtUtc;
                balance.LastIssueAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                var entry = new StockLedgerEntryRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    DocumentNumber = docNo,
                    MovementType = (int)StockMovementType.Issue,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    MovementDate = movementDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = effectiveUnitCost,
                    TotalCostBase = issueCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    BatchOrSerialNumber = batchOrSerialNumber,
                    JournalEntryId = journalId,
                    CustomerDocumentLineId = customerDocumentLineId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[entry.Id] = entry;
                _commands[commandId] = (requestHash, entry.Id);
                return entry;
            }
        }

        public Task<(StockLedgerEntryRecord TransferOut, StockLedgerEntryRecord TransferIn)> PostTransferAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord sourceWarehouse,
            WarehouseRecord destinationWarehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly transferDate,
            decimal quantityBaseUom,
            decimal enteredQuantity,
            string enteredUomCode,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeHash($"XFR|{sourceWarehouse.Id}|{destinationWarehouse.Id}|{item.Id}|{transferDate:yyyy-MM-dd}|{quantityBaseUom.ToString(CultureInfo.InvariantCulture)}|{enteredUomCode}|{description}");
                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureHashMatch(existing.RequestHash, requestHash);
                    var existingOut = _ledgerEntries[existing.TargetId];
                    var inDocNo = string.Concat(existingOut.DocumentNumber.AsSpan(0, existingOut.DocumentNumber.Length - 4), "-IN");
                    var existingIn = _ledgerEntries.Values.Single(e => e.DocumentNumber == inDocNo);
                    return Task.FromResult((existingOut, existingIn));
                }

                var sourceBalance = GetOrCreateBalanceLocked(sourceWarehouse.Id, item.Id, occurredAtUtc);
                var destBalance = GetOrCreateBalanceLocked(destinationWarehouse.Id, item.Id, occurredAtUtc);

                var (transferCostBase, effectiveUnitCost) = ApplyOutboundCostingLocked(
                    sourceWarehouse.Id,
                    item.Id,
                    sourceBalance,
                    effectivePolicy,
                    quantityBaseUom,
                    baseCurrencyScale);

                var destNewQty = destBalance.QuantityOnHand + quantityBaseUom;
                var destNewVal = CurrencyRules.RoundMonetary(destBalance.TotalCostValue + transferCostBase, baseCurrencyScale);
                destBalance.QuantityOnHand = destNewQty;
                destBalance.TotalCostValue = destNewVal;
                destBalance.AverageUnitCost = ComputeAverageUnitCost(destNewQty, destNewVal);
                destBalance.LastMovementAtUtc = occurredAtUtc;
                destBalance.UpdatedAtUtc = occurredAtUtc;
                destBalance.RowVersion = NextRowVersion();

                sourceBalance.LastMovementAtUtc = occurredAtUtc;
                sourceBalance.UpdatedAtUtc = occurredAtUtc;
                sourceBalance.RowVersion = NextRowVersion();

                var transferNo = $"WHT-{_nextDocSeq++:D6}";
                long? journalId = transferCostBase > 0m
                    ? PostJournalLocked(
                        transferDate,
                        description,
                        [
                            new PostedJournalLineRecord(item.InventoryAssetAccountId!.Value, transferCostBase, 0m, destinationWarehouse.BranchId, destinationWarehouse.CostCenterId),
                            new PostedJournalLineRecord(item.InventoryAssetAccountId!.Value, 0m, transferCostBase, sourceWarehouse.BranchId, sourceWarehouse.CostCenterId)
                        ])
                    : null;

                var transferOut = new StockLedgerEntryRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    DocumentNumber = $"{transferNo}-OUT",
                    MovementType = (int)StockMovementType.TransferOut,
                    WarehouseId = sourceWarehouse.Id,
                    ItemId = item.Id,
                    MovementDate = transferDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = effectiveUnitCost,
                    TotalCostBase = transferCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    JournalEntryId = journalId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };

                var transferIn = new StockLedgerEntryRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    DocumentNumber = $"{transferNo}-IN",
                    MovementType = (int)StockMovementType.TransferIn,
                    WarehouseId = destinationWarehouse.Id,
                    ItemId = item.Id,
                    MovementDate = transferDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = effectiveUnitCost,
                    TotalCostBase = transferCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    JournalEntryId = journalId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };

                _ledgerEntries[transferOut.Id] = transferOut;
                _ledgerEntries[transferIn.Id] = transferIn;
                _costLayers.Add(new StockCostLayerRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    WarehouseId = destinationWarehouse.Id,
                    ItemId = item.Id,
                    ReceiptLedgerEntryId = transferIn.Id,
                    ReceivedAtUtc = occurredAtUtc,
                    OriginalQuantity = quantityBaseUom,
                    RemainingQuantity = quantityBaseUom,
                    UnitCostBase = effectiveUnitCost,
                    RemainingValueBase = transferCostBase,
                    RowVersion = NextRowVersion()
                });

                _commands[commandId] = (requestHash, transferOut.Id);
                return Task.FromResult((transferOut, transferIn));
            }
        }

        public Task<StockLedgerEntryRecord> PostAdjustmentAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly adjustmentDate,
            decimal quantityDeltaBaseUom,
            decimal enteredQuantityDelta,
            string enteredUomCode,
            decimal? unitCostBaseIfIncrease,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeHash($"ADJ|{warehouse.Id}|{item.Id}|{adjustmentDate:yyyy-MM-dd}|{quantityDeltaBaseUom.ToString(CultureInfo.InvariantCulture)}|{unitCostBaseIfIncrease?.ToString(CultureInfo.InvariantCulture)}|{description}");
                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureHashMatch(existing.RequestHash, requestHash);
                    return Task.FromResult(_ledgerEntries[existing.TargetId]);
                }

                var balance = GetOrCreateBalanceLocked(warehouse.Id, item.Id, occurredAtUtc);
                var isIncrease = quantityDeltaBaseUom > 0m;
                var absQty = Math.Abs(quantityDeltaBaseUom);
                decimal totalCostBase;
                decimal effectiveUnitCost;

                if (isIncrease)
                {
                    var unitCost = unitCostBaseIfIncrease ?? (balance.QuantityOnHand > 0m ? balance.AverageUnitCost : 0m);
                    var calc = InventoryCostingEngine.ApplyReceipt(
                        balance.QuantityOnHand, balance.TotalCostValue, absQty, unitCost, 1m, 0m, baseCurrencyScale);
                    balance.QuantityOnHand = calc.QuantityOnHand;
                    balance.TotalCostValue = calc.TotalCostValue;
                    balance.AverageUnitCost = calc.AverageUnitCost;
                    totalCostBase = calc.TotalReceiptCostBase;
                    effectiveUnitCost = decimal.Round(totalCostBase / absQty, InventoryCostingEngine.AverageUnitCostScale, CurrencyRules.MonetaryRounding);
                }
                else
                {
                    (totalCostBase, effectiveUnitCost) = ApplyOutboundCostingLocked(
                        warehouse.Id, item.Id, balance, effectivePolicy, absQty, baseCurrencyScale);
                }

                balance.LastMovementAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                var docNo = $"ADJ-{_nextDocSeq++:D6}";
                long? journalId = totalCostBase > 0m
                    ? PostJournalLocked(
                        adjustmentDate,
                        description,
                        [
                            new PostedJournalLineRecord(isIncrease ? item.InventoryAssetAccountId!.Value : item.AdjustmentVarianceAccountId!.Value, totalCostBase, 0m, warehouse.BranchId, warehouse.CostCenterId),
                            new PostedJournalLineRecord(isIncrease ? item.AdjustmentVarianceAccountId!.Value : item.InventoryAssetAccountId!.Value, 0m, totalCostBase, warehouse.BranchId, warehouse.CostCenterId)
                        ])
                    : null;

                var entry = new StockLedgerEntryRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    DocumentNumber = docNo,
                    MovementType = (int)(isIncrease ? StockMovementType.AdjustmentIncrease : StockMovementType.AdjustmentDecrease),
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    MovementDate = adjustmentDate,
                    QuantityBaseUom = absQty,
                    EnteredQuantity = Math.Abs(enteredQuantityDelta),
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = effectiveUnitCost,
                    TotalCostBase = totalCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    JournalEntryId = journalId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[entry.Id] = entry;
                if (isIncrease)
                {
                    _costLayers.Add(new StockCostLayerRecord
                    {
                        Id = _nextId++,
                        CompanyId = companyId,
                        WarehouseId = warehouse.Id,
                        ItemId = item.Id,
                        ReceiptLedgerEntryId = entry.Id,
                        ReceivedAtUtc = occurredAtUtc,
                        OriginalQuantity = absQty,
                        RemainingQuantity = absQty,
                        UnitCostBase = effectiveUnitCost,
                        RemainingValueBase = totalCostBase,
                        RowVersion = NextRowVersion()
                    });
                }

                _commands[commandId] = (requestHash, entry.Id);
                return Task.FromResult(entry);
            }
        }

        public Task<StockLedgerEntryRecord> PostPartialReturnAsync(
            long companyId,
            Guid commandId,
            StockMovementType returnKind,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly returnDate,
            decimal quantityBaseUom,
            decimal enteredQuantity,
            string enteredUomCode,
            decimal originalUnitCostBase,
            long offsetAccountId,
            long? referenceDocumentLineId,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeHash($"RET|{(int)returnKind}|{warehouse.Id}|{item.Id}|{returnDate:yyyy-MM-dd}|{quantityBaseUom.ToString(CultureInfo.InvariantCulture)}|{originalUnitCostBase.ToString(CultureInfo.InvariantCulture)}|{offsetAccountId}|{description}");
                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureHashMatch(existing.RequestHash, requestHash);
                    return Task.FromResult(_ledgerEntries[existing.TargetId]);
                }

                var balance = GetOrCreateBalanceLocked(warehouse.Id, item.Id, occurredAtUtc);
                decimal ledgerTotalCost;
                decimal ledgerUnitCost;
                string docNo;
                long? journalId = null;

                if (returnKind == StockMovementType.SalesReturn)
                {
                    var sr = InventoryCostingEngine.EvaluateSalesReturn(
                        balance.QuantityOnHand,
                        balance.TotalCostValue,
                        quantityBaseUom,
                        originalUnitCostBase,
                        baseCurrencyScale);

                    balance.QuantityOnHand = sr.NewQuantityOnHand;
                    balance.TotalCostValue = sr.NewTotalCostValue;
                    balance.AverageUnitCost = sr.NewAverageUnitCost;
                    ledgerTotalCost = sr.RestoredInventoryValueBase;
                    ledgerUnitCost = decimal.Round(ledgerTotalCost / quantityBaseUom, InventoryCostingEngine.AverageUnitCostScale, CurrencyRules.MonetaryRounding);
                    docNo = $"GRN-{_nextDocSeq++:D6}";

                    if (ledgerTotalCost > 0m)
                    {
                        journalId = PostJournalLocked(
                            returnDate,
                            description,
                            [
                                new PostedJournalLineRecord(item.InventoryAssetAccountId!.Value, ledgerTotalCost, 0m, warehouse.BranchId, warehouse.CostCenterId),
                                new PostedJournalLineRecord(offsetAccountId, 0m, ledgerTotalCost, warehouse.BranchId, warehouse.CostCenterId)
                            ]);
                    }
                }
                else
                {
                    var pr = InventoryCostingEngine.EvaluatePurchaseReturn(
                        balance.QuantityOnHand,
                        balance.TotalCostValue,
                        quantityBaseUom,
                        originalUnitCostBase,
                        baseCurrencyScale);

                    if (effectivePolicy.Method == InventoryValuationMethod.Fifo)
                    {
                        DepleteFifoLayersBestEffortLocked(warehouse.Id, item.Id, quantityBaseUom, baseCurrencyScale);
                    }

                    balance.QuantityOnHand = pr.NewQuantityOnHand;
                    balance.TotalCostValue = pr.NewTotalCostValue;
                    balance.AverageUnitCost = pr.NewAverageUnitCost;
                    ledgerTotalCost = pr.InventoryCreditBase;
                    ledgerUnitCost = decimal.Round(ledgerTotalCost / quantityBaseUom, InventoryCostingEngine.AverageUnitCostScale, CurrencyRules.MonetaryRounding);
                    docNo = $"ISS-{_nextDocSeq++:D6}";

                    var lines = new List<PostedJournalLineRecord>();
                    if (pr.VendorCreditBase > 0m)
                    {
                        lines.Add(new PostedJournalLineRecord(offsetAccountId, pr.VendorCreditBase, 0m, warehouse.BranchId, warehouse.CostCenterId));
                    }

                    if (pr.InventoryCreditBase > 0m)
                    {
                        lines.Add(new PostedJournalLineRecord(item.InventoryAssetAccountId!.Value, 0m, pr.InventoryCreditBase, warehouse.BranchId, warehouse.CostCenterId));
                    }

                    if (pr.PriceVarianceBase != 0m)
                    {
                        lines.Add(new PostedJournalLineRecord(
                            item.AdjustmentVarianceAccountId!.Value,
                            pr.PriceVarianceBase < 0m ? -pr.PriceVarianceBase : 0m,
                            pr.PriceVarianceBase > 0m ? pr.PriceVarianceBase : 0m,
                            warehouse.BranchId,
                            warehouse.CostCenterId));
                    }

                    if (lines.Count >= 2)
                    {
                        journalId = PostJournalLocked(returnDate, description, lines);
                    }
                }

                balance.LastMovementAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                var entry = new StockLedgerEntryRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    DocumentNumber = docNo,
                    MovementType = (int)returnKind,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    MovementDate = returnDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = ledgerUnitCost,
                    TotalCostBase = ledgerTotalCost,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    JournalEntryId = journalId,
                    CustomerDocumentLineId = returnKind == StockMovementType.SalesReturn ? referenceDocumentLineId : null,
                    SupplierDocumentLineId = returnKind == StockMovementType.PurchaseReturn ? referenceDocumentLineId : null,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[entry.Id] = entry;

                if (returnKind == StockMovementType.SalesReturn)
                {
                    _costLayers.Add(new StockCostLayerRecord
                    {
                        Id = _nextId++,
                        CompanyId = companyId,
                        WarehouseId = warehouse.Id,
                        ItemId = item.Id,
                        ReceiptLedgerEntryId = entry.Id,
                        ReceivedAtUtc = occurredAtUtc,
                        OriginalQuantity = quantityBaseUom,
                        RemainingQuantity = quantityBaseUom,
                        UnitCostBase = ledgerUnitCost,
                        RemainingValueBase = ledgerTotalCost,
                        RowVersion = NextRowVersion()
                    });
                }

                _commands[commandId] = (requestHash, entry.Id);
                return Task.FromResult(entry);
            }
        }

        public Task<PhysicalInventoryCountRecord> RecordPhysicalCountAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly countDate,
            decimal countedQuantity,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string? notes,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeHash($"CNT|{warehouse.Id}|{item.Id}|{countDate:yyyy-MM-dd}|{countedQuantity.ToString(CultureInfo.InvariantCulture)}|{notes}");
                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureHashMatch(existing.RequestHash, requestHash);
                    return Task.FromResult(_physicalCounts[existing.TargetId]);
                }

                var balance = GetOrCreateBalanceLocked(warehouse.Id, item.Id, occurredAtUtc);
                var variance = InventoryCostingEngine.EvaluateCountVariance(
                    balance.QuantityOnHand,
                    countedQuantity,
                    balance.TotalCostValue,
                    baseCurrencyScale,
                    fallbackUnitCostBase: balance.AverageUnitCost);

                var docNo = $"ADJ-{_nextDocSeq++:D6}";
                long? adjustmentEntryId = null;
                long? journalId = null;

                if (variance.VarianceQuantity != 0m && variance.AdjustmentMovementType.HasValue)
                {
                    var isIncrease = variance.VarianceQuantity > 0m;
                    var absQty = Math.Abs(variance.VarianceQuantity);
                    var absVal = variance.AbsoluteVarianceValueBase;
                    var description = string.IsNullOrWhiteSpace(notes)
                        ? $"Physical count variance ({docNo})"
                        : notes;

                    if (!isIncrease && effectivePolicy.Method == InventoryValuationMethod.Fifo)
                    {
                        DepleteFifoLayersBestEffortLocked(warehouse.Id, item.Id, absQty, baseCurrencyScale);
                    }

                    balance.QuantityOnHand = variance.NewQuantityOnHand;
                    balance.TotalCostValue = variance.NewTotalCostValue;
                    balance.AverageUnitCost = variance.NewAverageUnitCost;
                    balance.LastMovementAtUtc = occurredAtUtc;
                    balance.UpdatedAtUtc = occurredAtUtc;
                    balance.RowVersion = NextRowVersion();

                    if (absVal > 0m)
                    {
                        journalId = PostJournalLocked(
                            countDate,
                            description,
                            [
                                new PostedJournalLineRecord(isIncrease ? item.InventoryAssetAccountId!.Value : item.AdjustmentVarianceAccountId!.Value, absVal, 0m, warehouse.BranchId, warehouse.CostCenterId),
                                new PostedJournalLineRecord(isIncrease ? item.AdjustmentVarianceAccountId!.Value : item.InventoryAssetAccountId!.Value, 0m, absVal, warehouse.BranchId, warehouse.CostCenterId)
                            ]);
                    }

                    var unitCost = decimal.Round(absVal / absQty, InventoryCostingEngine.AverageUnitCostScale, CurrencyRules.MonetaryRounding);
                    var adjEntry = new StockLedgerEntryRecord
                    {
                        Id = _nextId++,
                        CompanyId = companyId,
                        DocumentNumber = docNo,
                        MovementType = (int)variance.AdjustmentMovementType.Value,
                        WarehouseId = warehouse.Id,
                        ItemId = item.Id,
                        MovementDate = countDate,
                        QuantityBaseUom = absQty,
                        EnteredQuantity = absQty,
                        EnteredUomCode = item.BaseUomCode,
                        UnitCostBase = unitCost,
                        TotalCostBase = absVal,
                        CurrencyCode = baseCurrencyCode,
                        ExchangeRate = 1m,
                        LandedCostBase = 0m,
                        JournalEntryId = journalId,
                        Status = (int)InventoryDocumentStatus.Posted,
                        Description = description,
                        CreatedAtUtc = occurredAtUtc,
                        CreatedByUserId = userId,
                        RowVersion = NextRowVersion()
                    };
                    _ledgerEntries[adjEntry.Id] = adjEntry;
                    adjustmentEntryId = adjEntry.Id;

                    if (isIncrease)
                    {
                        _costLayers.Add(new StockCostLayerRecord
                        {
                            Id = _nextId++,
                            CompanyId = companyId,
                            WarehouseId = warehouse.Id,
                            ItemId = item.Id,
                            ReceiptLedgerEntryId = adjEntry.Id,
                            ReceivedAtUtc = occurredAtUtc,
                            OriginalQuantity = absQty,
                            RemainingQuantity = absQty,
                            UnitCostBase = unitCost,
                            RemainingValueBase = absVal,
                            RowVersion = NextRowVersion()
                        });
                    }
                }

                var countRecord = new PhysicalInventoryCountRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    CountNumber = $"CNT-{docNo}",
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    CountDate = countDate,
                    SystemQuantity = variance.SystemQuantity,
                    CountedQuantity = variance.CountedQuantity,
                    VarianceQuantity = variance.VarianceQuantity,
                    VarianceValueBase = variance.SignedVarianceValueBase,
                    AdjustmentLedgerEntryId = adjustmentEntryId,
                    JournalEntryId = journalId,
                    Status = (int)PhysicalCountStatus.Posted,
                    Notes = notes,
                    CreatedAtUtc = occurredAtUtc,
                    PostedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _physicalCounts[countRecord.Id] = countRecord;
                _commands[commandId] = (requestHash, countRecord.Id);
                return Task.FromResult(countRecord);
            }
        }

        public Task<StockLedgerEntryRecord> ReverseMovementAsync(
            long companyId,
            long entryId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            byte baseCurrencyScale,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeHash($"REV|{entryId}|{reversalDate:yyyy-MM-dd}|{reason}");
                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureHashMatch(existing.RequestHash, requestHash);
                    return Task.FromResult(_ledgerEntries[entryId]);
                }

                if (!_ledgerEntries.TryGetValue(entryId, out var entry))
                {
                    throw new InventoryDomainException(
                        InventoryService.LedgerEntryNotFoundErrorCode,
                        $"Stock ledger entry {entryId} was not found.");
                }

                if (!entry.RowVersion.SequenceEqual(expectedRowVersion))
                {
                    throw new InventoryDomainException(
                        "INV_CONCURRENCY_CONFLICT",
                        "Stock ledger entry has been modified concurrently.");
                }

                var balance = GetOrCreateBalanceLocked(entry.WarehouseId, entry.ItemId, occurredAtUtc);
                var movementType = (StockMovementType)entry.MovementType;
                var isInbound = movementType is StockMovementType.Receipt
                    or StockMovementType.TransferIn
                    or StockMovementType.AdjustmentIncrease
                    or StockMovementType.SalesReturn;

                if (isInbound)
                {
                    if (balance.QuantityOnHand < entry.QuantityBaseUom)
                    {
                        throw new InventoryDomainException(
                            InventoryService.ReversalInsufficientOnHandErrorCode,
                            $"Cannot reverse inbound movement '{entry.DocumentNumber}' when on-hand ({balance.QuantityOnHand}) is less than {entry.QuantityBaseUom}.");
                    }

                    var newQty = balance.QuantityOnHand - entry.QuantityBaseUom;
                    if (newQty == 0m)
                    {
                        balance.QuantityOnHand = 0m;
                        balance.TotalCostValue = 0m;
                        balance.AverageUnitCost = 0m;
                    }
                    else
                    {
                        var newVal = CurrencyRules.RoundMonetary(Math.Max(0m, balance.TotalCostValue - entry.TotalCostBase), baseCurrencyScale);
                        balance.QuantityOnHand = newQty;
                        balance.TotalCostValue = newVal;
                        balance.AverageUnitCost = ComputeAverageUnitCost(newQty, newVal);
                    }

                    var layer = _costLayers.SingleOrDefault(l => l.ReceiptLedgerEntryId == entry.Id);
                    if (layer is not null)
                    {
                        var qtyToReduce = Math.Min(layer.RemainingQuantity, entry.QuantityBaseUom);
                        layer.RemainingQuantity -= qtyToReduce;
                        layer.RemainingValueBase = layer.RemainingQuantity == 0m
                            ? 0m
                            : CurrencyRules.RoundMonetary(Math.Max(0m, layer.RemainingValueBase - entry.TotalCostBase), baseCurrencyScale);
                    }
                }
                else
                {
                    var newQty = balance.QuantityOnHand + entry.QuantityBaseUom;
                    var newVal = CurrencyRules.RoundMonetary(balance.TotalCostValue + entry.TotalCostBase, baseCurrencyScale);
                    balance.QuantityOnHand = newQty;
                    balance.TotalCostValue = newVal;
                    balance.AverageUnitCost = ComputeAverageUnitCost(newQty, newVal);
                }

                balance.LastMovementAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                long? reversalJournalId = null;
                if (entry.JournalEntryId.HasValue && _journalsById.TryGetValue(entry.JournalEntryId.Value, out var originalJournal))
                {
                    var reversedLines = originalJournal.Lines
                        .Select(l => new PostedJournalLineRecord(l.AccountId, l.Credit, l.Debit, l.BranchId, l.CostCenterId))
                        .ToArray();
                    reversalJournalId = PostJournalLocked(reversalDate, $"Reversal of {entry.DocumentNumber}: {reason}", reversedLines);
                }

                entry.Status = (int)InventoryDocumentStatus.Reversed;
                entry.RowVersion = NextRowVersion();

                var compensating = new StockLedgerEntryRecord
                {
                    Id = _nextId++,
                    CompanyId = companyId,
                    DocumentNumber = $"{entry.DocumentNumber}-REV",
                    MovementType = (int)(isInbound ? StockMovementType.PurchaseReturn : StockMovementType.SalesReturn),
                    WarehouseId = entry.WarehouseId,
                    ItemId = entry.ItemId,
                    MovementDate = reversalDate,
                    QuantityBaseUom = entry.QuantityBaseUom,
                    EnteredQuantity = entry.EnteredQuantity,
                    EnteredUomCode = entry.EnteredUomCode,
                    UnitCostBase = entry.UnitCostBase,
                    TotalCostBase = entry.TotalCostBase,
                    CurrencyCode = entry.CurrencyCode,
                    ExchangeRate = entry.ExchangeRate,
                    LandedCostBase = entry.LandedCostBase,
                    JournalEntryId = reversalJournalId,
                    ReversalOfEntryId = entry.Id,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = $"Reversal of {entry.DocumentNumber}: {reason}",
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[compensating.Id] = compensating;
                _commands[commandId] = (requestHash, entry.Id);
                return Task.FromResult(entry);
            }
        }

        public Task<InventoryValuationReportData?> LoadValuationReportDataAsync(
            long companyId,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            if (companyId != CompanyId)
            {
                return Task.FromResult<InventoryValuationReportData?>(null);
            }

            lock (_gate)
            {
                var activePolicy = _policies
                    .Where(p => p.EffectiveFromDate <= asOfDate)
                    .OrderByDescending(p => p.EffectiveFromDate)
                    .FirstOrDefault();

                var firstReceipts = _ledgerEntries.Values
                    .Where(e => e.Status == (int)InventoryDocumentStatus.Posted &&
                                e.MovementType is (int)StockMovementType.Receipt
                                    or (int)StockMovementType.TransferIn
                                    or (int)StockMovementType.AdjustmentIncrease)
                    .GroupBy(e => (e.WarehouseId, e.ItemId))
                    .ToDictionary(g => g.Key, g => (DateOnly?)g.Min(e => e.MovementDate));

                var balanceRows = _balances.Values
                    .Select(b => new InventoryValuationBalanceRow(
                        b,
                        _warehouses[b.WarehouseId],
                        _items[b.ItemId],
                        firstReceipts.GetValueOrDefault((b.WarehouseId, b.ItemId))))
                    .OrderBy(r => r.Warehouse.Code, StringComparer.Ordinal)
                    .ThenBy(r => r.Item.Sku, StringComparer.Ordinal)
                    .ToArray();

                var assetAccountIds = _items.Values
                    .Where(i => i.InventoryAssetAccountId.HasValue)
                    .Select(i => i.InventoryAssetAccountId!.Value)
                    .ToHashSet();

                var glBalance = _postedJournals
                    .Where(j => j.PostingDate <= asOfDate)
                    .SelectMany(j => j.Lines)
                    .Where(l => assetAccountIds.Contains(l.AccountId))
                    .Sum(l => l.Debit - l.Credit);

                return Task.FromResult<InventoryValuationReportData?>(new InventoryValuationReportData(
                    new InventoryCompanyContext(CompanyId, "JOD", 3),
                    activePolicy,
                    balanceRows,
                    glBalance));
            }
        }

        private StockBalanceRecord GetOrCreateBalanceLocked(long warehouseId, long itemId, DateTimeOffset nowUtc)
        {
            if (_balances.TryGetValue((warehouseId, itemId), out var existing))
            {
                return existing;
            }

            var created = new StockBalanceRecord
            {
                Id = _nextId++,
                CompanyId = CompanyId,
                WarehouseId = warehouseId,
                ItemId = itemId,
                QuantityOnHand = 0m,
                TotalCostValue = 0m,
                AverageUnitCost = 0m,
                UpdatedAtUtc = nowUtc,
                RowVersion = NextRowVersion()
            };
            _balances[(warehouseId, itemId)] = created;
            return created;
        }

        private (decimal TotalCostBase, decimal EffectiveUnitCostBase) ApplyOutboundCostingLocked(
            long warehouseId,
            long itemId,
            StockBalanceRecord balance,
            ValuationPolicyDefinition effectivePolicy,
            decimal quantityBaseUom,
            byte baseCurrencyScale)
        {
            if (effectivePolicy.Method == InventoryValuationMethod.WeightedAverage)
            {
                var wac = InventoryCostingEngine.ApplyIssue(
                    balance.QuantityOnHand,
                    balance.TotalCostValue,
                    quantityBaseUom,
                    effectivePolicy.AllowNegativeStock,
                    baseCurrencyScale);

                balance.QuantityOnHand = wac.QuantityOnHand;
                balance.TotalCostValue = wac.TotalCostValue;
                balance.AverageUnitCost = wac.AverageUnitCost;
                return (wac.IssueTotalCostBase, wac.EffectiveUnitCostBase);
            }

            var activeLayers = _costLayers
                .Where(l => l.WarehouseId == warehouseId && l.ItemId == itemId && l.RemainingQuantity > 0m)
                .OrderBy(l => l.ReceivedAtUtc)
                .ThenBy(l => l.Id)
                .ToArray();

            var layerMap = new Dictionary<Guid, StockCostLayerRecord>(activeLayers.Length);
            var inputs = new List<FifoLayerInput>(activeLayers.Length);
            foreach (var layer in activeLayers)
            {
                var guid = ToDeterministicGuid(layer.Id);
                layerMap[guid] = layer;
                inputs.Add(new FifoLayerInput(guid, layer.ReceivedAtUtc, layer.RemainingQuantity, layer.RemainingValueBase));
            }

            var consumption = InventoryCostingEngine.ConsumeFifoLayers(
                inputs,
                quantityBaseUom,
                effectivePolicy.AllowNegativeStock,
                baseCurrencyScale);

            foreach (var c in consumption.Consumptions)
            {
                var layer = layerMap[c.LayerId];
                if (c.LayerDepleted)
                {
                    layer.RemainingQuantity = 0m;
                    layer.RemainingValueBase = 0m;
                }
                else
                {
                    layer.RemainingQuantity -= c.ConsumedQuantity;
                    layer.RemainingValueBase = CurrencyRules.RoundMonetary(layer.RemainingValueBase - c.ConsumedValueBase, baseCurrencyScale);
                }
            }

            var newQty = balance.QuantityOnHand - quantityBaseUom;
            decimal issueCostBase;
            if (newQty == 0m)
            {
                issueCostBase = CurrencyRules.RoundMonetary(balance.TotalCostValue, baseCurrencyScale);
                balance.QuantityOnHand = 0m;
                balance.TotalCostValue = 0m;
                balance.AverageUnitCost = 0m;
            }
            else
            {
                issueCostBase = consumption.TotalCogsBase;
                var newVal = CurrencyRules.RoundMonetary(balance.TotalCostValue - issueCostBase, baseCurrencyScale);
                balance.QuantityOnHand = newQty;
                balance.TotalCostValue = newVal;
                balance.AverageUnitCost = ComputeAverageUnitCost(newQty, newVal);
            }

            var effectiveUnitCost = decimal.Round(
                issueCostBase / quantityBaseUom,
                InventoryCostingEngine.AverageUnitCostScale,
                CurrencyRules.MonetaryRounding);

            return (issueCostBase, effectiveUnitCost);
        }

        private void DepleteFifoLayersBestEffortLocked(
            long warehouseId,
            long itemId,
            decimal quantityBaseUom,
            byte baseCurrencyScale)
        {
            var activeLayers = _costLayers
                .Where(l => l.WarehouseId == warehouseId && l.ItemId == itemId && l.RemainingQuantity > 0m)
                .OrderBy(l => l.ReceivedAtUtc)
                .ThenBy(l => l.Id)
                .ToArray();

            if (activeLayers.Length == 0)
            {
                return;
            }

            var layerMap = new Dictionary<Guid, StockCostLayerRecord>(activeLayers.Length);
            var inputs = new List<FifoLayerInput>(activeLayers.Length);
            foreach (var layer in activeLayers)
            {
                var guid = ToDeterministicGuid(layer.Id);
                layerMap[guid] = layer;
                inputs.Add(new FifoLayerInput(guid, layer.ReceivedAtUtc, layer.RemainingQuantity, layer.RemainingValueBase));
            }

            var consumption = InventoryCostingEngine.ConsumeFifoLayers(
                inputs,
                quantityBaseUom,
                allowNegativeStock: true,
                baseCurrencyScale);

            foreach (var c in consumption.Consumptions)
            {
                var layer = layerMap[c.LayerId];
                if (c.LayerDepleted)
                {
                    layer.RemainingQuantity = 0m;
                    layer.RemainingValueBase = 0m;
                }
                else
                {
                    layer.RemainingQuantity -= c.ConsumedQuantity;
                    layer.RemainingValueBase = CurrencyRules.RoundMonetary(layer.RemainingValueBase - c.ConsumedValueBase, baseCurrencyScale);
                }
            }
        }

        private long PostJournalLocked(
            DateOnly postingDate,
            string description,
            IReadOnlyList<PostedJournalLineRecord> lines)
        {
            var journalId = _nextJournalId++;
            var journal = new PostedJournalRecord(journalId, postingDate, lines, description);
            _journalsById[journalId] = journal;
            _postedJournals.Add(journal);
            return journalId;
        }

        private byte[] NextRowVersion()
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteInt64BigEndian(bytes, _rowVersionSeq++);
            return bytes;
        }

        private static decimal ComputeAverageUnitCost(decimal qty, decimal totalValue) =>
            qty != 0m
                ? decimal.Round(totalValue / qty, InventoryCostingEngine.AverageUnitCostScale, CurrencyRules.MonetaryRounding)
                : 0m;

        private static Guid ToDeterministicGuid(long id)
        {
            Span<byte> bytes = stackalloc byte[16];
            BinaryPrimitives.WriteInt64BigEndian(bytes[..8], id);
            return new Guid(bytes);
        }

        private static string ComputeHash(string payload) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

        private static void EnsureHashMatch(string existingHash, string requestHash)
        {
            if (!string.Equals(existingHash, requestHash, StringComparison.Ordinal))
            {
                throw new InventoryDomainException(
                    "INV_COMMAND_ID_REUSE_MISMATCH",
                    "CommandId was already used with different request parameters.");
            }
        }
    }
}
