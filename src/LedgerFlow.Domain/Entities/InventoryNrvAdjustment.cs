namespace LedgerFlow.Domain.Entities;

public sealed class InventoryNrvAdjustment
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long InventoryItemId { get; set; }
    public long WarehouseId { get; set; }
    public string AdjustmentNo { get; set; } = string.Empty;
    public DateOnly AdjustmentDate { get; set; }
    public byte Kind { get; set; }
    public decimal QuantityOnHand { get; set; }
    public decimal HistoricalUnitCost { get; set; }
    public decimal NetRealizableValuePerUnit { get; set; }
    public decimal AdjustmentAmount { get; set; }
    public decimal CumulativeWriteDownAfter { get; set; }
    public long ContraInventoryAccountId { get; set; }
    public long ExpenseOrRecoveryAccountId { get; set; }
    public long JournalEntryId { get; set; }
    public byte Status { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public Guid CommandId { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
