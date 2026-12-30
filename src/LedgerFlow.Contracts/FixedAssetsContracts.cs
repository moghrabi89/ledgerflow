namespace LedgerFlow.Contracts;

public sealed record CreateAssetCategoryRequest(
    string Code,
    string Name,
    int DefaultUsefulLifeMonths,
    string DefaultDepreciationMethod,
    decimal? DefaultDecliningBalanceRatePercent,
    long AssetCostAccountId,
    long AccumulatedDepreciationAccountId,
    long DepreciationExpenseAccountId,
    long DisposalGainAccountId,
    long DisposalLossAccountId,
    long ImpairmentLossAccountId);

public sealed record AssetCategoryResponse(
    long Id,
    long CompanyId,
    string Code,
    string Name,
    int DefaultUsefulLifeMonths,
    string DefaultDepreciationMethod,
    decimal? DefaultDecliningBalanceRatePercent,
    long AssetCostAccountId,
    long AccumulatedDepreciationAccountId,
    long DepreciationExpenseAccountId,
    long DisposalGainAccountId,
    long DisposalLossAccountId,
    long ImpairmentLossAccountId,
    bool IsActive,
    string RowVersion);

public sealed record CapitalizeFixedAssetRequest(
    Guid CommandId,
    string AssetCode,
    string Name,
    long CategoryId,
    long? ParentAssetId,
    string? SerialNumber,
    string? Location,
    string? CustodianName,
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? SupplierDocumentLineId,
    DateOnly AcquisitionDate,
    DateOnly InServiceDate,
    string CurrencyCode,
    decimal AcquisitionCostTransaction,
    decimal ExchangeRate,
    decimal SalvageValueBase,
    int? UsefulLifeMonths,
    string? DepreciationMethod,
    decimal? DecliningBalanceRatePercent,
    long OffsetAccountId,
    string Description);

public sealed record FixedAssetResponse(
    long Id,
    long CompanyId,
    string AssetCode,
    string Name,
    long CategoryId,
    long? ParentAssetId,
    string? SerialNumber,
    string? Location,
    string? CustodianName,
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? SupplierDocumentLineId,
    long? AcquisitionJournalEntryId,
    DateOnly AcquisitionDate,
    DateOnly InServiceDate,
    string AcquisitionCurrencyCode,
    decimal AcquisitionCostTransaction,
    decimal AcquisitionExchangeRate,
    decimal AcquisitionCostBase,
    decimal SalvageValueBase,
    int UsefulLifeMonths,
    string DepreciationMethod,
    decimal? DecliningBalanceRatePercent,
    decimal AccumulatedDepreciationBase,
    decimal ImpairmentTotalBase,
    decimal NetBookValueBase,
    int DepreciationPeriodsPosted,
    string Status,
    string RowVersion);

public sealed record RunPeriodDepreciationRequest(
    Guid CommandId,
    long AccountingPeriodId,
    DateOnly RunDate,
    string? Notes);

public sealed record DepreciationRunLineResponse(
    long Id,
    long FixedAssetId,
    string AssetCode,
    string AssetName,
    decimal DepreciationAmountBase,
    decimal AccumulatedDepreciationAfterBase,
    decimal NetBookValueAfterBase,
    bool WasProRata,
    bool WasCappedAtSalvage);

public sealed record DepreciationRunResponse(
    long Id,
    string RunNumber,
    long AccountingPeriodId,
    DateOnly RunDate,
    int AssetCount,
    decimal TotalDepreciationBase,
    long? JournalEntryId,
    string Status,
    IReadOnlyList<DepreciationRunLineResponse> Lines,
    string RowVersion);

public sealed record TransferFixedAssetRequest(
    DateOnly TransferDate,
    string? ToLocation,
    string? ToCustodianName,
    long? ToBranchId,
    long? ToDepartmentId,
    long? ToCostCenterId,
    long? ToProjectId,
    string Notes,
    string RowVersion,
    Guid? CommandId = null);

public sealed record AssetTransferResponse(
    long Id,
    long FixedAssetId,
    DateOnly TransferDate,
    string? FromLocation,
    string? ToLocation,
    string? FromCustodianName,
    string? ToCustodianName,
    long? FromBranchId,
    long? ToBranchId,
    long? FromDepartmentId,
    long? ToDepartmentId,
    long? FromCostCenterId,
    long? ToCostCenterId,
    long? FromProjectId,
    long? ToProjectId,
    string Notes,
    DateTimeOffset CreatedAtUtc);

public sealed record DisposeFixedAssetRequest(
    Guid CommandId,
    DateOnly DisposalDate,
    string DisposalKind,
    decimal ProceedsBase,
    long? ProceedsAccountId,
    string Reason,
    string RowVersion);

public sealed record AssetDisposalResponse(
    long Id,
    string DisposalNumber,
    long FixedAssetId,
    DateOnly DisposalDate,
    string DisposalKind,
    decimal ProceedsBase,
    decimal AcquisitionCostAtDisposalBase,
    decimal AccumulatedDepreciationAtDisposalBase,
    decimal NetBookValueAtDisposalBase,
    decimal GainOrLossBase,
    long? JournalEntryId,
    string Status,
    string Reason,
    string RowVersion);

public sealed record ImpairFixedAssetRequest(
    Guid CommandId,
    DateOnly ImpairmentDate,
    decimal ImpairmentAmountBase,
    string Reason,
    string RowVersion);

public sealed record AssetImpairmentResponse(
    long Id,
    string ImpairmentNumber,
    long FixedAssetId,
    DateOnly ImpairmentDate,
    decimal ImpairmentAmountBase,
    decimal NetBookValueBeforeBase,
    decimal NetBookValueAfterBase,
    long? JournalEntryId,
    string Status,
    string Reason,
    string RowVersion);

public sealed record ReverseFixedAssetEventRequest(
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record AssetRegisterSummaryItemResponse(
    long FixedAssetId,
    string AssetCode,
    string AssetName,
    string CategoryCode,
    string Status,
    DateOnly InServiceDate,
    decimal AcquisitionCostBase,
    decimal AccumulatedDepreciationBase,
    decimal ImpairmentTotalBase,
    decimal NetBookValueBase,
    decimal SalvageValueBase);

public sealed record FixedAssetRegisterReportResponse(
    DateOnly AsOfDate,
    string BaseCurrencyCode,
    int TotalAssetCount,
    int ActiveAssetCount,
    decimal SubledgerTotalCostBase,
    decimal SubledgerTotalAccumulatedDepreciationBase,
    decimal SubledgerTotalNetBookValueBase,
    decimal GlAssetCostBalanceBase,
    decimal GlAccumulatedDepreciationBalanceBase,
    decimal CostDifferenceBase,
    decimal AccumulatedDepreciationDifferenceBase,
    decimal NetBookValueDifferenceBase,
    bool IsReconciled,
    IReadOnlyList<AssetRegisterSummaryItemResponse> Assets);
