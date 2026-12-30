namespace LedgerFlow.Domain.Entities;

public sealed class CorporateTaxRule
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string SectorName { get; set; } = string.Empty;
    public decimal TaxRatePercent { get; set; }
    public decimal NationalContributionRatePercent { get; set; }
    public int LossCarryforwardLimitYears { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public string AuthorityReference { get; set; } = string.Empty;
    public long TaxExpenseAccountId { get; set; }
    public long TaxPayableAccountId { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTimeOffset? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
