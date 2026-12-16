using LedgerFlow.Application.Documents;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Documents;

public sealed class EfDocumentEvidenceRecoveryStore(string? connectionString)
    : IDocumentEvidenceRecoveryStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<IReadOnlyList<DocumentEvidenceRecoveryReference>> ListReferencesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var rows = await (
                from version in context.DocumentEvidenceVersions.AsNoTracking()
                join evidence in context.DocumentEvidences.AsNoTracking()
                    on new { version.CompanyId, Id = version.DocumentEvidenceId }
                    equals new { evidence.CompanyId, evidence.Id }
                where version.CompanyId == companyId
                select new
                {
                    version.StorageKey,
                    version.ContentLengthBytes,
                    version.ContentHashSha256,
                    evidence.DeletionRequestedAtUtc,
                    evidence.DeletedAtUtc
                })
            .ToArrayAsync(cancellationToken);

        return rows
            .Select(row => new DocumentEvidenceRecoveryReference(
                row.StorageKey,
                row.ContentLengthBytes,
                row.ContentHashSha256,
                row.DeletedAtUtc is not null
                    ? DocumentEvidenceBinaryLifecycle.Deleted
                    : row.DeletionRequestedAtUtc is not null
                        ? DocumentEvidenceBinaryLifecycle.DeletionPending
                        : DocumentEvidenceBinaryLifecycle.Active))
            .ToArray();
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for document evidence recovery.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }
}
