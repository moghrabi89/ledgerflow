namespace LedgerFlow.Contracts.Taxes;

public sealed record CreateWithholdingTaxRuleRequest(
    string Code,
    string NameEn,
    string NameAr,
    decimal RatePercent,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxLiabilityAccountId);

public sealed record PostWithholdingTaxTransactionRequest(
    Guid CommandId,
    long WithholdingTaxRuleId,
    long SupplierPartyId,
    long? SupplierDocumentId,
    DateOnly TransactionDate,
    decimal GrossAmount,
    long ExpenseOrPayableAccountId,
    string? Notes);

public sealed record ReverseWithholdingTaxTransactionRequest(
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason);

public sealed record MarkWithholdingTaxRemittedRequest(
    string RemittanceReference,
    DateTimeOffset? RemittedAtUtc = null);

public sealed record CreateCorporateTaxRuleRequest(
    string Code,
    string SectorName,
    decimal TaxRatePercent,
    decimal NationalContributionRatePercent,
    int LossCarryforwardLimitYears,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxExpenseAccountId,
    long TaxPayableAccountId);

public sealed record CreateAndPostCorporateTaxProvisionRequest(
    Guid CommandId,
    long FiscalYearId,
    long CorporateTaxRuleId,
    DateOnly AssessmentDate,
    decimal AccountingProfitBeforeTax,
    decimal NonDeductibleExpenses,
    decimal TaxExemptIncome,
    decimal PriorLossCarryforwardApplied,
    decimal AdvanceTaxPayments,
    decimal WithholdingTaxCredits,
    string? Notes);

public sealed record MarkCorporateTaxProvisionFiledRequest(
    string FilingReference,
    DateTimeOffset? FiledAtUtc = null);

public sealed record ReverseCorporateTaxProvisionRequest(
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason);

public sealed record WithholdingTaxRuleResponse(
    long Id,
    long CompanyId,
    string Code,
    string NameEn,
    string NameAr,
    decimal RatePercent,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxLiabilityAccountId,
    bool IsActive,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? UpdatedByUserId,
    DateTimeOffset? UpdatedAtUtc,
    string RowVersion);

public sealed record WithholdingTaxTransactionResponse(
    long Id,
    long CompanyId,
    string TransactionNo,
    long WithholdingTaxRuleId,
    long SupplierPartyId,
    long? SupplierDocumentId,
    DateOnly TransactionDate,
    decimal GrossAmount,
    decimal RatePercent,
    decimal WithheldAmount,
    decimal NetPayableAmount,
    long ExpenseOrPayableAccountId,
    long TaxLiabilityAccountId,
    long JournalEntryId,
    string Status,
    long? ReversalJournalEntryId,
    string? RemittanceReference,
    DateTimeOffset? RemittedAtUtc,
    Guid CommandId,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ReversedByUserId,
    DateTimeOffset? ReversedAtUtc,
    string RowVersion);

public sealed record CorporateTaxRuleResponse(
    long Id,
    long CompanyId,
    string Code,
    string SectorName,
    decimal TaxRatePercent,
    decimal NationalContributionRatePercent,
    int LossCarryforwardLimitYears,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference,
    long TaxExpenseAccountId,
    long TaxPayableAccountId,
    bool IsActive,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? UpdatedByUserId,
    DateTimeOffset? UpdatedAtUtc,
    string RowVersion);

public sealed record CorporateTaxProvisionResponse(
    long Id,
    long CompanyId,
    string ProvisionNo,
    long FiscalYearId,
    long CorporateTaxRuleId,
    DateOnly AssessmentDate,
    decimal AccountingProfitBeforeTax,
    decimal NonDeductibleExpenses,
    decimal TaxExemptIncome,
    decimal PriorLossCarryforwardApplied,
    decimal TaxableIncome,
    decimal CorporateTaxAmount,
    decimal NationalContributionAmount,
    decimal TotalTaxProvision,
    decimal AdvanceTaxPayments,
    decimal WithholdingTaxCredits,
    decimal NetTaxPayable,
    long? JournalEntryId,
    long? ReversalJournalEntryId,
    string Status,
    string? FilingReference,
    DateTimeOffset? FiledAtUtc,
    Guid CommandId,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? PostedByUserId,
    DateTimeOffset? PostedAtUtc,
    long? ReversedByUserId,
    DateTimeOffset? ReversedAtUtc,
    string RowVersion);
