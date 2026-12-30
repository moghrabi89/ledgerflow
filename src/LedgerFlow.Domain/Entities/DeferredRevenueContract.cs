namespace LedgerFlow.Domain.Entities;

public sealed class DeferredRevenueContract
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ContractNo { get; set; } = string.Empty;
    public long CustomerPartyId { get; set; }
    public long? CustomerDocumentId { get; set; }
    public long DeferredRevenueAccountId { get; set; }
    public long RevenueAccountId { get; set; }
    public byte RecognitionMethod { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal RecognizedAmount { get; set; }
    public byte Status { get; set; }
    public Guid CommandId { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? CancelledByUserId { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
