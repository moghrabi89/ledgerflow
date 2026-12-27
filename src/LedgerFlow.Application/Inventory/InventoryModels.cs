using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Application.Inventory;

public sealed record InventoryActor(
    long UserId,
    long CompanyId,
    IReadOnlySet<string> Permissions,
    string? ClientMachine)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public sealed record CreateInventoryItemCommand(
    string Sku,
    string Name,
    string? CategoryCode,
    string BaseUomCode,
    bool IsStockable,
    InventoryItemTrackingMode TrackingMode,
    long InventoryAssetAccountId,
    long CogsAccountId,
    long VarianceAccountId,
    long GrniAccountId,
    decimal ReorderPoint,
    decimal ReorderQuantity,
    int SlowMovingDays = 90,
    int NonMovingDays = 180);

public sealed record InventoryItemView(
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

public sealed record AddUomConversionCommand(
    long ItemId,
    string UomCode,
    decimal ConversionFactor);

public sealed record UomConversionView(
    long Id,
    long ItemId,
    string UomCode,
    decimal ConversionFactor,
    bool IsActive,
    string RowVersion);

public sealed record CreateWarehouseCommand(
    string Code,
    string Name,
    long? BranchId,
    long? CostCenterId);

public sealed record WarehouseView(
    long Id,
    long CompanyId,
    string Code,
    string Name,
    long? BranchId,
    long? CostCenterId,
    bool IsActive,
    string RowVersion);

public sealed record SetValuationPolicyCommand(
    DateOnly EffectiveFromDate,
    InventoryValuationMethod ValuationMethod,
    bool AllowNegativeStock,
    string? Notes);

public sealed record ValuationPolicyView(
    long Id,
    long CompanyId,
    DateOnly EffectiveFromDate,
    string ValuationMethod,
    bool AllowNegativeStock,
    string? Notes,
    DateTimeOffset CreatedAtUtc,
    string RowVersion);

public sealed record PostStockReceiptCommand(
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

public sealed record PostStockIssueCommand(
    Guid CommandId,
    long WarehouseId,
    long ItemId,
    DateOnly MovementDate,
    decimal Quantity,
    string UomCode,
    long? CustomerDocumentLineId,
    string? BatchOrSerialNumber,
    string Description);

public sealed record PostStockTransferCommand(
    Guid CommandId,
    long SourceWarehouseId,
    long DestinationWarehouseId,
    long ItemId,
    DateOnly TransferDate,
    decimal Quantity,
    string UomCode,
    string Description);

public sealed record PostStockAdjustmentCommand(
    Guid CommandId,
    long WarehouseId,
    long ItemId,
    DateOnly AdjustmentDate,
    decimal QuantityDelta,
    string UomCode,
    decimal? UnitCostBaseIfIncrease,
    string Description);

public sealed record PostPartialReturnCommand(
    Guid CommandId,
    StockMovementType ReturnKind,
    long WarehouseId,
    long ItemId,
    DateOnly ReturnDate,
    decimal Quantity,
    string UomCode,
    decimal OriginalUnitCostBase,
    long OffsetAccountId,
    long? ReferenceDocumentLineId,
    string Description);

public sealed record RecordPhysicalCountCommand(
    Guid CommandId,
    long WarehouseId,
    long ItemId,
    DateOnly CountDate,
    decimal CountedQuantity,
    string? Notes);

public sealed record ReverseStockMovementCommand(
    long EntryId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record StockLedgerEntryView(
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

public sealed record StockTransferView(
    StockLedgerEntryView TransferOut,
    StockLedgerEntryView TransferIn);

public sealed record PhysicalCountView(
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

public sealed record StockBalanceItemView(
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

public sealed record InventoryValuationReportView(
    DateOnly AsOfDate,
    string BaseCurrencyCode,
    string ActiveValuationMethod,
    decimal TotalSubledgerValuation,
    decimal GlInventoryControlBalance,
    decimal ReconciliationDifference,
    bool IsReconciled,
    IReadOnlyList<StockBalanceItemView> Items);

public sealed record InventoryCompanyContext(
    long CompanyId,
    string BaseCurrencyCode,
    byte BaseCurrencyScale);

public sealed record InventoryCurrencyInfo(
    string Code,
    byte Scale,
    bool IsActive);

public sealed record InventoryGlAccountInfo(
    long Id,
    string Code,
    string Name,
    bool IsActive,
    bool IsPostingAccount,
    bool IsControlAccount,
    bool RequiresParty);

public sealed record InventoryValuationBalanceRow(
    StockBalanceRecord Balance,
    WarehouseRecord Warehouse,
    InventoryItemRecord Item,
    DateOnly? FirstReceiptDate);

public sealed record InventoryValuationReportData(
    InventoryCompanyContext Company,
    InventoryValuationPolicyRecord? ActivePolicy,
    IReadOnlyList<InventoryValuationBalanceRow> Balances,
    decimal GlInventoryControlBalance);
