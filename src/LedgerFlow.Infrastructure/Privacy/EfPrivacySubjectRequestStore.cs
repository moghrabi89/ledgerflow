using System.Text.Json;
using LedgerFlow.Application.Privacy;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Privacy;

public sealed class EfPrivacySubjectRequestStore(string? connectionString)
    : IPrivacySubjectRequestStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<PrivacySubjectRequestPage> SearchAsync(
        long companyId,
        PrivacySubjectRequestSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var query = context.PrivacySubjectRequests
            .AsNoTracking()
            .Where(request => request.CompanyId == companyId);

        if (criteria.Status is { } status)
        {
            query = query.Where(request => request.Status == (byte)status);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var entities = await query
            .OrderByDescending(request => request.ReceivedAtUtc)
            .ThenByDescending(request => request.Id)
            .Skip((criteria.Page - 1) * criteria.PageSize)
            .Take(criteria.PageSize)
            .ToArrayAsync(cancellationToken);

        var targetLookup = await LoadTargetsAsync(
            context,
            companyId,
            entities.Select(entity => entity.Id).ToArray(),
            cancellationToken);

        return new PrivacySubjectRequestPage(
            entities.Select(entity => ToSnapshot(
                entity,
                targetLookup.GetValueOrDefault(entity.Id) ?? Array.Empty<long>())).ToArray(),
            criteria.Page,
            criteria.PageSize,
            totalCount);
    }

    public async Task<PrivacySubjectRequestSnapshot?> GetAsync(
        long companyId,
        long requestId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.PrivacySubjectRequests
            .AsNoTracking()
            .SingleOrDefaultAsync(
                request => request.CompanyId == companyId && request.Id == requestId,
                cancellationToken);

        if (entity is null)
        {
            return null;
        }

        var targetLookup = await LoadTargetsAsync(context, companyId, [entity.Id], cancellationToken);
        return ToSnapshot(entity, targetLookup.GetValueOrDefault(entity.Id) ?? Array.Empty<long>());
    }

    public async Task<PrivacySubjectRequestStoreResult> CreateAsync(
        PrivacySubjectRequestActor actor,
        PrivacySubjectRequestDefinition definition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(definition);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var targetIds = definition.TargetGovernedRecordIds
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        var targetCount = await context.PrivacyGovernedRecords
            .AsNoTracking()
            .CountAsync(
                record => record.CompanyId == actor.CompanyId && targetIds.Contains(record.Id),
                cancellationToken);

        if (targetCount != targetIds.Length)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(PrivacySubjectRequestStoreStatus.InvalidReference, null);
        }

        var entity = new PrivacySubjectRequest
        {
            CompanyId = actor.CompanyId,
            RequestKey = definition.RequestKey,
            RequestKind = (byte)definition.RequestKind,
            SubjectType = definition.SubjectType,
            SubjectId = definition.SubjectId,
            RequestScope = definition.RequestScope,
            ReceivedAtUtc = definition.ReceivedAtUtc,
            DueAtUtc = definition.DueAtUtc,
            Status = (byte)PrivacySubjectRequestStatus.Open,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PrivacySubjectRequests.Add(entity);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(PrivacySubjectRequestStoreStatus.DuplicateKey, null);
        }

        context.PrivacySubjectRequestTargets.AddRange(targetIds.Select(targetId =>
            new PrivacySubjectRequestTarget
            {
                CompanyId = actor.CompanyId,
                PrivacySubjectRequestId = entity.Id,
                PrivacyGovernedRecordId = targetId
            }));

        context.AuditEvents.Add(NewAudit(
            actor,
            "PRIVACY_SUBJECT_REQUEST_CREATED",
            entity.Id,
            null,
            AuditState(entity, targetIds.Length)));

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(PrivacySubjectRequestStoreStatus.Success, ToSnapshot(entity, targetIds));
    }

    public Task<PrivacySubjectRequestStoreResult> StartReviewAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        MutateAsync(
            actor,
            requestId,
            expectedRowVersion,
            async (context, entity, targetIds, ct) =>
            {
                var status = (PrivacySubjectRequestStatus)entity.Status;
                if (!PrivacySubjectRequestRules.CanStartReview(status))
                {
                    return MutationOutcome.InvalidState;
                }

                var block = await ResolveDispositionBlockAsync(
                    context, entity, targetIds, actor.OccurredAtUtc, ct);

                entity.ReviewedByUserId = actor.UserId;
                entity.ReviewedAtUtc = actor.OccurredAtUtc;

                if (block is null)
                {
                    entity.Status = (byte)PrivacySubjectRequestStatus.InReview;
                    entity.DecisionReason = null;
                    return new MutationOutcome("PRIVACY_SUBJECT_REQUEST_REVIEW_STARTED");
                }

                entity.Status = (byte)PrivacySubjectRequestStatus.BlockedRetentionConflict;
                entity.DecisionReason = block;
                return new MutationOutcome("PRIVACY_SUBJECT_REQUEST_BLOCKED", block);
            },
            cancellationToken);

    public Task<PrivacySubjectRequestStoreResult> DecideAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        bool approve,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        MutateAsync(
            actor,
            requestId,
            expectedRowVersion,
            async (context, entity, targetIds, ct) =>
            {
                var status = (PrivacySubjectRequestStatus)entity.Status;
                if (!PrivacySubjectRequestRules.CanDecide(status))
                {
                    return MutationOutcome.InvalidState;
                }

                if (approve)
                {
                    var block = await ResolveDispositionBlockAsync(
                        context, entity, targetIds, actor.OccurredAtUtc, ct);

                    if (block is not null)
                    {
                        entity.Status = (byte)PrivacySubjectRequestStatus.BlockedRetentionConflict;
                        entity.DecisionReason = block;
                        entity.ReviewedByUserId = actor.UserId;
                        entity.ReviewedAtUtc = actor.OccurredAtUtc;
                        return new MutationOutcome("PRIVACY_SUBJECT_REQUEST_BLOCKED", block);
                    }
                }

                entity.Status = (byte)(approve
                    ? PrivacySubjectRequestStatus.Approved
                    : PrivacySubjectRequestStatus.Rejected);
                entity.DecisionReason = reason;
                entity.ReviewedByUserId = actor.UserId;
                entity.ReviewedAtUtc = actor.OccurredAtUtc;

                return new MutationOutcome(
                    approve
                        ? "PRIVACY_SUBJECT_REQUEST_APPROVED"
                        : "PRIVACY_SUBJECT_REQUEST_REJECTED");
            },
            cancellationToken);

    public Task<PrivacySubjectRequestStoreResult> CompleteAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        string completionReference,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        CompleteWithEvidenceAsync(
            actor,
            requestId,
            completionReference,
            null,
            expectedRowVersion,
            cancellationToken);

    public Task<PrivacySubjectRequestStoreResult> CompleteWithEvidenceAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        string completionReference,
        string? completionArtifactHashSha256,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        MutateAsync(
            actor,
            requestId,
            expectedRowVersion,
            async (context, entity, targetIds, ct) =>
            {
                var status = (PrivacySubjectRequestStatus)entity.Status;
                if (!PrivacySubjectRequestRules.CanComplete(status))
                {
                    return MutationOutcome.InvalidState;
                }

                var evidenceErrors = PrivacySubjectRequestRules.ValidateCompletionEvidence(
                    (PrivacySubjectRequestKind)entity.RequestKind,
                    completionReference,
                    completionArtifactHashSha256);
                if (evidenceErrors.Count > 0)
                {
                    return MutationOutcome.InvalidState;
                }

                var block = await ResolveDispositionBlockAsync(
                    context, entity, targetIds, actor.OccurredAtUtc, ct);

                if (block is not null)
                {
                    entity.Status = (byte)PrivacySubjectRequestStatus.BlockedRetentionConflict;
                    entity.DecisionReason = block;
                    entity.ReviewedByUserId = actor.UserId;
                    entity.ReviewedAtUtc = actor.OccurredAtUtc;
                    return new MutationOutcome("PRIVACY_SUBJECT_REQUEST_BLOCKED", block);
                }

                entity.Status = (byte)PrivacySubjectRequestStatus.Completed;
                entity.CompletedByUserId = actor.UserId;
                entity.CompletedAtUtc = actor.OccurredAtUtc;
                entity.CompletionReference = completionReference;
                entity.CompletionArtifactHashSha256 = completionArtifactHashSha256;
                return new MutationOutcome("PRIVACY_SUBJECT_REQUEST_COMPLETED");
            },
            cancellationToken);

    private async Task<PrivacySubjectRequestStoreResult> MutateAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        byte[] expectedRowVersion,
        Func<LedgerFlowDbContext, PrivacySubjectRequest, IReadOnlyList<long>,
            CancellationToken, Task<MutationOutcome>> mutation,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.PrivacySubjectRequests
            .SingleOrDefaultAsync(
                request => request.CompanyId == actor.CompanyId && request.Id == requestId,
                cancellationToken);

        if (entity is null)
        {
            return new(PrivacySubjectRequestStoreStatus.NotFound, null);
        }

        var targetIds = await context.PrivacySubjectRequestTargets
            .AsNoTracking()
            .Where(target =>
                target.CompanyId == actor.CompanyId &&
                target.PrivacySubjectRequestId == requestId)
            .OrderBy(target => target.PrivacyGovernedRecordId)
            .Select(target => target.PrivacyGovernedRecordId)
            .ToArrayAsync(cancellationToken);

        context.Entry(entity).Property(request => request.RowVersion).OriginalValue = expectedRowVersion;
        var before = AuditState(entity, targetIds.Length);

        var outcome = await mutation(context, entity, targetIds, cancellationToken);
        if (outcome.IsInvalidState)
        {
            return new(PrivacySubjectRequestStoreStatus.InvalidState, ToSnapshot(entity, targetIds));
        }

        context.AuditEvents.Add(NewAudit(
            actor, outcome.EventType!, entity.Id, before, AuditState(entity, targetIds.Length), outcome.Reason));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(PrivacySubjectRequestStoreStatus.ConcurrencyConflict, null);
        }

        return new(PrivacySubjectRequestStoreStatus.Success, ToSnapshot(entity, targetIds));
    }

    private static async Task<string?> ResolveDispositionBlockAsync(
        LedgerFlowDbContext context,
        PrivacySubjectRequest entity,
        IReadOnlyList<long> targetIds,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        var kind = (PrivacySubjectRequestKind)entity.RequestKind;
        if (!PrivacySubjectRequestRules.RequiresDispositionConflictCheck(kind))
        {
            return null;
        }

        var targetIdArray = targetIds.ToArray();

        var activeLegalHold = await context.PrivacyLegalHolds
            .AsNoTracking()
            .AnyAsync(
                hold =>
                    hold.CompanyId == entity.CompanyId &&
                    targetIdArray.Contains(hold.PrivacyGovernedRecordId) &&
                    hold.PlacedAtUtc <= occurredAtUtc &&
                    (hold.ReleasedAtUtc == null || hold.ReleasedAtUtc > occurredAtUtc),
                cancellationToken);

        if (activeLegalHold)
        {
            return "ACTIVE_LEGAL_HOLD";
        }

        var asOfDate = DateOnly.FromDateTime(occurredAtUtc);
        var activeRetention = await context.PrivacyGovernedRecords
            .AsNoTracking()
            .AnyAsync(
                record =>
                    record.CompanyId == entity.CompanyId &&
                    targetIdArray.Contains(record.Id) &&
                    record.RetentionUntil > asOfDate,
                cancellationToken);

        return activeRetention ? "ACTIVE_RETENTION" : null;
    }

    private static async Task<Dictionary<long, IReadOnlyList<long>>> LoadTargetsAsync(
        LedgerFlowDbContext context,
        long companyId,
        long[] requestIds,
        CancellationToken cancellationToken)
    {
        if (requestIds.Length == 0)
        {
            return new Dictionary<long, IReadOnlyList<long>>();
        }

        var rows = await context.PrivacySubjectRequestTargets
            .AsNoTracking()
            .Where(target =>
                target.CompanyId == companyId &&
                requestIds.Contains(target.PrivacySubjectRequestId))
            .OrderBy(target => target.PrivacyGovernedRecordId)
            .Select(target => new
            {
                target.PrivacySubjectRequestId,
                target.PrivacyGovernedRecordId
            })
            .ToArrayAsync(cancellationToken);

        return rows
            .GroupBy(row => row.PrivacySubjectRequestId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<long>)group
                    .Select(row => row.PrivacyGovernedRecordId)
                    .ToArray());
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for privacy subject request access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static PrivacySubjectRequestSnapshot ToSnapshot(
        PrivacySubjectRequest entity,
        IReadOnlyList<long> targetIds) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.RequestKey,
            (PrivacySubjectRequestKind)entity.RequestKind,
            entity.SubjectType,
            entity.SubjectId,
            entity.RequestScope,
            entity.ReceivedAtUtc,
            entity.DueAtUtc,
            (PrivacySubjectRequestStatus)entity.Status,
            entity.DecisionReason,
            entity.CompletionReference,
            entity.ReviewedAtUtc,
            entity.CompletedAtUtc,
            targetIds.ToArray(),
            entity.RowVersion.ToArray())
        {
            CompletionArtifactHashSha256 = entity.CompletionArtifactHashSha256
        };

    private static AuditEvent NewAudit(
        PrivacySubjectRequestActor actor,
        string eventType,
        long requestId,
        PrivacyAuditState? before,
        PrivacyAuditState after,
        string? reason = null) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = "PrivacySubjectRequest",
            EntityId = requestId,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(after)
        };

    private static PrivacyAuditState AuditState(
        PrivacySubjectRequest entity,
        int targetCount) =>
        new(entity.RequestKey, entity.RequestKind, entity.Status, targetCount);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private sealed record PrivacyAuditState(
        string RequestKey,
        byte RequestKind,
        byte Status,
        int TargetCount);

    private sealed record MutationOutcome(
        string? EventType,
        string? Reason = null,
        bool IsInvalidState = false)
    {
        public static MutationOutcome InvalidState { get; } =
            new(null, null, true);
    }
}
