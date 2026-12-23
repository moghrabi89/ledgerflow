namespace LedgerFlow.Domain.Taxes;

public sealed class TaxCodeRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public byte Direction { get; set; }
    public byte Treatment { get; set; }
    public byte SupplyLocation { get; set; }
    public long? TaxAccountId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public int? JoFotaraTaxCategory { get; set; }
    public string? JoFotaraExemptionReasonCode { get; set; }
    public string? JoFotaraExemptionReasonText { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class TaxRateVersionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long TaxCodeId { get; set; }
    public int Version { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public decimal RatePercent { get; set; }
    public decimal RecoverablePercent { get; set; }
    public byte Status { get; set; }
    public string Source { get; set; } = string.Empty;
    public string? SourceReference { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class JournalLineTaxFact
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long JournalEntryLineId { get; set; }
    public long TaxCodeId { get; set; }
    public long TaxRateVersionId { get; set; }
    public byte AdjustmentKind { get; set; }
    public byte PricingBasis { get; set; }
    public DateOnly TaxPointDate { get; set; }
    public DateOnly RateDate { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal NetAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal RecoverableTaxAmount { get; set; }
    public decimal NonRecoverableTaxAmount { get; set; }
    public long? ReversalOfTaxFactId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class TaxPeriodRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public byte Status { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? StatusChangedByUserId { get; set; }
    public DateTime? StatusChangedAtUtc { get; set; }
    public string? StatusReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class TaxRegimeActivationRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public bool IsActive { get; set; }
    public string AuthorityReference { get; set; } = string.Empty;
    public DateOnly AuthorityVerifiedOn { get; set; }
    public string ProfessionalReviewReference { get; set; } = string.Empty;
    public DateOnly ReviewValidUntil { get; set; }
    public long UpdatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
