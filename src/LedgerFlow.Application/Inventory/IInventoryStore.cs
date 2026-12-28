using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Application.Inventory;

public interface IInventoryStore
{
    Task<InventoryCompanyContext?> GetCompanyContextAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<InventoryCurrencyInfo?> GetCurrencyAsync(
        long companyId,
        string currencyCode,
        CancellationToken cancellationToken);

    Task<decimal?> GetActiveExchangeRateAsync(
        long companyId,
        string transactionCurrencyCode,
        string baseCurrencyCode,
        DateOnly effectiveDate,
        CancellationToken cancellationToken);

    Task<InventoryGlAccountInfo?> GetGlAccountAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken);

    Task<InventoryItemRecord?> GetItemByIdAsync(
        long companyId,
        long itemId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<InventoryItemRecord>> ListItemsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<InventoryItemRecord> CreateItemAsync(
        InventoryItemRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<InventoryUomConversionRecord?> GetUomConversionAsync(
        long companyId,
        long itemId,
        string uomCode,
        CancellationToken cancellationToken);

    Task<InventoryUomConversionRecord> AddUomConversionAsync(
        InventoryUomConversionRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<WarehouseRecord?> GetWarehouseByIdAsync(
        long companyId,
        long warehouseId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WarehouseRecord>> ListWarehousesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<WarehouseRecord> CreateWarehouseAsync(
        WarehouseRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<InventoryValuationPolicyRecord>> ListValuationPoliciesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<DateOnly?> GetLastPostedMovementDateAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<InventoryValuationPolicyRecord> SetValuationPolicyAsync(
        InventoryValuationPolicyRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<StockLedgerEntryRecord?> GetLedgerEntryByIdAsync(
        long companyId,
        long entryId,
        CancellationToken cancellationToken);

    Task<StockBalanceRecord?> GetStockBalanceAsync(
        long companyId,
        long warehouseId,
        long itemId,
        CancellationToken cancellationToken);

    Task<StockLedgerEntryRecord> PostReceiptAsync(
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
        CancellationToken cancellationToken);

    Task<StockLedgerEntryRecord> PostIssueAsync(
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
        CancellationToken cancellationToken);

    Task<(StockLedgerEntryRecord TransferOut, StockLedgerEntryRecord TransferIn)> PostTransferAsync(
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
        CancellationToken cancellationToken);

    Task<StockLedgerEntryRecord> PostAdjustmentAsync(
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
        CancellationToken cancellationToken);

    Task<StockLedgerEntryRecord> PostPartialReturnAsync(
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
        CancellationToken cancellationToken);

    Task<PhysicalInventoryCountRecord> RecordPhysicalCountAsync(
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
        CancellationToken cancellationToken);

    Task<StockLedgerEntryRecord> ReverseMovementAsync(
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
        CancellationToken cancellationToken);

    Task<InventoryValuationReportData?> LoadValuationReportDataAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken);
}
