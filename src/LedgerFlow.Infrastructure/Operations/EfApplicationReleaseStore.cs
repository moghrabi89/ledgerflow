using System.Data;
using System.Text.Json;
using LedgerFlow.Application.Operations;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Operations;

public sealed class EfApplicationReleaseStore(string? connectionString) : IApplicationReleaseStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<ApplicationReleaseSnapshot?> GetLatestAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var release = await context.ApplicationReleases
            .AsNoTracking()
            .Where(candidate => candidate.CompanyId == companyId)
            .OrderByDescending(candidate => candidate.InstalledAtUtc)
            .ThenByDescending(candidate => candidate.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return release is null ? null : ToSnapshot(release);
    }

    public async Task<ApplicationReleaseStoreWriteResult> RecordAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        ApplicationReleaseMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var companyExists = await context.Companies
            .AsNoTracking()
            .AnyAsync(candidate => candidate.Id == companyId, cancellationToken);

        if (!companyExists)
        {
            return new ApplicationReleaseStoreWriteResult(
                ApplicationReleaseStoreWriteStatus.CompanyNotFound,
                null);
        }

        var candidates = await context.ApplicationReleases
            .AsNoTracking()
            .Where(candidate =>
                candidate.CompanyId == companyId &&
                candidate.ApplicationVersion == mutation.ApplicationVersion &&
                candidate.SchemaVersion == mutation.SchemaVersion)
            .OrderByDescending(candidate => candidate.Id)
            .ToArrayAsync(cancellationToken);

        foreach (var candidate in candidates)
        {
            var provenance = ParseProvenance(candidate.Notes);
            if (candidate.BuildSha256.SequenceEqual(mutation.ArtifactSha256) &&
                string.Equals(provenance.ApiVersion, mutation.ApiVersion, StringComparison.Ordinal) &&
                string.Equals(provenance.GitCommitSha, mutation.GitCommitSha, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(cancellationToken);
                return new ApplicationReleaseStoreWriteResult(
                    ApplicationReleaseStoreWriteStatus.AlreadyRecorded,
                    ToSnapshot(candidate));
            }
        }

        var release = new ApplicationRelease
        {
            CompanyId = companyId,
            ApplicationVersion = mutation.ApplicationVersion,
            SchemaVersion = mutation.SchemaVersion,
            BuildSha256 = mutation.ArtifactSha256.ToArray(),
            InstalledAtUtc = occurredAtUtc,
            InstalledByUserId = userId,
            Notes = SerializeProvenance(
                mutation.ApiVersion,
                mutation.GitCommitSha,
                mutation.OperatorNotes)
        };

        context.ApplicationReleases.Add(release);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "APPLICATION_RELEASE_RECORDED",
            EntityType = "ApplicationRelease",
            EntityId = release.Id,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = JsonSerializer.Serialize(new ApplicationReleaseAuditState(
                release.ApplicationVersion,
                mutation.ApiVersion,
                release.SchemaVersion,
                mutation.GitCommitSha,
                Convert.ToHexString(release.BuildSha256).ToLowerInvariant()))
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new ApplicationReleaseStoreWriteResult(
            ApplicationReleaseStoreWriteStatus.Recorded,
            ToSnapshot(release));
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for application release access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private static ApplicationReleaseSnapshot ToSnapshot(ApplicationRelease release)
    {
        var provenance = ParseProvenance(release.Notes);
        return new ApplicationReleaseSnapshot(
            release.Id,
            release.CompanyId,
            release.ApplicationVersion,
            provenance.ApiVersion,
            release.SchemaVersion,
            provenance.GitCommitSha,
            release.BuildSha256.ToArray(),
            release.InstalledAtUtc,
            release.InstalledByUserId,
            provenance.OperatorNotes);
    }

    private static string SerializeProvenance(
        string apiVersion,
        string gitCommitSha,
        string? operatorNotes) =>
        JsonSerializer.Serialize(new ApplicationReleaseProvenance(
            1,
            apiVersion,
            gitCommitSha,
            operatorNotes));

    private static ApplicationReleaseProvenance ParseProvenance(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return new ApplicationReleaseProvenance(0, string.Empty, string.Empty, null);
        }

        try
        {
            return JsonSerializer.Deserialize<ApplicationReleaseProvenance>(notes)
                   ?? new ApplicationReleaseProvenance(0, string.Empty, string.Empty, notes);
        }
        catch (JsonException)
        {
            return new ApplicationReleaseProvenance(0, string.Empty, string.Empty, notes);
        }
    }

    private sealed record ApplicationReleaseProvenance(
        int FormatVersion,
        string ApiVersion,
        string GitCommitSha,
        string? OperatorNotes);

    private sealed record ApplicationReleaseAuditState(
        string ApplicationVersion,
        string ApiVersion,
        string SchemaVersion,
        string GitCommitSha,
        string ArtifactSha256);
}
