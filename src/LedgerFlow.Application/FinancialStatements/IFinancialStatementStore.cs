namespace LedgerFlow.Application.FinancialStatements;

public interface IFinancialStatementStore
{
    Task<FinancialStatementPackageDto> GeneratePackageAsync(
        long companyId,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken);

    Task<FinancialStatementNotesDto> GetNotesAsync(
        long companyId,
        long? fiscalYearId,
        DateOnly asOfDate,
        CancellationToken cancellationToken);

    Task<FinancialStatementDrilldownDto> GetLineDrilldownAsync(
        long companyId,
        FinancialStatementDrilldownQuery query,
        CancellationToken cancellationToken);

    Task<PublishedFinancialStatementPackageDetailDto> PublishPackageAsync(
        long companyId,
        PublishFinancialStatementPackageCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        string? expectedContentSha256 = null);

    Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryDto>> ListPublishedPackagesAsync(
        long companyId,
        string? packageCode,
        long? fiscalYearId,
        CancellationToken cancellationToken);

    Task<PublishedFinancialStatementPackageDetailDto?> GetPublishedPackageAsync(
        long companyId,
        long packageId,
        CancellationToken cancellationToken);
}
