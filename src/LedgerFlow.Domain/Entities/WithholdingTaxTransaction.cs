namespace LedgerFlow.Domain.Entities;

public sealed class WithholdingTaxTransaction
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string TransactionNo { get; set; } = string.Empty;
    public long WithholdingTaxRuleId { get; set; }
    public long SupplierPartyId { get; set; }
    public long? SupplierDocumentId { get; set; }
    public DateOnly TransactionDate { get; set; }
    public decimal GrossAmount { get; set; }
    public decimal RatePercent { get; set; }
    public decimal WithheldAmount { get; set; }
    public decimal NetPayableAmount { get; set; }
    public long ExpenseOrPayableAccountId { get; set; }
    public long TaxLiabilityAccountId { get; set; }
    public long JournalEntryId { get; set; }
    public byte Status { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public string? RemittanceReference { get; set; }
    public DateTimeOffset? RemittedAtUtc { get; set; }
    public Guid CommandId { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
