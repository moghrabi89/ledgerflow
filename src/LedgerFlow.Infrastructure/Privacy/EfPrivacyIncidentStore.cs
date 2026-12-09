using System.Text.Json;
using LedgerFlow.Application.Privacy;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Privacy;

public sealed class EfPrivacyIncidentStore(string? connectionString) : IPrivacyIncidentStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<PrivacyIncidentPage> SearchAsync(
        long companyId,
        PrivacyIncidentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        IQueryable<PrivacyIncident> query = context.PrivacyIncidents
            .AsNoTracking()
            .Where(incident => incident.CompanyId == companyId);

        if (status is { } value)
        {
            query = query.Where(incident => incident.Status == (byte)value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(incident => incident.DiscoveredAtUtc)
            .ThenByDescending(incident => incident.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToArrayAsync(cancellationToken);

        return new(
            rows.Select(ToSnapshot).ToArray(),
            page,
            pageSize,
            totalCount);
    }

    public async Task<PrivacyIncidentSnapshot?> GetAsync(
        long companyId,
        long incidentId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.PrivacyIncidents
            .AsNoTracking()
            .SingleOrDefaultAsync(
                incident => incident.CompanyId == companyId && incident.Id == incidentId,
                cancellationToken);
        return entity is null ? null : ToSnapshot(entity);
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> CreateAsync(
        PrivacyGovernanceActor actor,
        PrivacyIncidentDefinition definition,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = new PrivacyIncident
        {
            CompanyId = actor.CompanyId,
            IncidentKey = definition.IncidentKey,
            Summary = definition.Summary,
            DiscoveredAtUtc = definition.DiscoveredAtUtc,
            Status = (byte)PrivacyIncidentStatus.Open,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PrivacyIncidents.Add(entity);
        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_INCIDENT_OPENED",
            null,
            new IncidentAuditState(entity.IncidentKey, entity.Status, null, null, false, false)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new(PrivacyGovernanceStoreStatus.Duplicate, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> AssessAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        PrivacyIncidentAssessmentDefinition definition,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await FindAsync(context, actor.CompanyId, incidentId, cancellationToken);
        if (entity is null)
        {
            return new(PrivacyGovernanceStoreStatus.NotFound, null);
        }

        if ((PrivacyIncidentStatus)entity.Status is not
            (PrivacyIncidentStatus.Open or PrivacyIncidentStatus.Assessed))
        {
            return new(PrivacyGovernanceStoreStatus.InvalidState, ToSnapshot(entity));
        }

        context.Entry(entity).Property(item => item.RowVersion).OriginalValue = expectedRowVersion;
        var before = AuditState(entity);

        entity.Status = (byte)PrivacyIncidentStatus.Assessed;
        entity.Severity = (byte)definition.Severity;
        entity.SeriousHarmLikely = definition.SeriousHarmLikely;
        entity.AffectedSubjectCount = definition.AffectedSubjectCount;
        entity.AffectedDataSummary = definition.AffectedDataSummary;
        entity.MitigationSummary = definition.MitigationSummary;
        entity.SubjectNotificationDueAtUtc = PrivacyIncidentRules.SubjectNotificationDueAtUtc(
            entity.DiscoveredAtUtc,
            definition.SeriousHarmLikely);
        entity.AuthorityNotificationDueAtUtc = PrivacyIncidentRules.AuthorityNotificationDueAtUtc(
            entity.DiscoveredAtUtc,
            definition.SeriousHarmLikely);
        entity.AssessedByUserId = actor.UserId;
        entity.AssessedAtUtc = actor.OccurredAtUtc;
        entity.UpdatedByUserId = actor.UserId;
        entity.UpdatedAtUtc = actor.OccurredAtUtc;

        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_INCIDENT_ASSESSED",
            before,
            AuditState(entity)));

        if (!await SaveMutationAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.ConcurrencyConflict, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> RecordNotificationsAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        PrivacyIncidentNotificationEvidence evidence,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await FindAsync(context, actor.CompanyId, incidentId, cancellationToken);
        if (entity is null)
        {
            return new(PrivacyGovernanceStoreStatus.NotFound, null);
        }

        if ((PrivacyIncidentStatus)entity.Status is not
            (PrivacyIncidentStatus.Assessed or PrivacyIncidentStatus.NotificationsRecorded))
        {
            return new(PrivacyGovernanceStoreStatus.InvalidState, ToSnapshot(entity));
        }

        context.Entry(entity).Property(item => item.RowVersion).OriginalValue = expectedRowVersion;
        var before = AuditState(entity);

        entity.SubjectsNotifiedAtUtc = evidence.SubjectsNotifiedAtUtc;
        entity.SubjectNotificationReference = evidence.SubjectNotificationReference;
        entity.AuthorityNotifiedAtUtc = evidence.AuthorityNotifiedAtUtc;
        entity.AuthorityNotificationReference = evidence.AuthorityNotificationReference;
        entity.Status = (byte)PrivacyIncidentStatus.NotificationsRecorded;
        entity.UpdatedByUserId = actor.UserId;
        entity.UpdatedAtUtc = actor.OccurredAtUtc;

        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_INCIDENT_NOTIFICATIONS_RECORDED",
            before,
            AuditState(entity)));

        if (!await SaveMutationAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.ConcurrencyConflict, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> CloseAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        string closureReference,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await FindAsync(context, actor.CompanyId, incidentId, cancellationToken);
        if (entity is null)
        {
            return new(PrivacyGovernanceStoreStatus.NotFound, null);
        }

        if (!entity.SeriousHarmLikely.HasValue ||
            !PrivacyIncidentRules.CanClose(
                (PrivacyIncidentStatus)entity.Status,
                entity.SeriousHarmLikely.Value,
                entity.SubjectsNotifiedAtUtc,
                entity.AuthorityNotifiedAtUtc))
        {
            return new(PrivacyGovernanceStoreStatus.InvalidState, ToSnapshot(entity));
        }

        context.Entry(entity).Property(item => item.RowVersion).OriginalValue = expectedRowVersion;
        var before = AuditState(entity);

        entity.Status = (byte)PrivacyIncidentStatus.Closed;
        entity.ClosedByUserId = actor.UserId;
        entity.ClosedAtUtc = actor.OccurredAtUtc;
        entity.ClosureReference = closureReference;
        entity.UpdatedByUserId = actor.UserId;
        entity.UpdatedAtUtc = actor.OccurredAtUtc;

        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_INCIDENT_CLOSED",
            before,
            AuditState(entity)));

        if (!await SaveMutationAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.ConcurrencyConflict, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for privacy incident access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new(options);
    }

    private static Task<PrivacyIncident?> FindAsync(
        LedgerFlowDbContext context,
        long companyId,
        long incidentId,
        CancellationToken cancellationToken) =>
        context.PrivacyIncidents.SingleOrDefaultAsync(
            incident => incident.CompanyId == companyId && incident.Id == incidentId,
            cancellationToken);

    private static async Task<bool> SaveMutationAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static AuditEvent NewAudit(
        PrivacyGovernanceActor actor,
        string eventType,
        IncidentAuditState? before,
        IncidentAuditState after) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = "PrivacyIncident",
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(after)
        };

    private static IncidentAuditState AuditState(PrivacyIncident entity) =>
        new(
            entity.IncidentKey,
            entity.Status,
            entity.Severity,
            entity.SeriousHarmLikely,
            entity.SubjectsNotifiedAtUtc.HasValue,
            entity.AuthorityNotifiedAtUtc.HasValue);

    private static PrivacyIncidentSnapshot ToSnapshot(PrivacyIncident entity) =>
        new(
            entity.Id,
            entity.IncidentKey,
            entity.Summary,
            entity.DiscoveredAtUtc,
            (PrivacyIncidentStatus)entity.Status,
            entity.Severity is { } severity ? (PrivacyIncidentSeverity)severity : null,
            entity.SeriousHarmLikely,
            entity.AffectedSubjectCount,
            entity.AffectedDataSummary,
            entity.MitigationSummary,
            entity.SubjectNotificationDueAtUtc,
            entity.AuthorityNotificationDueAtUtc,
            entity.SubjectsNotifiedAtUtc,
            entity.SubjectNotificationReference,
            entity.AuthorityNotifiedAtUtc,
            entity.AuthorityNotificationReference,
            entity.AssessedAtUtc,
            entity.ClosedAtUtc,
            entity.ClosureReference,
            entity.RowVersion.ToArray());

    private sealed record IncidentAuditState(
        string IncidentKey,
        byte Status,
        byte? Severity,
        bool? SeriousHarmLikely,
        bool SubjectsNotified,
        bool AuthorityNotified);
}
