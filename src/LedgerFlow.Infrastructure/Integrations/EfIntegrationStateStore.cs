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
