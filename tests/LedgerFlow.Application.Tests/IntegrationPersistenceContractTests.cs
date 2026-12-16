using LedgerFlow.Application.Integrations;

namespace LedgerFlow.Application.Tests;

public sealed class IntegrationPersistenceContractTests
{
    [Fact]
    public void DurableWriteContractsPreserveIdentityVersionAndPayloadEvidence()
    {
        var correlationId = Guid.NewGuid();
        var version = new IntegrationContractVersion(2, 3);
        var payload = new byte[] { 10, 20, 30 };
        var receivedAtUtc = new DateTime(2026, 12, 10, 12, 30, 0, DateTimeKind.Utc);

        var inbox = new IntegrationInboxWrite(
            7,
            "BANK.API",
            "remote-42",
            new string('A', 64),
            correlationId,
            version,
            payload,
            new string('B', 64),
            receivedAtUtc);

        Assert.Equal(7, inbox.CompanyId);
        Assert.Equal("BANK.API", inbox.SystemKey);
        Assert.Equal("remote-42", inbox.ExternalId);
        Assert.Equal(new string('A', 64), inbox.IdentityKeySha256);
        Assert.Equal(correlationId, inbox.CorrelationId);
        Assert.Equal(version, inbox.ContractVersion);
        Assert.Same(payload, inbox.Payload);
        Assert.Equal(new string('B', 64), inbox.PayloadHashSha256);
        Assert.Equal(receivedAtUtc, inbox.ReceivedAtUtc);

        var outbox = new IntegrationOutboxWrite(
            7,
            "BANK.API",
            "PAYMENT.SUBMIT",
            new string('C', 64),
            correlationId,
            version,
            payload,
            new string('B', 64),
            4,
            receivedAtUtc);

        Assert.Equal(7, outbox.CompanyId);
        Assert.Equal("BANK.API", outbox.SystemKey);
        Assert.Equal("PAYMENT.SUBMIT", outbox.Operation);
        Assert.Equal(new string('C', 64), outbox.IdempotencyKeySha256);
        Assert.Equal(correlationId, outbox.CorrelationId);
        Assert.Equal(version, outbox.ContractVersion);
        Assert.Same(payload, outbox.Payload);
        Assert.Equal(new string('B', 64), outbox.PayloadHashSha256);
        Assert.Equal(4, outbox.MaxAttempts);
        Assert.Equal(receivedAtUtc, outbox.CreatedAtUtc);
    }

    [Fact]
    public void AttemptAndAuditContractsPreserveFailureAndTraceabilityEvidence()
    {
        var startedAtUtc = new DateTime(2026, 12, 10, 12, 31, 0, DateTimeKind.Utc);
        var completedAtUtc = startedAtUtc.AddSeconds(2);
        var correlationId = Guid.NewGuid();

        var attempt = new IntegrationDeliveryAttemptWrite(
            5,
            81,
            2,
            startedAtUtc,
            completedAtUtc,
            2,
            1,
            "TIMEOUT",
            false,
            new string('D', 64),
            "remote-81");

        Assert.Equal(5, attempt.CompanyId);
        Assert.Equal(81, attempt.OutboxMessageId);
        Assert.Equal(2, attempt.AttemptNumber);
        Assert.Equal(startedAtUtc, attempt.StartedAtUtc);
        Assert.Equal(completedAtUtc, attempt.CompletedAtUtc);
        Assert.Equal((byte)2, attempt.Outcome);
        Assert.Equal((byte)1, attempt.FailureKind);
        Assert.Equal("TIMEOUT", attempt.FailureCode);
        Assert.False(attempt.RemoteAcknowledged);
        Assert.Equal(new string('D', 64), attempt.ResponseHashSha256);
        Assert.Equal("remote-81", attempt.RemoteExternalId);

        var audit = new IntegrationAuditWrite(
            5,
            correlationId,
            "BANK.API",
            "DELIVERY_FAILED",
            "OutboxMessage",
            81,
            new string('E', 64),
            9,
            completedAtUtc);

        Assert.Equal(5, audit.CompanyId);
        Assert.Equal(correlationId, audit.CorrelationId);
        Assert.Equal("BANK.API", audit.SystemKey);
        Assert.Equal("DELIVERY_FAILED", audit.EventType);
        Assert.Equal("OutboxMessage", audit.SubjectType);
        Assert.Equal(81, audit.SubjectId);
        Assert.Equal(new string('E', 64), audit.DetailHashSha256);
        Assert.Equal(9, audit.ActorUserId);
        Assert.Equal(completedAtUtc, audit.OccurredAtUtc);
    }

    [Fact]
    public void OutboxSnapshotAndWriteResultExposeDurableReadbackState()
    {
        var correlationId = Guid.NewGuid();
        var version = new IntegrationContractVersion(1, 0);
        var createdAtUtc = new DateTime(2026, 12, 10, 12, 32, 0, DateTimeKind.Utc);
        var nextAttemptAtUtc = createdAtUtc.AddMinutes(1);
        var lastAttemptAtUtc = createdAtUtc.AddSeconds(30);

        var snapshot = new IntegrationOutboxSnapshot(
            91,
            3,
            "TAX.API",
            "INVOICE.SUBMIT",
            new string('F', 64),
            correlationId,
            version,
            new string('A', 64),
            1,
            2,
            5,
            nextAttemptAtUtc,
            false,
            null,
            2,
            "REMOTE_UNAVAILABLE",
            createdAtUtc,
            lastAttemptAtUtc,
            null,
            null);

        Assert.Equal(91, snapshot.Id);
        Assert.Equal(3, snapshot.CompanyId);
        Assert.Equal("TAX.API", snapshot.SystemKey);
        Assert.Equal("INVOICE.SUBMIT", snapshot.Operation);
        Assert.Equal(new string('F', 64), snapshot.IdempotencyKeySha256);
        Assert.Equal(correlationId, snapshot.CorrelationId);
        Assert.Equal(version, snapshot.ContractVersion);
        Assert.Equal(new string('A', 64), snapshot.PayloadHashSha256);
        Assert.Equal((byte)1, snapshot.Status);
        Assert.Equal(2, snapshot.AttemptCount);
        Assert.Equal(5, snapshot.MaxAttempts);
        Assert.Equal(nextAttemptAtUtc, snapshot.NextAttemptAtUtc);
        Assert.False(snapshot.RemoteAcknowledged);
        Assert.Null(snapshot.RemoteExternalId);
        Assert.Equal((byte)2, snapshot.LastFailureKind);
        Assert.Equal("REMOTE_UNAVAILABLE", snapshot.LastFailureCode);
        Assert.Equal(createdAtUtc, snapshot.CreatedAtUtc);
        Assert.Equal(lastAttemptAtUtc, snapshot.LastAttemptAtUtc);
        Assert.Null(snapshot.CompletedAtUtc);
        Assert.Null(snapshot.DeadLetteredAtUtc);

        var recorded = new IntegrationStateWriteResult(
            IntegrationStateWriteStatus.Recorded,
            91);
        var duplicate = recorded with
        {
            Status = IntegrationStateWriteStatus.Duplicate
        };

        Assert.Equal(IntegrationStateWriteStatus.Recorded, recorded.Status);
        Assert.Equal(91, recorded.Id);
        Assert.Equal(IntegrationStateWriteStatus.Duplicate, duplicate.Status);
        Assert.Equal(recorded.Id, duplicate.Id);
        Assert.NotEqual(recorded, duplicate);
    }
}
