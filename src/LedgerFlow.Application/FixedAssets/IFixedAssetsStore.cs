using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Application.FixedAssets;

public interface IFixedAssetsStore
{
    Task<FixedAssetCompanyContext?> GetCompanyContextAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<FixedAssetCurrencyInfo?> GetCurrencyAsync(
        long companyId,
        string currencyCode,
        CancellationToken cancellationToken);

    Task<decimal?> GetActiveExchangeRateAsync(
        long companyId,
        string transactionCurrencyCode,
        string baseCurrencyCode,
        DateOnly effectiveDate,
        CancellationToken cancellationToken);

    Task<FixedAssetGlAccountInfo?> GetGlAccountAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken);

    Task<FixedAssetCategoryRecord?> GetCategoryByIdAsync(
        long companyId,
        long categoryId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<FixedAssetCategoryRecord>> ListCategoriesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<FixedAssetCategoryRecord> CreateCategoryAsync(
        FixedAssetCategoryRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetDetailsRow?> GetAssetByIdAsync(
        long companyId,
        long assetId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<FixedAssetDetailsRow>> ListAssetsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<FixedAssetDetailsRow> CapitalizeAssetAsync(
        long companyId,
        Guid commandId,
        FixedAssetCategoryRecord category,
        string assetCode,
        string name,
        long? parentAssetId,
        string? serialNumber,
        string? location,
        string? custodianName,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? supplierDocumentLineId,
        DateOnly acquisitionDate,
        DateOnly inServiceDate,
        string currencyCode,
        decimal acquisitionCostTransaction,
        decimal exchangeRate,
        decimal acquisitionCostBase,
        decimal salvageValueBase,
        int usefulLifeMonths,
        DepreciationMethod depreciationMethod,
        decimal? decliningBalanceRatePercent,
        long offsetAccountId,
        string baseCurrencyCode,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetDetailsRow> ReverseCapitalizationAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetDepreciationRunResult> RunPeriodDepreciationAsync(
        long companyId,
        Guid commandId,
        long accountingPeriodId,
        DateOnly runDate,
        string? notes,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetDepreciationRunResult> ReverseDepreciationRunAsync(
        long companyId,
        long depreciationRunId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetTransferRecord> TransferAssetAsync(
        long companyId,
        long assetId,
        DateOnly transferDate,
        string? toLocation,
        string? toCustodianName,
        long? toBranchId,
        long? toDepartmentId,
        long? toCostCenterId,
        long? toProjectId,
        string notes,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null);

    Task<FixedAssetDisposalRecord> DisposeAssetAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly disposalDate,
        AssetDisposalKind disposalKind,
        decimal proceedsBase,
        long? proceedsAccountId,
        string reason,
        byte[] expectedRowVersion,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetDisposalRecord> ReverseDisposalAsync(
        long companyId,
        long disposalId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetImpairmentRecord> ImpairAssetAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly impairmentDate,
        decimal impairmentAmountBase,
        string reason,
        byte[] expectedRowVersion,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetRegisterReportData?> LoadRegisterReportDataAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken);
}
