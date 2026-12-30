namespace LedgerFlow.Domain.Entities;

public sealed class DeferredRevenueScheduleLine
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long DeferredRevenueContractId { get; set; }
    public int SequenceNo { get; set; }
    public DateOnly PeriodStartDate { get; set; }
    public DateOnly PeriodEndDate { get; set; }
    public DateOnly RecognitionDate { get; set; }
    public decimal Amount { get; set; }
    public byte Status { get; set; }
    public long? JournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public long? RecognizedByUserId { get; set; }
    public DateTimeOffset? RecognizedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
