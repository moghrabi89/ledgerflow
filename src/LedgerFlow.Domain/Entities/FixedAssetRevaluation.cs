namespace LedgerFlow.Domain.Entities;

public sealed class FixedAssetRevaluation
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FixedAssetId { get; set; }
    public string RevaluationNo { get; set; } = string.Empty;
    public DateOnly RevaluationDate { get; set; }
    public decimal PreviousCarryingAmount { get; set; }
    public decimal FairValue { get; set; }
    public decimal OciDelta { get; set; }
    public decimal PnlDelta { get; set; }
    public decimal NewRevaluationSurplus { get; set; }
    public long RevaluationSurplusAccountId { get; set; }
    public long RevaluationPnlAccountId { get; set; }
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
