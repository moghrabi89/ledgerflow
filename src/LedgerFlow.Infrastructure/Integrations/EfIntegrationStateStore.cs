using System.Data;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Domain.Integrations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Integrations;

public sealed class EfIntegrationStateStore(string? connectionString)
    : IIntegrationStateStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<IntegrationStateWriteResult> TryAddInboxAsync(
        IntegrationInboxWrite message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        await using var context = CreateContext();

        var existingId = await context.IntegrationInboxMessages
            .AsNoTracking()
            .Where(candidate =>
                candidate.CompanyId == message.CompanyId &&
                candidate.SystemKey == message.SystemKey &&
                candidate.IdentityKeySha256 == message.IdentityKeySha256)
            .Select(candidate => (long?)candidate.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (existingId is not null)
        {
            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Duplicate,
                existingId.Value);
        }

        var entity = new IntegrationInboxMessage
        {
            CompanyId = message.CompanyId,
            SystemKey = message.SystemKey,
            ExternalId = message.ExternalId,
            IdentityKeySha256 = message.IdentityKeySha256,
            CorrelationId = message.CorrelationId,
            ContractMajor = message.ContractVersion.Major,
            ContractMinor = message.ContractVersion.Minor,
            Payload = message.Payload.ToArray(),
            PayloadHashSha256 = message.PayloadHashSha256,
            Status = (byte)IntegrationInboxStatus.Pending,
            ReceivedAtUtc = message.ReceivedAtUtc
        };

        context.IntegrationInboxMessages.Add(entity);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Recorded,
                entity.Id);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            context.Entry(entity).State = EntityState.Detached;

            var duplicateId = await context.IntegrationInboxMessages
                .AsNoTracking()
                .Where(candidate =>
                    candidate.CompanyId == message.CompanyId &&
                    candidate.SystemKey == message.SystemKey &&
                    candidate.IdentityKeySha256 == message.IdentityKeySha256)
                .Select(candidate => candidate.Id)
                .SingleAsync(cancellationToken);

            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Duplicate,
                duplicateId);
        }
    }

    public async Task<IntegrationStateWriteResult> TryEnqueueOutboxAsync(
        IntegrationOutboxWrite message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        await using var context = CreateContext();

        var existingId = await context.IntegrationOutboxMessages
            .AsNoTracking()
            .Where(candidate =>
                candidate.CompanyId == message.CompanyId &&
                candidate.SystemKey == message.SystemKey &&
                candidate.IdempotencyKeySha256 == message.IdempotencyKeySha256)
            .Select(candidate => (long?)candidate.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (existingId is not null)
        {
            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Duplicate,
                existingId.Value);
        }

        var entity = new IntegrationOutboxMessage
        {
            CompanyId = message.CompanyId,
            SystemKey = message.SystemKey,
            Operation = message.Operation,
            IdempotencyKeySha256 = message.IdempotencyKeySha256,
            CorrelationId = message.CorrelationId,
            ContractMajor = message.ContractVersion.Major,
            ContractMinor = message.ContractVersion.Minor,
            Payload = message.Payload.ToArray(),
            PayloadHashSha256 = message.PayloadHashSha256,
            Status = (byte)IntegrationOutboxStatus.Pending,
            AttemptCount = 0,
            MaxAttempts = message.MaxAttempts,
            CreatedAtUtc = message.CreatedAtUtc
        };

        context.IntegrationOutboxMessages.Add(entity);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Recorded,
                entity.Id);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            context.Entry(entity).State = EntityState.Detached;

            var duplicateId = await context.IntegrationOutboxMessages
                .AsNoTracking()
                .Where(candidate =>
                    candidate.CompanyId == message.CompanyId &&
                    candidate.SystemKey == message.SystemKey &&
                    candidate.IdempotencyKeySha256 == message.IdempotencyKeySha256)
                .Select(candidate => candidate.Id)
                .SingleAsync(cancellationToken);

            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Duplicate,
                duplicateId);
        }
    }

    public async Task<IntegrationStateWriteResult> TryAppendAttemptAsync(
        IntegrationDeliveryAttemptWrite attempt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        await using var context = CreateContext();

        var existingId = await context.IntegrationDeliveryAttempts
            .AsNoTracking()
            .Where(candidate =>
                candidate.CompanyId == attempt.CompanyId &&
                candidate.OutboxMessageId == attempt.OutboxMessageId &&
                candidate.AttemptNumber == attempt.AttemptNumber)
            .Select(candidate => (long?)candidate.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (existingId is not null)
        {
            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Duplicate,
                existingId.Value);
        }

        var entity = new IntegrationDeliveryAttempt
        {
            CompanyId = attempt.CompanyId,
            OutboxMessageId = attempt.OutboxMessageId,
            AttemptNumber = attempt.AttemptNumber,
            StartedAtUtc = attempt.StartedAtUtc,
            CompletedAtUtc = attempt.CompletedAtUtc,
            Outcome = attempt.Outcome,
            FailureKind = attempt.FailureKind,
            FailureCode = attempt.FailureCode,
            RemoteAcknowledged = attempt.RemoteAcknowledged,
            ResponseHashSha256 = attempt.ResponseHashSha256,
            RemoteExternalId = attempt.RemoteExternalId
        };

        context.IntegrationDeliveryAttempts.Add(entity);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Recorded,
                entity.Id);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            context.Entry(entity).State = EntityState.Detached;

            var duplicateId = await context.IntegrationDeliveryAttempts
                .AsNoTracking()
                .Where(candidate =>
                    candidate.CompanyId == attempt.CompanyId &&
                    candidate.OutboxMessageId == attempt.OutboxMessageId &&
                    candidate.AttemptNumber == attempt.AttemptNumber)
                .Select(candidate => candidate.Id)
                .SingleAsync(cancellationToken);

            return new IntegrationStateWriteResult(
                IntegrationStateWriteStatus.Duplicate,
                duplicateId);
        }
    }

    public async Task<long> AppendAuditAsync(
        IntegrationAuditWrite record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = CreateContext();

        var entity = new IntegrationAuditRecord
        {
            CompanyId = record.CompanyId,
            CorrelationId = record.CorrelationId,
            SystemKey = record.SystemKey,
            EventType = record.EventType,
            SubjectType = record.SubjectType,
            SubjectId = record.SubjectId,
            DetailHashSha256 = record.DetailHashSha256,
            ActorUserId = record.ActorUserId,
            OccurredAtUtc = record.OccurredAtUtc
        };

        context.IntegrationAuditRecords.Add(entity);
        await context.SaveChangesAsync(cancellationToken);
        return entity.Id;
    }

    public async Task<IntegrationOutboxStartResult> TryStartOutboxAttemptAsync(
        long companyId,
        long outboxMessageId,
        DateTime startedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var outbox = await context.IntegrationOutboxMessages
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == companyId &&
                    candidate.Id == outboxMessageId,
                cancellationToken);

        if (outbox is null)
        {
            return new IntegrationOutboxStartResult(
                IntegrationOutboxStartStatus.NotFound,
                null);
        }

        var status = (IntegrationOutboxStatus)outbox.Status;
        if (status is IntegrationOutboxStatus.Delivered or
            IntegrationOutboxStatus.DeadLettered)
        {
            return new IntegrationOutboxStartResult(
                IntegrationOutboxStartStatus.Terminal,
                null);
        }

        if (status == IntegrationOutboxStatus.InProgress)
        {
            var leaseAnchor = outbox.LastAttemptAtUtc ?? outbox.CreatedAtUtc;
            if (startedAtUtc - leaseAnchor < TimeSpan.FromMinutes(5))
            {
                return new IntegrationOutboxStartResult(
                    IntegrationOutboxStartStatus.NotReady,
                    null);
            }

            var staleAttempts = await context.IntegrationDeliveryAttempts
                .Where(attempt =>
                    attempt.CompanyId == outbox.CompanyId &&
                    attempt.OutboxMessageId == outbox.Id &&
                    attempt.Outcome == (byte)IntegrationAttemptOutcome.InProgress)
                .ToArrayAsync(cancellationToken);

            foreach (var staleAttempt in staleAttempts)
            {
                staleAttempt.Outcome = (byte)IntegrationAttemptOutcome.RetryableFailure;
                staleAttempt.FailureKind = (byte)IntegrationFailureKind.Timeout;
                staleAttempt.CompletedAtUtc = startedAtUtc;
                staleAttempt.FailureCode = "STALE_IN_PROGRESS_LEASE_RECLAIMED";
            }

            context.IntegrationAuditRecords.Add(
                CreateAudit(
                    outbox,
                    "DELIVERY_LEASE_RECLAIMED",
                    outbox.PayloadHashSha256,
                    startedAtUtc));
        }
        else if (outbox.NextAttemptAtUtc is not null &&
                 outbox.NextAttemptAtUtc > startedAtUtc)
        {
            return new IntegrationOutboxStartResult(
                IntegrationOutboxStartStatus.NotReady,
                null);
        }

        if (outbox.AttemptCount >= outbox.MaxAttempts)
        {
            outbox.Status = (byte)IntegrationOutboxStatus.DeadLettered;
            outbox.LastFailureKind = (byte)IntegrationFailureKind.Permanent;
            outbox.LastFailureCode = "MAX_ATTEMPTS_EXHAUSTED";
            outbox.NextAttemptAtUtc = null;
            outbox.DeadLetteredAtUtc = startedAtUtc;

            context.IntegrationAuditRecords.Add(
                CreateAudit(
                    outbox,
                    "DELIVERY_DEAD_LETTERED",
                    outbox.PayloadHashSha256,
                    startedAtUtc));

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new IntegrationOutboxStartResult(
                IntegrationOutboxStartStatus.Terminal,
                null);
        }

        var attemptNumber = checked(outbox.AttemptCount + 1);
        outbox.Status = (byte)IntegrationOutboxStatus.InProgress;
        outbox.AttemptCount = attemptNumber;
        outbox.LastAttemptAtUtc = startedAtUtc;
        outbox.NextAttemptAtUtc = null;

        context.IntegrationDeliveryAttempts.Add(
            new IntegrationDeliveryAttempt
            {
                CompanyId = outbox.CompanyId,
                OutboxMessageId = outbox.Id,
                AttemptNumber = attemptNumber,
                StartedAtUtc = startedAtUtc,
                Outcome = (byte)IntegrationAttemptOutcome.InProgress,
                RemoteAcknowledged = false
            });

        context.IntegrationAuditRecords.Add(
            CreateAudit(
                outbox,
                "DELIVERY_ATTEMPT_STARTED",
                outbox.PayloadHashSha256,
                startedAtUtc));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new IntegrationOutboxStartResult(
                IntegrationOutboxStartStatus.NotReady,
                null);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new IntegrationOutboxStartResult(
                IntegrationOutboxStartStatus.NotReady,
                null);
        }

        return new IntegrationOutboxStartResult(
            IntegrationOutboxStartStatus.Started,
            new IntegrationOutboxDispatch(
                outbox.Id,
                outbox.CompanyId,
                outbox.SystemKey,
                outbox.Operation,
                outbox.IdempotencyKeySha256,
                outbox.CorrelationId,
                new IntegrationContractVersion(
                    outbox.ContractMajor,
                    outbox.ContractMinor),
                outbox.Payload.ToArray(),
                outbox.PayloadHashSha256,
                attemptNumber,
                outbox.MaxAttempts));
    }

    public async Task<IntegrationOutboxCompletionStatus> CompleteOutboxAttemptAsync(
        IntegrationOutboxCompletion completion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var outbox = await context.IntegrationOutboxMessages
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == completion.CompanyId &&
                    candidate.Id == completion.OutboxMessageId,
                cancellationToken);

        if (outbox is null)
        {
            return IntegrationOutboxCompletionStatus.NotFound;
        }

        var attempt = await context.IntegrationDeliveryAttempts
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == completion.CompanyId &&
                    candidate.OutboxMessageId == completion.OutboxMessageId &&
                    candidate.AttemptNumber == completion.AttemptNumber,
                cancellationToken);

        if (attempt is null)
        {
            return IntegrationOutboxCompletionStatus.NotFound;
        }

        if ((IntegrationOutboxStatus)outbox.Status != IntegrationOutboxStatus.InProgress ||
            outbox.AttemptCount != completion.AttemptNumber ||
            (IntegrationAttemptOutcome)attempt.Outcome != IntegrationAttemptOutcome.InProgress)
        {
            return IntegrationOutboxCompletionStatus.Conflict;
        }

        switch (completion.Kind)
        {
            case IntegrationOutboxCompletionKind.Delivered:
                ValidateDeliveredCompletion(completion);
                attempt.Outcome = (byte)IntegrationAttemptOutcome.Delivered;
                attempt.CompletedAtUtc = completion.CompletedAtUtc;
                attempt.FailureKind = null;
                attempt.FailureCode = null;
                attempt.RemoteAcknowledged = true;
                attempt.ResponseHashSha256 = completion.ResponseHashSha256;
                attempt.RemoteExternalId = completion.RemoteExternalId;

                outbox.Status = (byte)IntegrationOutboxStatus.Delivered;
                outbox.NextAttemptAtUtc = null;
                outbox.RemoteAcknowledged = true;
                outbox.RemoteExternalId = completion.RemoteExternalId;
                outbox.LastFailureKind = null;
                outbox.LastFailureCode = null;
                outbox.CompletedAtUtc = completion.CompletedAtUtc;
                outbox.DeadLetteredAtUtc = null;
                break;

            case IntegrationOutboxCompletionKind.RetryableFailure:
                ValidateFailedCompletion(completion, requiresRetry: true);
                attempt.Outcome = (byte)IntegrationAttemptOutcome.RetryableFailure;
                ApplyFailure(attempt, completion);

                outbox.Status = (byte)IntegrationOutboxStatus.Pending;
                outbox.NextAttemptAtUtc = completion.NextAttemptAtUtc;
                outbox.RemoteAcknowledged = false;
                outbox.RemoteExternalId = completion.RemoteExternalId;
                outbox.LastFailureKind = (byte)completion.FailureKind!.Value;
                outbox.LastFailureCode = completion.FailureCode;
                outbox.CompletedAtUtc = null;
                outbox.DeadLetteredAtUtc = null;
                break;

            case IntegrationOutboxCompletionKind.PermanentFailure:
                ValidateFailedCompletion(completion, requiresRetry: false);
                attempt.Outcome = (byte)IntegrationAttemptOutcome.PermanentFailure;
                ApplyFailure(attempt, completion);

                outbox.Status = (byte)IntegrationOutboxStatus.DeadLettered;
                outbox.NextAttemptAtUtc = null;
                outbox.RemoteAcknowledged = false;
                outbox.RemoteExternalId = completion.RemoteExternalId;
                outbox.LastFailureKind = (byte)completion.FailureKind!.Value;
                outbox.LastFailureCode = completion.FailureCode;
                outbox.CompletedAtUtc = null;
                outbox.DeadLetteredAtUtc = completion.CompletedAtUtc;
                break;

            default:
                throw new InvalidOperationException(
                    "Unknown integration outbox completion kind.");
        }

        var auditEvent = completion.Kind switch
        {
            IntegrationOutboxCompletionKind.Delivered => "DELIVERY_DELIVERED",
            IntegrationOutboxCompletionKind.RetryableFailure => "DELIVERY_RETRY_SCHEDULED",
            IntegrationOutboxCompletionKind.PermanentFailure => "DELIVERY_DEAD_LETTERED",
            _ => throw new InvalidOperationException(
                "Unknown integration outbox completion kind.")
        };

        context.IntegrationAuditRecords.Add(
            CreateAudit(
                outbox,
                auditEvent,
                completion.ResponseHashSha256 ?? outbox.PayloadHashSha256,
                completion.CompletedAtUtc));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return IntegrationOutboxCompletionStatus.Applied;
        }
        catch (DbUpdateConcurrencyException)
        {
            return IntegrationOutboxCompletionStatus.Conflict;
        }
    }

    private static void ValidateDeliveredCompletion(
        IntegrationOutboxCompletion completion)
    {
        if (!completion.RemoteAcknowledged ||
            completion.FailureKind is not null ||
            completion.FailureCode is not null ||
            completion.NextAttemptAtUtc is not null)
        {
            throw new ArgumentException(
                "Delivered integration completions require acknowledgement and cannot carry failure or retry state.",
                nameof(completion));
        }
    }

    private static void ValidateFailedCompletion(
        IntegrationOutboxCompletion completion,
        bool requiresRetry)
    {
        if (completion.RemoteAcknowledged ||
            completion.FailureKind is null ||
            completion.FailureKind == IntegrationFailureKind.None ||
            string.IsNullOrWhiteSpace(completion.FailureCode))
        {
            throw new ArgumentException(
                "Failed integration completions require failure evidence and cannot be remotely acknowledged.",
                nameof(completion));
        }

        if (requiresRetry != (completion.NextAttemptAtUtc is not null))
        {
            throw new ArgumentException(
                "Integration retry scheduling does not match the completion kind.",
                nameof(completion));
        }

        if (completion.NextAttemptAtUtc is not null &&
            completion.NextAttemptAtUtc < completion.CompletedAtUtc)
        {
            throw new ArgumentException(
                "Integration retry time cannot precede attempt completion.",
                nameof(completion));
        }
    }

    private static void ApplyFailure(
        IntegrationDeliveryAttempt attempt,
        IntegrationOutboxCompletion completion)
    {
        attempt.CompletedAtUtc = completion.CompletedAtUtc;
        attempt.FailureKind = (byte)completion.FailureKind!.Value;
        attempt.FailureCode = completion.FailureCode;
        attempt.RemoteAcknowledged = false;
        attempt.ResponseHashSha256 = completion.ResponseHashSha256;
        attempt.RemoteExternalId = completion.RemoteExternalId;
    }

    private static IntegrationAuditRecord CreateAudit(
        IntegrationOutboxMessage outbox,
        string eventType,
        string detailHashSha256,
        DateTime occurredAtUtc) =>
        new()
        {
            CompanyId = outbox.CompanyId,
            CorrelationId = outbox.CorrelationId,
            SystemKey = outbox.SystemKey,
            EventType = eventType,
            SubjectType = "OutboxMessage",
            SubjectId = outbox.Id,
            DetailHashSha256 = detailHashSha256,
            ActorUserId = null,
            OccurredAtUtc = occurredAtUtc
        };

    public async Task<IntegrationOutboxSnapshot?> GetOutboxAsync(
        long companyId,
        long outboxMessageId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var entity = await context.IntegrationOutboxMessages
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == companyId &&
                    candidate.Id == outboxMessageId,
                cancellationToken);

        return entity is null
            ? null
            : new IntegrationOutboxSnapshot(
                entity.Id,
                entity.CompanyId,
                entity.SystemKey,
                entity.Operation,
                entity.IdempotencyKeySha256,
                entity.CorrelationId,
                new IntegrationContractVersion(
                    entity.ContractMajor,
                    entity.ContractMinor),
                entity.PayloadHashSha256,
                entity.Status,
                entity.AttemptCount,
                entity.MaxAttempts,
                entity.NextAttemptAtUtc,
                entity.RemoteAcknowledged,
                entity.RemoteExternalId,
                entity.LastFailureKind,
                entity.LastFailureCode,
                entity.CreatedAtUtc,
                entity.LastAttemptAtUtc,
                entity.CompletedAtUtc,
                entity.DeadLetteredAtUtc);
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for integration state access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sqlException &&
        sqlException.Number is 2601 or 2627;
}
