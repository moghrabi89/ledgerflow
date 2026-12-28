namespace LedgerFlow.Application.FinancialStatements;

public interface IFinancialStatementService
{
    Task<FinancialStatementPackageDto> GeneratePackageAsync(
        FinancialStatementActor actor,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken);

    Task<FinancialStatementNotesDto> GetNotesAsync(
        FinancialStatementActor actor,
        long? fiscalYearId,
        DateOnly? asOfDate,
        CancellationToken cancellationToken);

    Task<FinancialStatementDrilldownDto> GetLineDrilldownAsync(
        FinancialStatementActor actor,
        FinancialStatementDrilldownQuery query,
        CancellationToken cancellationToken);

    Task<PublishedFinancialStatementPackageDetailDto> PublishPackageAsync(
        FinancialStatementActor actor,
        PublishFinancialStatementPackageCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryDto>> ListPublishedPackagesAsync(
        FinancialStatementActor actor,
        string? packageCode,
        long? fiscalYearId,
        CancellationToken cancellationToken);

    Task<PublishedFinancialStatementPackageDetailDto?> GetPublishedPackageAsync(
        FinancialStatementActor actor,
        long packageId,
        CancellationToken cancellationToken);
}
