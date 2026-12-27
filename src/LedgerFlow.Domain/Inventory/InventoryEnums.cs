namespace LedgerFlow.Domain.Inventory;

public enum InventoryValuationMethod : byte
{
    WeightedAverage = 1,
    Fifo = 2
}

public enum InventoryItemTrackingMode : byte
{
    None = 0,
    BatchLot = 1,
    Serial = 2
}

public enum StockMovementType : byte
{
    Receipt = 1,
    Issue = 2,
    TransferOut = 3,
    TransferIn = 4,
    AdjustmentIncrease = 5,
    AdjustmentDecrease = 6,
    SalesReturn = 7,
    PurchaseReturn = 8
}

public enum InventoryDocumentStatus : byte
{
    Draft = 1,
    Posted = 2,
    Reversed = 3
}

public enum PhysicalCountStatus : byte
{
    Open = 1,
    Posted = 2,
    Cancelled = 3
}

public enum SlowMovingClassification : byte
{
    Active = 1,
    SlowMoving = 2,
    NonMoving = 3
}
