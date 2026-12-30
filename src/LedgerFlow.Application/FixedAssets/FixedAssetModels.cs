using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Application.FixedAssets;

public sealed record FixedAssetActor(
    long UserId,
    long CompanyId,
    IReadOnlySet<string> Permissions,
    string? ClientMachine)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public sealed record CreateAssetCategoryCommand(
    string Code,
    string Name,
    int DefaultUsefulLifeMonths,
    DepreciationMethod DefaultDepreciationMethod,
    decimal? DefaultDecliningBalanceRatePercent,
    long AssetCostAccountId,
    long AccumulatedDepreciationAccountId,
    long DepreciationExpenseAccountId,
    long DisposalGainAccountId,
    long DisposalLossAccountId,
    long ImpairmentLossAccountId);

public sealed record AssetCategoryView(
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

public sealed record CapitalizeFixedAssetCommand(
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
    DepreciationMethod? DepreciationMethod,
    decimal? DecliningBalanceRatePercent,
    long OffsetAccountId,
    string Description);

public sealed record FixedAssetView(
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

public sealed record ReverseCapitalizationCommand(
    long AssetId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record RunPeriodDepreciationCommand(
    Guid CommandId,
    long AccountingPeriodId,
    DateOnly RunDate,
    string? Notes);

public sealed record DepreciationRunLineView(
    long Id,
    long FixedAssetId,
    string AssetCode,
    string AssetName,
    decimal DepreciationAmountBase,
    decimal AccumulatedDepreciationAfterBase,
    decimal NetBookValueAfterBase,
    bool WasProRata,
    bool WasCappedAtSalvage);

public sealed record DepreciationRunView(
    long Id,
    string RunNumber,
    long AccountingPeriodId,
    DateOnly RunDate,
    int AssetCount,
    decimal TotalDepreciationBase,
    long? JournalEntryId,
    string Status,
    IReadOnlyList<DepreciationRunLineView> Lines,
    string RowVersion);

public sealed record ReverseDepreciationRunCommand(
    long DepreciationRunId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record TransferFixedAssetCommand(
    long AssetId,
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

public sealed record AssetTransferView(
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

public sealed record DisposeFixedAssetCommand(
    long AssetId,
    Guid CommandId,
    DateOnly DisposalDate,
    AssetDisposalKind DisposalKind,
    decimal ProceedsBase,
    long? ProceedsAccountId,
    string Reason,
    string RowVersion);

public sealed record AssetDisposalView(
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

public sealed record ReverseDisposalCommand(
    long DisposalId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record ImpairFixedAssetCommand(
    long AssetId,
    Guid CommandId,
    DateOnly ImpairmentDate,
    decimal ImpairmentAmountBase,
    string Reason,
    string RowVersion);

public sealed record AssetImpairmentView(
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

public sealed record AssetRegisterSummaryItemView(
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

public sealed record FixedAssetRegisterReportView(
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
    IReadOnlyList<AssetRegisterSummaryItemView> Assets);

public sealed record FixedAssetCompanyContext(
    long CompanyId,
    string BaseCurrencyCode,
    byte BaseCurrencyScale);

public sealed record FixedAssetCurrencyInfo(
    string Code,
    byte Scale,
    bool IsActive);

public sealed record FixedAssetGlAccountInfo(
    long Id,
    string Code,
    string Name,
    bool IsActive,
    bool IsPostingAccount,
    bool IsControlAccount,
    bool RequiresParty);

public sealed record FixedAssetDetailsRow(
    FixedAssetRecord Asset,
    decimal ImpairmentTotalBase,
    int DepreciationPeriodsPosted);

public sealed record FixedAssetDepreciationLineDetail(
    FixedAssetDepreciationLineRecord Line,
    string AssetCode,
    string AssetName);

public sealed record FixedAssetDepreciationRunResult(
    FixedAssetDepreciationRunRecord Run,
    IReadOnlyList<FixedAssetDepreciationLineDetail> Lines);

public sealed record FixedAssetRegisterRow(
    FixedAssetRecord Asset,
    string CategoryCode,
    decimal ImpairmentTotalBase);

public sealed record FixedAssetRegisterReportData(
    FixedAssetCompanyContext Company,
    IReadOnlyList<FixedAssetRegisterRow> Assets,
    decimal GlAssetCostBalanceBase,
    decimal GlAccumulatedDepreciationBalanceBase);
