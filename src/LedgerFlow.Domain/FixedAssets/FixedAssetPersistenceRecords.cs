namespace LedgerFlow.Domain.FixedAssets;

public sealed class FixedAssetCategoryRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public string? Description { get; set; }
    public int DefaultUsefulLifeMonths { get; set; }
    public byte DefaultDepreciationMethod { get; set; }
    public decimal? DefaultDecliningBalanceRatePercent { get; set; }
    public long AssetCostAccountId { get; set; }
    public long AccumulatedDepreciationAccountId { get; set; }
    public long DepreciationExpenseAccountId { get; set; }
    public long DisposalGainAccountId { get; set; }
    public long DisposalLossAccountId { get; set; }
    public long ImpairmentLossAccountId { get; set; }
    public long? AccumulatedImpairmentAccountId { get; set; }
    public long? RevaluationSurplusAccountId { get; set; }
    public long? RevaluationGainLossAccountId { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class FixedAssetRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string AssetCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public string? Description { get; set; }
    public string? SerialNumber { get; set; }
    public long CategoryId { get; set; }
    public long? ParentAssetId { get; set; }
    public long? BranchId { get; set; }
    public long? DepartmentId { get; set; }
    public long? CostCenterId { get; set; }
    public long? ProjectId { get; set; }
    public string? Location { get; set; }
    public string? Custodian { get; set; }
    public DateOnly AcquisitionDate { get; set; }
    public DateOnly InServiceDate { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal ExchangeRate { get; set; }
    public decimal AcquisitionCostTransaction { get; set; }
    public decimal AcquisitionCostBase { get; set; }
    public decimal SalvageValueBase { get; set; }
    public decimal AccumulatedDepreciationBase { get; set; }
    public decimal NetBookValueBase { get; set; }
    public decimal CumulativeRevaluationSurplus { get; set; }
    public decimal PriorRevaluationLossInPnl { get; set; }
    public decimal CumulativeImpairment { get; set; }
    public int UsefulLifeMonths { get; set; }
    public byte DepreciationMethod { get; set; }
    public decimal? DecliningBalanceRatePercent { get; set; }
    public byte Status { get; set; }
    public long? SupplierDocumentLineId { get; set; }
    public long? AcquisitionJournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public long? LastDepreciationPeriodId { get; set; }
    public DateOnly? DisposedDate { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class FixedAssetDepreciationRunRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RunNumber { get; set; } = string.Empty;
    public long AccountingPeriodId { get; set; }
    public DateOnly RunDate { get; set; }
    public byte Status { get; set; }
    public int AssetCount { get; set; }
    public decimal TotalDepreciationBase { get; set; }
    public long? JournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public string? ReversalReason { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? PostedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class FixedAssetDepreciationLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long DepreciationRunId { get; set; }
    public long FixedAssetId { get; set; }
    public decimal DepreciationAmountBase { get; set; }
    public decimal AccumulatedDepreciationBeforeBase { get; set; }
    public decimal AccumulatedDepreciationAfterBase { get; set; }
    public decimal NetBookValueBeforeBase { get; set; }
    public decimal NetBookValueAfterBase { get; set; }
    public bool WasProRata { get; set; }
    public bool WasCappedAtSalvage { get; set; }
    public bool BecameFullyDepreciated { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class FixedAssetTransferRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FixedAssetId { get; set; }
    public DateOnly TransferDate { get; set; }
    public long? FromBranchId { get; set; }
    public long? ToBranchId { get; set; }
    public long? FromDepartmentId { get; set; }
    public long? ToDepartmentId { get; set; }
    public long? FromCostCenterId { get; set; }
    public long? ToCostCenterId { get; set; }
    public long? FromProjectId { get; set; }
    public long? ToProjectId { get; set; }
    public string? FromLocation { get; set; }
    public string? ToLocation { get; set; }
    public string? FromCustodian { get; set; }
    public string? ToCustodian { get; set; }
    public string? Reason { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class FixedAssetDisposalRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string DisposalNumber { get; set; } = string.Empty;
    public long FixedAssetId { get; set; }
    public byte DisposalKind { get; set; }
    public DateOnly DisposalDate { get; set; }
    public decimal AcquisitionCostBase { get; set; }
    public decimal AccumulatedDepreciationBase { get; set; }
    public decimal NetBookValueBase { get; set; }
    public decimal ProceedsBase { get; set; }
    public decimal GainOrLossBase { get; set; }
    public long? ProceedsAccountId { get; set; }
    public long? JournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public string? ReversalReason { get; set; }
    public byte Status { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? PostedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class FixedAssetImpairmentRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ImpairmentNumber { get; set; } = string.Empty;
    public long FixedAssetId { get; set; }
    public DateOnly ImpairmentDate { get; set; }
    public decimal ImpairmentAmountBase { get; set; }
    public decimal AccumulatedDepreciationBeforeBase { get; set; }
    public decimal AccumulatedDepreciationAfterBase { get; set; }
    public decimal NetBookValueBeforeBase { get; set; }
    public decimal NetBookValueAfterBase { get; set; }
    public long? JournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public string? ReversalReason { get; set; }
    public byte Status { get; set; }
    public string? Reason { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? PostedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
