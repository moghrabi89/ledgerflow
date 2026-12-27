namespace LedgerFlow.Application.FixedAssets;

public interface IFixedAssetsService
{
    Task<AssetCategoryView> CreateCategoryAsync(
        FixedAssetActor actor,
        CreateAssetCategoryCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AssetCategoryView>> ListCategoriesAsync(
        FixedAssetActor actor,
        CancellationToken cancellationToken);

    Task<FixedAssetView> CapitalizeAssetAsync(
        FixedAssetActor actor,
        CapitalizeFixedAssetCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<FixedAssetView>> ListAssetsAsync(
        FixedAssetActor actor,
        CancellationToken cancellationToken);

    Task<FixedAssetView?> GetAssetAsync(
        FixedAssetActor actor,
        long assetId,
        CancellationToken cancellationToken);

    Task<FixedAssetView> ReverseCapitalizationAsync(
        FixedAssetActor actor,
        ReverseCapitalizationCommand command,
        CancellationToken cancellationToken);

    Task<DepreciationRunView> RunPeriodDepreciationAsync(
        FixedAssetActor actor,
        RunPeriodDepreciationCommand command,
        CancellationToken cancellationToken);

    Task<DepreciationRunView> ReverseDepreciationRunAsync(
        FixedAssetActor actor,
        ReverseDepreciationRunCommand command,
        CancellationToken cancellationToken);

    Task<AssetTransferView> TransferAssetAsync(
        FixedAssetActor actor,
        TransferFixedAssetCommand command,
        CancellationToken cancellationToken);

    Task<AssetDisposalView> DisposeAssetAsync(
        FixedAssetActor actor,
        DisposeFixedAssetCommand command,
        CancellationToken cancellationToken);

    Task<AssetDisposalView> ReverseDisposalAsync(
        FixedAssetActor actor,
        ReverseDisposalCommand command,
        CancellationToken cancellationToken);

    Task<AssetImpairmentView> ImpairAssetAsync(
        FixedAssetActor actor,
        ImpairFixedAssetCommand command,
        CancellationToken cancellationToken);

    Task<FixedAssetRegisterReportView> GetRegisterReportAsync(
        FixedAssetActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken);
}
