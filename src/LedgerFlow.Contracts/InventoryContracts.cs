namespace LedgerFlow.Contracts;

public sealed record CreateInventoryItemRequest(
    string Sku,
    string Name,
    string? CategoryCode,
    string BaseUomCode,
    bool IsStockable,
    string TrackingMode,
    long InventoryAssetAccountId,
    long CogsAccountId,
    long VarianceAccountId,
    long GrniAccountId,
    decimal ReorderPoint,
    decimal ReorderQuantity,
    int SlowMovingDays,
    int NonMovingDays);

public sealed record InventoryItemResponse(
    long Id,
    long CompanyId,
    string Sku,
    string Name,
    string? CategoryCode,
    string BaseUomCode,
    bool IsStockable,
    string TrackingMode,
    long InventoryAssetAccountId,
    long CogsAccountId,
    long VarianceAccountId,
    long GrniAccountId,
    decimal ReorderPoint,
    decimal ReorderQuantity,
    int SlowMovingDays,
    int NonMovingDays,
    bool IsActive,
    string RowVersion);

public sealed record AddUomConversionRequest(
    string UomCode,
    decimal ConversionFactor);

public sealed record UomConversionResponse(
    long Id,
    long ItemId,
    string UomCode,
    decimal ConversionFactor,
    bool IsActive,
    string RowVersion);

public sealed record CreateWarehouseRequest(
    string Code,
    string Name,
    long? BranchId,
    long? CostCenterId);

public sealed record WarehouseResponse(
    long Id,
    long CompanyId,
    string Code,
    string Name,
    long? BranchId,
    long? CostCenterId,
    bool IsActive,
    string RowVersion);

public sealed record SetValuationPolicyRequest(
    DateOnly EffectiveFromDate,
    string ValuationMethod,
    bool AllowNegativeStock,
    string? Notes);

public sealed record ValuationPolicyResponse(
    long Id,
    long CompanyId,
    DateOnly EffectiveFromDate,
    string ValuationMethod,
    bool AllowNegativeStock,
    string? Notes,
    DateTimeOffset CreatedAtUtc,
    string RowVersion);

public sealed record PostStockReceiptRequest(
    Guid CommandId,
    long WarehouseId,
    long ItemId,
    DateOnly MovementDate,
    decimal Quantity,
    string UomCode,
    decimal UnitCost,
    string CurrencyCode,
    decimal ExchangeRate,
    decimal LandedCostBase,
    long OffsetAccountId,
    string? BatchOrSerialNumber,
    DateOnly? ExpiryDate,
    long? GoodsReceiptLineId,
    long? SupplierDocumentLineId,
    string Description);

public sealed record PostStockIssueRequest(
    Guid CommandId,
    long WarehouseId,
    long ItemId,
    DateOnly MovementDate,
    decimal Quantity,
    string UomCode,
    long? CustomerDocumentLineId,
    string? BatchOrSerialNumber,
    string Description);

public sealed record PostStockTransferRequest(
    Guid CommandId,
    long SourceWarehouseId,
    long DestinationWarehouseId,
    long ItemId,
    DateOnly TransferDate,
    decimal Quantity,
    string UomCode,
    string Description);

public sealed record PostStockAdjustmentRequest(
    Guid CommandId,
    long WarehouseId,
    long ItemId,
    DateOnly AdjustmentDate,
    decimal QuantityDelta,
    string UomCode,
    decimal? UnitCostBaseIfIncrease,
    string Description);

public sealed record PostPartialReturnRequest(
    Guid CommandId,
    string ReturnKind,
    long WarehouseId,
    long ItemId,
    DateOnly ReturnDate,
    decimal Quantity,
    string UomCode,
    decimal OriginalUnitCostBase,
    long OffsetAccountId,
    long? ReferenceDocumentLineId,
    string Description);

public sealed record RecordPhysicalCountRequest(
    Guid CommandId,
    long WarehouseId,
    long ItemId,
    DateOnly CountDate,
    decimal CountedQuantity,
    string? Notes);

public sealed record ReverseStockMovementRequest(
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record StockLedgerEntryResponse(
    long Id,
    string DocumentNumber,
    string MovementType,
    long WarehouseId,
    long ItemId,
    DateOnly MovementDate,
    decimal QuantityBaseUom,
    decimal EnteredQuantity,
    string EnteredUomCode,
    decimal UnitCostBase,
    decimal TotalCostBase,
    string CurrencyCode,
    decimal ExchangeRate,
    decimal LandedCostBase,
    string? BatchOrSerialNumber,
    long? JournalEntryId,
    string Status,
    string Description,
    string RowVersion);

public sealed record StockTransferResponse(
    StockLedgerEntryResponse TransferOut,
    StockLedgerEntryResponse TransferIn);

public sealed record PhysicalCountResponse(
    long Id,
    string CountNumber,
    long WarehouseId,
    long ItemId,
    DateOnly CountDate,
    decimal SystemQuantity,
    decimal CountedQuantity,
    decimal VarianceQuantity,
    decimal VarianceValueBase,
    long? AdjustmentLedgerEntryId,
    long? JournalEntryId,
    string Status,
    string? Notes,
    string RowVersion);

public sealed record StockBalanceItemResponse(
    long WarehouseId,
    string WarehouseCode,
    long ItemId,
    string Sku,
    string ItemName,
    decimal QuantityOnHand,
    decimal AverageUnitCost,
    decimal TotalCostValue,
    decimal ReorderPoint,
    bool NeedsReorder,
    string SlowMovingClassification);

public sealed record InventoryValuationReportResponse(
    DateOnly AsOfDate,
    string BaseCurrencyCode,
    string ActiveValuationMethod,
    decimal TotalSubledgerValuation,
    decimal GlInventoryControlBalance,
    decimal ReconciliationDifference,
    bool IsReconciled,
    IReadOnlyList<StockBalanceItemResponse> Items);
