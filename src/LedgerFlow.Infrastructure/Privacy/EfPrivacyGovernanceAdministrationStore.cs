using System.Text.Json;
using LedgerFlow.Application.Privacy;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Privacy;

public sealed class EfPrivacyGovernanceAdministrationStore(string? connectionString)
    : IPrivacyGovernanceAdministrationStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<IReadOnlyList<PrivacyRetentionPolicySnapshot>> ListRetentionPoliciesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var rows = await context.PrivacyRetentionPolicies
            .AsNoTracking()
            .Where(policy => policy.CompanyId == companyId)
            .OrderByDescending(policy => policy.EffectiveFrom)
            .ThenBy(policy => policy.PolicyKey)
            .ToArrayAsync(cancellationToken);

        return rows.Select(ToSnapshot).ToArray();
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyRetentionPolicySnapshot>> CreateRetentionPolicyAsync(
        PrivacyGovernanceActor actor,
        RetentionPolicyDefinition definition,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = new PrivacyRetentionPolicy
        {
            CompanyId = actor.CompanyId,
            PolicyKey = definition.PolicyKey,
            MinimumClassification = (byte)definition.MinimumClassification,
            EffectiveFrom = definition.EffectiveFrom,
            EffectiveTo = definition.EffectiveTo,
            RetentionDays = definition.RetentionDays,
            IsActive = true,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PrivacyRetentionPolicies.Add(entity);
        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_RETENTION_POLICY_CREATED",
            "PrivacyRetentionPolicy",
            null,
            new
            {
                definition.PolicyKey,
                MinimumClassification = (byte)definition.MinimumClassification,
                definition.EffectiveFrom,
                definition.EffectiveTo,
                definition.RetentionDays
            }));

        if (!await SaveCreateAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.Duplicate, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>> PlaceLegalHoldAsync(
        PrivacyGovernanceActor actor,
        PlacePrivacyLegalHoldCommand command,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var recordExists = await context.PrivacyGovernedRecords
            .AsNoTracking()
            .AnyAsync(
                record =>
                    record.CompanyId == actor.CompanyId &&
                    record.Id == command.PrivacyGovernedRecordId,
                cancellationToken);

        if (!recordExists)
        {
            return new(PrivacyGovernanceStoreStatus.InvalidReference, null);
        }

        var entity = new PrivacyLegalHold
        {
            CompanyId = actor.CompanyId,
            PrivacyGovernedRecordId = command.PrivacyGovernedRecordId,
            HoldKey = command.HoldKey,
            Reason = command.Reason,
            PlacedAtUtc = actor.OccurredAtUtc,
            PlacedByUserId = actor.UserId
        };

        context.PrivacyLegalHolds.Add(entity);
        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_LEGAL_HOLD_PLACED",
            "PrivacyLegalHold",
            null,
            new
            {
                command.HoldKey,
                command.PrivacyGovernedRecordId
            }));

        if (!await SaveCreateAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.Duplicate, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>> ReleaseLegalHoldAsync(
        PrivacyGovernanceActor actor,
        long legalHoldId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.PrivacyLegalHolds
            .SingleOrDefaultAsync(
                hold => hold.CompanyId == actor.CompanyId && hold.Id == legalHoldId,
                cancellationToken);

        if (entity is null)
        {
            return new(PrivacyGovernanceStoreStatus.NotFound, null);
        }

        if (entity.ReleasedAtUtc is not null)
        {
            return new(PrivacyGovernanceStoreStatus.InvalidState, ToSnapshot(entity));
        }

        context.Entry(entity).Property(hold => hold.RowVersion).OriginalValue = expectedRowVersion;
        var before = new
        {
            entity.HoldKey,
            entity.PrivacyGovernedRecordId,
            Released = false
        };

        entity.ReleasedAtUtc = actor.OccurredAtUtc;
        entity.ReleasedByUserId = actor.UserId;
        entity.ReleaseReason = reason;

        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_LEGAL_HOLD_RELEASED",
            "PrivacyLegalHold",
            before,
            new
            {
                entity.HoldKey,
                entity.PrivacyGovernedRecordId,
                Released = true
            },
            reason));

        if (!await SaveMutationAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.ConcurrencyConflict, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<IReadOnlyList<PrivacyNoticeVersionSnapshot>> ListNoticeVersionsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var rows = await context.PrivacyNoticeVersions
            .AsNoTracking()
            .Where(notice => notice.CompanyId == companyId)
            .OrderByDescending(notice => notice.EffectiveFrom)
            .ThenBy(notice => notice.NoticeKey)
            .ThenBy(notice => notice.Version)
            .ToArrayAsync(cancellationToken);

        return rows.Select(ToSnapshot).ToArray();
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyNoticeVersionSnapshot>> CreateNoticeVersionAsync(
        PrivacyGovernanceActor actor,
        PrivacyNoticeVersionDefinition definition,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = new PrivacyNoticeVersion
        {
            CompanyId = actor.CompanyId,
            NoticeKey = definition.NoticeKey,
            Version = definition.Version,
            ContentHashSha256 = definition.ContentHashSha256,
            PublishedAtUtc = definition.PublishedAtUtc,
            EffectiveFrom = definition.EffectiveFrom,
            EffectiveTo = definition.EffectiveTo,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PrivacyNoticeVersions.Add(entity);
        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_NOTICE_VERSION_CREATED",
            "PrivacyNoticeVersion",
            null,
            new
            {
                definition.NoticeKey,
                definition.Version,
                definition.ContentHashSha256,
                definition.EffectiveFrom,
                definition.EffectiveTo
            }));

        if (!await SaveCreateAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.Duplicate, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<IReadOnlyList<PrivacyProcessingActivitySnapshot>> ListProcessingActivitiesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var rows = await context.PrivacyProcessingActivities
            .AsNoTracking()
            .Where(activity => activity.CompanyId == companyId)
            .OrderByDescending(activity => activity.EffectiveFrom)
            .ThenBy(activity => activity.ActivityKey)
            .ToArrayAsync(cancellationToken);

        return rows.Select(ToSnapshot).ToArray();
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyProcessingActivitySnapshot>> CreateProcessingActivityAsync(
        PrivacyGovernanceActor actor,
        PrivacyProcessingActivityDefinition definition,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var referencesValid =
            await context.PrivacyRetentionPolicies.AsNoTracking().AnyAsync(
                policy =>
                    policy.CompanyId == actor.CompanyId &&
                    policy.Id == definition.RetentionPolicyId,
                cancellationToken) &&
            await context.PrivacyNoticeVersions.AsNoTracking().AnyAsync(
                notice =>
                    notice.CompanyId == actor.CompanyId &&
                    notice.Id == definition.PrivacyNoticeVersionId,
                cancellationToken);

        if (!referencesValid)
        {
            return new(PrivacyGovernanceStoreStatus.InvalidReference, null);
        }

        var entity = new PrivacyProcessingActivity
        {
            CompanyId = actor.CompanyId,
            ActivityKey = definition.ActivityKey,
            ActivityName = definition.ActivityName,
            Purpose = definition.Purpose,
            LegalBasisKey = definition.LegalBasisKey,
            DataCategorySummary = definition.DataCategorySummary,
            DataSubjectCategorySummary = definition.DataSubjectCategorySummary,
            RecipientSummary = definition.RecipientSummary,
            CrossBorderTransfer = definition.CrossBorderTransfer,
            TransferDestinationSummary = definition.TransferDestinationSummary,
            SecurityMeasureSummary = definition.SecurityMeasureSummary,
            Classification = (byte)definition.Classification,
            RetentionPolicyId = definition.RetentionPolicyId,
            PrivacyNoticeVersionId = definition.PrivacyNoticeVersionId,
            ConsentRequired = definition.ConsentRequired,
            ControllerName = definition.ControllerName,
            ControllerContactReference = definition.ControllerContactReference,
            ProcessorName = definition.ProcessorName,
            ProcessorContactReference = definition.ProcessorContactReference,
            DpoName = definition.DpoName,
            DpoContactReference = definition.DpoContactReference,
            RiskLevel = (byte)definition.RiskLevel,
            DpiaStatus = (byte)definition.DpiaStatus,
            DpiaReference = definition.DpiaReference,
            EffectiveFrom = definition.EffectiveFrom,
            EffectiveTo = definition.EffectiveTo,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PrivacyProcessingActivities.Add(entity);
        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_PROCESSING_ACTIVITY_CREATED",
            "PrivacyProcessingActivity",
            null,
            new
            {
                definition.ActivityKey,
                Classification = (byte)definition.Classification,
                definition.ConsentRequired,
                RiskLevel = (byte)definition.RiskLevel,
                DpiaStatus = (byte)definition.DpiaStatus,
                definition.EffectiveFrom,
                definition.EffectiveTo
            }));

        if (!await SaveCreateAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.Duplicate, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<IReadOnlyList<PrivacyConsentSnapshot>> ListConsentsAsync(
        long companyId,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var rows = await context.PrivacyConsentRecords
            .AsNoTracking()
            .Where(consent =>
                consent.CompanyId == companyId &&
                consent.SubjectType == subjectType &&
                consent.SubjectId == subjectId)
            .OrderByDescending(consent => consent.GrantedAtUtc)
            .ThenByDescending(consent => consent.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(ToSnapshot).ToArray();
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>> GrantConsentAsync(
        PrivacyGovernanceActor actor,
        PrivacyConsentGrantDefinition definition,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var activity = await context.PrivacyProcessingActivities
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == actor.CompanyId &&
                    candidate.Id == definition.ProcessingActivityId,
                cancellationToken);

        if (activity is null ||
            activity.PrivacyNoticeVersionId != definition.PrivacyNoticeVersionId)
        {
            return new(PrivacyGovernanceStoreStatus.InvalidReference, null);
        }

        var entity = new PrivacyConsentRecord
        {
            CompanyId = actor.CompanyId,
            ProcessingActivityId = definition.ProcessingActivityId,
            PrivacyNoticeVersionId = definition.PrivacyNoticeVersionId,
            SubjectType = definition.SubjectType,
            SubjectId = definition.SubjectId,
            EvidenceReference = definition.EvidenceReference,
            GrantedAtUtc = definition.GrantedAtUtc,
            CreatedByUserId = actor.UserId
        };

        context.PrivacyConsentRecords.Add(entity);
        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_CONSENT_GRANTED",
            "PrivacyConsentRecord",
            null,
            new
            {
                definition.ProcessingActivityId,
                definition.PrivacyNoticeVersionId,
                Active = true
            }));

        if (!await SaveCreateAsync(context, cancellationToken))
        {
            return new(PrivacyGovernanceStoreStatus.Duplicate, null);
        }

        return new(PrivacyGovernanceStoreStatus.Success, ToSnapshot(entity));
    }

    public async Task<PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>> WithdrawConsentAsync(
        PrivacyGovernanceActor actor,
        long consentId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.PrivacyConsentRecords
            .SingleOrDefaultAsync(
                consent => consent.CompanyId == actor.CompanyId && consent.Id == consentId,
                cancellationToken);

        if (entity is null)
        {
            return new(PrivacyGovernanceStoreStatus.NotFound, null);
        }

        if (entity.WithdrawnAtUtc is not null)
        {
            return new(PrivacyGovernanceStoreStatus.InvalidState, ToSnapshot(entity));
        }

        context.Entry(entity).Property(consent => consent.RowVersion).OriginalValue = expectedRowVersion;
        var before = new
        {
            entity.ProcessingActivityId,
            entity.PrivacyNoticeVersionId,
            Active = true
        };

        entity.WithdrawnAtUtc = actor.OccurredAtUtc;
        entity.WithdrawnByUserId = actor.UserId;
        entity.WithdrawalReason = reason;

        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_CONSENT_WITHDRAWN",
            "PrivacyConsentRecord",
            before,
            new
            {
                entity.ProcessingActivityId,
                entity.PrivacyNoticeVersionId,
                Active = false
            }));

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
                "The LedgerFlow database connection string is not configured for privacy governance administration.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static async Task<bool> SaveCreateAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return false;
        }
    }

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
        string entityType,
        object? before,
        object after,
        string? reason = null) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = entityType,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(after)
        };

    private static PrivacyRetentionPolicySnapshot ToSnapshot(PrivacyRetentionPolicy entity) =>
        new(
            entity.Id,
            entity.PolicyKey,
            (DataClassification)entity.MinimumClassification,
            entity.EffectiveFrom,
            entity.EffectiveTo,
            entity.RetentionDays,
            entity.IsActive,
            entity.RowVersion.ToArray());

    private static PrivacyLegalHoldSnapshot ToSnapshot(PrivacyLegalHold entity) =>
        new(
            entity.Id,
            entity.PrivacyGovernedRecordId,
            entity.HoldKey,
            entity.Reason,
            entity.PlacedAtUtc,
            entity.ReleasedAtUtc,
            entity.ReleaseReason,
            entity.RowVersion.ToArray());

    private static PrivacyNoticeVersionSnapshot ToSnapshot(PrivacyNoticeVersion entity) =>
        new(
            entity.Id,
            entity.NoticeKey,
            entity.Version,
            entity.ContentHashSha256,
            entity.PublishedAtUtc,
            entity.EffectiveFrom,
            entity.EffectiveTo,
            entity.RowVersion.ToArray());

    private static PrivacyProcessingActivitySnapshot ToSnapshot(PrivacyProcessingActivity entity) =>
        new(
            entity.Id,
            entity.ActivityKey,
            entity.ActivityName,
            entity.Purpose,
            entity.LegalBasisKey,
            entity.DataCategorySummary,
            entity.DataSubjectCategorySummary,
            entity.RecipientSummary,
            entity.CrossBorderTransfer,
            entity.TransferDestinationSummary,
            entity.SecurityMeasureSummary,
            (DataClassification)entity.Classification,
            entity.RetentionPolicyId,
            entity.PrivacyNoticeVersionId,
            entity.ConsentRequired,
            entity.ControllerName,
            entity.ControllerContactReference,
            entity.ProcessorName,
            entity.ProcessorContactReference,
            entity.DpoName,
            entity.DpoContactReference,
            (PrivacyProcessingRiskLevel)entity.RiskLevel,
            (PrivacyDpiaStatus)entity.DpiaStatus,
            entity.DpiaReference,
            entity.EffectiveFrom,
            entity.EffectiveTo,
            entity.RowVersion.ToArray());

    private static PrivacyConsentSnapshot ToSnapshot(PrivacyConsentRecord entity) =>
        new(
            entity.Id,
            entity.ProcessingActivityId,
            entity.PrivacyNoticeVersionId,
            entity.SubjectType,
            entity.SubjectId,
            entity.EvidenceReference,
            entity.GrantedAtUtc,
            entity.WithdrawnAtUtc,
            entity.WithdrawalReason,
            entity.RowVersion.ToArray());
}
