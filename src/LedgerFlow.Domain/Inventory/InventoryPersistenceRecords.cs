namespace LedgerFlow.Domain.Inventory;

public sealed class InventoryItemRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public string? Description { get; set; }
    public string BaseUomCode { get; set; } = string.Empty;
    public bool IsStockable { get; set; }
    public int TrackingMode { get; set; }
    public long? InventoryAssetAccountId { get; set; }
    public long? CogsAccountId { get; set; }
    public long? AdjustmentVarianceAccountId { get; set; }
    public long? GrniAccountId { get; set; }
    public decimal ReorderPoint { get; set; }
    public decimal ReorderQuantity { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class InventoryUomConversionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ItemId { get; set; }
    public string UomCode { get; set; } = string.Empty;
    public decimal ConversionFactor { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class WarehouseRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public long? BranchId { get; set; }
    public long? CostCenterId { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class InventoryValuationPolicyRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public DateOnly EffectiveFromDate { get; set; }
    public int ValuationMethod { get; set; }
    public bool AllowNegativeStock { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class StockBalanceRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long WarehouseId { get; set; }
    public long ItemId { get; set; }
    public decimal QuantityOnHand { get; set; }
    public decimal TotalCostValue { get; set; }
    public decimal AverageUnitCost { get; set; }
    public DateTimeOffset? LastMovementAtUtc { get; set; }
    public DateTimeOffset? LastIssueAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class StockCostLayerRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long WarehouseId { get; set; }
    public long ItemId { get; set; }
    public long? ReceiptLedgerEntryId { get; set; }
    public string? BatchOrSerialNumber { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public decimal OriginalQuantity { get; set; }
    public decimal RemainingQuantity { get; set; }
    public decimal UnitCostBase { get; set; }
    public decimal RemainingValueBase { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class StockLedgerEntryRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public int MovementType { get; set; }
    public long WarehouseId { get; set; }
    public long ItemId { get; set; }
    public DateOnly MovementDate { get; set; }
    public decimal QuantityBaseUom { get; set; }
    public decimal EnteredQuantity { get; set; }
    public string EnteredUomCode { get; set; } = string.Empty;
    public decimal UnitCostBase { get; set; }
    public decimal TotalCostBase { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal ExchangeRate { get; set; }
    public decimal LandedCostBase { get; set; }
    public string? BatchOrSerialNumber { get; set; }
    public long? JournalEntryId { get; set; }
    public long? GoodsReceiptLineId { get; set; }
    public long? SupplierDocumentLineId { get; set; }
    public long? CustomerDocumentLineId { get; set; }
    public long? ReversalOfEntryId { get; set; }
    public int Status { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long CreatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PhysicalInventoryCountRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string CountNumber { get; set; } = string.Empty;
    public long WarehouseId { get; set; }
    public long ItemId { get; set; }
    public DateOnly CountDate { get; set; }
    public decimal SystemQuantity { get; set; }
    public decimal CountedQuantity { get; set; }
    public decimal VarianceQuantity { get; set; }
    public decimal VarianceValueBase { get; set; }
    public long? AdjustmentLedgerEntryId { get; set; }
    public long? JournalEntryId { get; set; }
    public int Status { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? PostedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
