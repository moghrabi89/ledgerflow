namespace LedgerFlow.Contracts.Inventory;

public sealed record PostInventoryNrvAdjustmentRequest(
    Guid CommandId,
    long InventoryItemId,
    long WarehouseId,
    DateOnly AdjustmentDate,
    decimal EstimatedSellingPricePerUnit,
    decimal EstimatedCompletionCostPerUnit,
    decimal EstimatedSellingCostPerUnit,
    long ContraInventoryAccountId,
    long ExpenseOrRecoveryAccountId,
    string? Notes);

public sealed record ReverseInventoryNrvAdjustmentRequest(
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason);

public sealed record InventoryNrvAdjustmentResponse(
    long Id,
    long CompanyId,
    long InventoryItemId,
    long WarehouseId,
    string AdjustmentNo,
    DateOnly AdjustmentDate,
    string Kind,
    decimal QuantityOnHand,
    decimal HistoricalUnitCost,
    decimal NetRealizableValuePerUnit,
    decimal AdjustmentAmount,
    decimal CumulativeWriteDownAfter,
    long ContraInventoryAccountId,
    long ExpenseOrRecoveryAccountId,
    long JournalEntryId,
    string Status,
    long? ReversalJournalEntryId,
    Guid CommandId,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ReversedByUserId,
    DateTimeOffset? ReversedAtUtc,
    string RowVersion);

public sealed record PostInventoryNrvAdjustmentResponse(
    bool AdjustmentPosted,
    InventoryNrvAdjustmentResponse? Adjustment);
