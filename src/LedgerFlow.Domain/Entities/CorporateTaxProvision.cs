namespace LedgerFlow.Domain.Entities;

public sealed class CorporateTaxProvision
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ProvisionNo { get; set; } = string.Empty;
    public long FiscalYearId { get; set; }
    public long CorporateTaxRuleId { get; set; }
    public DateOnly AssessmentDate { get; set; }
    public decimal AccountingProfitBeforeTax { get; set; }
    public decimal NonDeductibleExpenses { get; set; }
    public decimal TaxExemptIncome { get; set; }
    public decimal PriorLossCarryforwardApplied { get; set; }
    public decimal TaxableIncome { get; set; }
    public decimal CorporateTaxAmount { get; set; }
    public decimal NationalContributionAmount { get; set; }
    public decimal TotalTaxProvision { get; set; }
    public decimal AdvanceTaxPayments { get; set; }
    public decimal WithholdingTaxCredits { get; set; }
    public decimal NetTaxPayable { get; set; }
    public long? JournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public byte Status { get; set; }
    public string? FilingReference { get; set; }
    public DateTimeOffset? FiledAtUtc { get; set; }
    public Guid CommandId { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? PostedByUserId { get; set; }
    public DateTimeOffset? PostedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
