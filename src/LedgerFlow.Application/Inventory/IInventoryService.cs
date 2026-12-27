namespace LedgerFlow.Application.Inventory;

public interface IInventoryService
{
    Task<InventoryItemView> CreateItemAsync(
        InventoryActor actor,
        CreateInventoryItemCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<InventoryItemView>> ListItemsAsync(
        InventoryActor actor,
        CancellationToken cancellationToken);

    Task<UomConversionView> AddUomConversionAsync(
        InventoryActor actor,
        AddUomConversionCommand command,
        CancellationToken cancellationToken);

    Task<WarehouseView> CreateWarehouseAsync(
        InventoryActor actor,
        CreateWarehouseCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WarehouseView>> ListWarehousesAsync(
        InventoryActor actor,
        CancellationToken cancellationToken);

    Task<ValuationPolicyView> SetValuationPolicyAsync(
        InventoryActor actor,
        SetValuationPolicyCommand command,
        CancellationToken cancellationToken);

    Task<ValuationPolicyView?> GetActiveValuationPolicyAsync(
        InventoryActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken);

    Task<StockLedgerEntryView> PostReceiptAsync(
        InventoryActor actor,
        PostStockReceiptCommand command,
        CancellationToken cancellationToken);

    Task<StockLedgerEntryView> PostIssueAsync(
        InventoryActor actor,
        PostStockIssueCommand command,
        CancellationToken cancellationToken);

    Task<StockTransferView> PostTransferAsync(
        InventoryActor actor,
        PostStockTransferCommand command,
        CancellationToken cancellationToken);

    Task<StockLedgerEntryView> PostAdjustmentAsync(
        InventoryActor actor,
        PostStockAdjustmentCommand command,
        CancellationToken cancellationToken);

    Task<StockLedgerEntryView> PostPartialReturnAsync(
        InventoryActor actor,
        PostPartialReturnCommand command,
        CancellationToken cancellationToken);

    Task<PhysicalCountView> RecordPhysicalCountAsync(
        InventoryActor actor,
        RecordPhysicalCountCommand command,
        CancellationToken cancellationToken);

    Task<StockLedgerEntryView> ReverseMovementAsync(
        InventoryActor actor,
        ReverseStockMovementCommand command,
        CancellationToken cancellationToken);

    Task<InventoryValuationReportView> GetValuationReportAsync(
        InventoryActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken);
}
