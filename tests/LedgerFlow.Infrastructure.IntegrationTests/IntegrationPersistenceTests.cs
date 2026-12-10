using LedgerFlow.Application.Integrations;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Integrations;
using LedgerFlow.Infrastructure.Integrations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class IntegrationPersistenceTests
{
    [Fact]
    public async Task DurableIntegrationStateEnforcesIdentityIdempotencyAndDeadLetterReadback()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIntegrationState_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            var correlationId = Guid.NewGuid();
            var payload = new byte[] { 1, 2, 3, 4 };
            const string hashA = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
            const string hashB = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
            const string hashC = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "INTG",
                    NameEn = "Integration Persistence Test",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "integration-admin",
                    DisplayName = "Integration Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;
            }

            var store = new EfIntegrationStateStore(connectionString);
            var version = new IntegrationContractVersion(1, 0);
            var createdAtUtc = DateTime.UtcNow;

            var outbox = await store.TryEnqueueOutboxAsync(
                new IntegrationOutboxWrite(
                    companyId,
                    "BANK.API",
                    "PAYMENT.SUBMIT",
                    hashA,
                    correlationId,
                    version,
                    payload,
                    hashB,
                    3,
                    createdAtUtc),
                cancellationToken);
            Assert.Equal(IntegrationStateWriteStatus.Recorded, outbox.Status);

            var duplicateOutbox = await store.TryEnqueueOutboxAsync(
                new IntegrationOutboxWrite(
                    companyId,
                    "BANK.API",
                    "PAYMENT.SUBMIT",
                    hashA,
                    Guid.NewGuid(),
                    version,
                    payload,
                    hashB,
                    3,
                    createdAtUtc.AddSeconds(1)),
                cancellationToken);
            Assert.Equal(IntegrationStateWriteStatus.Duplicate, duplicateOutbox.Status);
            Assert.Equal(outbox.Id, duplicateOutbox.Id);

            var inbox = await store.TryAddInboxAsync(
                new IntegrationInboxWrite(
                    companyId,
                    "BANK.API",
                    "remote-100",
                    hashC,
                    correlationId,
                    version,
                    payload,
                    hashB,
                    createdAtUtc),
                cancellationToken);
            Assert.Equal(IntegrationStateWriteStatus.Recorded, inbox.Status);

            var duplicateInbox = await store.TryAddInboxAsync(
                new IntegrationInboxWrite(
                    companyId,
                    "BANK.API",
                    "remote-100-duplicate",
                    hashC,
                    Guid.NewGuid(),
                    version,
                    payload,
                    hashB,
                    createdAtUtc.AddSeconds(1)),
                cancellationToken);
            Assert.Equal(IntegrationStateWriteStatus.Duplicate, duplicateInbox.Status);
            Assert.Equal(inbox.Id, duplicateInbox.Id);

            var attempt = await store.TryAppendAttemptAsync(
                new IntegrationDeliveryAttemptWrite(
                    companyId,
                    outbox.Id,
                    1,
                    createdAtUtc,
                    createdAtUtc.AddSeconds(1),
                    (byte)IntegrationAttemptOutcome.RetryableFailure,
                    1,
                    "TIMEOUT",
                    false,
                    null,
                    null),
                cancellationToken);
            Assert.Equal(IntegrationStateWriteStatus.Recorded, attempt.Status);

            var duplicateAttempt = await store.TryAppendAttemptAsync(
                new IntegrationDeliveryAttemptWrite(
                    companyId,
                    outbox.Id,
                    1,
                    createdAtUtc,
                    createdAtUtc.AddSeconds(1),
                    (byte)IntegrationAttemptOutcome.RetryableFailure,
                    1,
                    "TIMEOUT",
                    false,
                    null,
                    null),
                cancellationToken);
            Assert.Equal(IntegrationStateWriteStatus.Duplicate, duplicateAttempt.Status);
            Assert.Equal(attempt.Id, duplicateAttempt.Id);

            var auditId = await store.AppendAuditAsync(
                new IntegrationAuditWrite(
                    companyId,
                    correlationId,
                    "BANK.API",
                    "OUTBOX_ENQUEUED",
                    "OutboxMessage",
                    outbox.Id,
                    hashB,
                    userId,
                    createdAtUtc),
                cancellationToken);
            Assert.True(auditId > 0);

            var snapshot = await store.GetOutboxAsync(
                companyId,
                outbox.Id,
                cancellationToken);
            Assert.NotNull(snapshot);
            Assert.Equal(version, snapshot.ContractVersion);
            Assert.Equal(hashB, snapshot.PayloadHashSha256);
            Assert.Equal(IntegrationOutboxStatus.Pending, (IntegrationOutboxStatus)snapshot.Status);

            await using (var deadLetter = CreateContext(connectionString))
            {
                var entity = await deadLetter.IntegrationOutboxMessages
                    .SingleAsync(
                        row => row.Id == outbox.Id,
                        cancellationToken);
                entity.Status = (byte)IntegrationOutboxStatus.DeadLettered;
                entity.AttemptCount = 1;
                entity.LastAttemptAtUtc = createdAtUtc.AddSeconds(1);
                entity.LastFailureKind = 1;
                entity.LastFailureCode = "TIMEOUT";
                entity.DeadLetteredAtUtc = createdAtUtc.AddSeconds(2);
                await deadLetter.SaveChangesAsync(cancellationToken);
            }

            await using (var readback = CreateContext(connectionString))
            {
                var entity = await readback.IntegrationOutboxMessages
                    .AsNoTracking()
                    .SingleAsync(
                        row => row.Id == outbox.Id,
                        cancellationToken);
                Assert.Equal(
                    IntegrationOutboxStatus.DeadLettered,
                    (IntegrationOutboxStatus)entity.Status);
                Assert.NotNull(entity.DeadLetteredAtUtc);
                Assert.Equal("TIMEOUT", entity.LastFailureCode);

                Assert.Equal(
                    1,
                    await readback.IntegrationInboxMessages.CountAsync(cancellationToken));
                Assert.Equal(
                    1,
                    await readback.IntegrationDeliveryAttempts.CountAsync(cancellationToken));
                Assert.Equal(
                    1,
                    await readback.IntegrationAuditRecords.CountAsync(cancellationToken));
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReliableAdapterExecutionPersistsRetryDeliveryAuditAndReplayProtection()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAdapterExecution_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);
                var company = new Company
                {
                    Code = "ADAPTER",
                    NameEn = "Adapter Execution Test",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;
            }

            var store = new EfIntegrationStateStore(connectionString);
            var correlationId = Guid.NewGuid();
            const string idempotency =
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
            const string payloadHash =
                "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

            var queued = await store.TryEnqueueOutboxAsync(
                new IntegrationOutboxWrite(
                    companyId,
                    "BANK.API",
                    "PAYMENT.SUBMIT",
                    idempotency,
                    correlationId,
                    new IntegrationContractVersion(1, 0),
                    [10, 20, 30],
                    payloadHash,
                    3,
                    DateTime.UtcNow),
                cancellationToken);
            Assert.Equal(IntegrationStateWriteStatus.Recorded, queued.Status);

            var connector = new SequentialConnector();
            var endpoint = new IntegrationEndpointDescriptor(
                "BANK.API",
                IntegrationEnvironment.Test,
                new Uri("http://127.0.0.1:5110/"),
                credentialReference: null,
                TimeSpan.FromSeconds(1));
            var service = new IntegrationExecutionService(
                store,
                new IntegrationConnectorRegistry([connector]),
                new FixedEndpointResolver(endpoint),
                new NullCredentialProvider(),
                new ExactIntegrationContractCompatibilityPolicy(),
                new IntegrationRetryPolicy(
                    3,
                    TimeSpan.Zero,
                    TimeSpan.Zero,
                    2),
                TimeProvider.System);

            var first = await service.ExecuteAsync(
                companyId,
                queued.Id,
                IntegrationEnvironment.Test,
                cancellationToken);
            Assert.Equal(
                IntegrationExecutionStatus.RetryScheduled,
                first.Status);
            Assert.Equal(
                IntegrationFailureKind.RateLimited,
                first.FailureKind);

            var second = await service.ExecuteAsync(
                companyId,
                queued.Id,
                IntegrationEnvironment.Test,
                cancellationToken);
            Assert.Equal(
                IntegrationExecutionStatus.Delivered,
                second.Status);

            var replay = await service.ExecuteAsync(
                companyId,
                queued.Id,
                IntegrationEnvironment.Test,
                cancellationToken);
            Assert.Equal(
                IntegrationExecutionStatus.AlreadyTerminal,
                replay.Status);
            Assert.Equal(2, connector.Requests.Count);
            Assert.All(
                connector.Requests,
                request => Assert.Equal(
                    idempotency,
                    request.Metadata["IDEMPOTENCY_KEY_SHA256"]));

            await using var readback = CreateContext(connectionString);
            var outbox = await readback.IntegrationOutboxMessages
                .AsNoTracking()
                .SingleAsync(
                    row => row.Id == queued.Id,
                    cancellationToken);
            Assert.Equal(
                IntegrationOutboxStatus.Delivered,
                (IntegrationOutboxStatus)outbox.Status);
            Assert.Equal(2, outbox.AttemptCount);
            Assert.True(outbox.RemoteAcknowledged);
            Assert.Equal("remote-payment-900", outbox.RemoteExternalId);
            Assert.Null(outbox.LastFailureKind);
            Assert.Null(outbox.LastFailureCode);
            Assert.NotNull(outbox.CompletedAtUtc);

            var attempts = await readback.IntegrationDeliveryAttempts
                .AsNoTracking()
                .Where(row => row.OutboxMessageId == queued.Id)
                .OrderBy(row => row.AttemptNumber)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(2, attempts.Length);
            Assert.Equal(
                IntegrationAttemptOutcome.RetryableFailure,
                (IntegrationAttemptOutcome)attempts[0].Outcome);
            Assert.Equal(
                IntegrationAttemptOutcome.Delivered,
                (IntegrationAttemptOutcome)attempts[1].Outcome);

            var auditEvents = await readback.IntegrationAuditRecords
                .AsNoTracking()
                .Where(row => row.SubjectId == queued.Id)
                .OrderBy(row => row.Id)
                .Select(row => row.EventType)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(
                [
                    "DELIVERY_ATTEMPT_STARTED",
                    "DELIVERY_RETRY_SCHEDULED",
                    "DELIVERY_ATTEMPT_STARTED",
                    "DELIVERY_DELIVERED"
                ],
                auditEvents);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private sealed class SequentialConnector : IExternalSystemConnector
    {
        public string SystemKey => "BANK.API";

        public IntegrationContractVersion ContractVersion =>
            new(1, 0);

        public List<IntegrationConnectorRequest> Requests { get; } = [];

        public Task<IntegrationConnectorResponse> SendAsync(
            IntegrationConnectorRequest request,
            IntegrationEndpointDescriptor endpoint,
            IntegrationCredential? credential,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(
                Requests.Count == 1
                    ? IntegrationConnectorResponse.Failure(
                        IntegrationFailureKind.RateLimited,
                        "REMOTE_BUSY")
                    : IntegrationConnectorResponse.Success(
                        new CanonicalExternalReference(
                            "BANK.API",
                            "remote-payment-900")));
        }
    }

    private sealed class FixedEndpointResolver(
        IntegrationEndpointDescriptor endpoint)
        : IIntegrationEndpointResolver
    {
        public IntegrationEndpointDescriptor Resolve(
            string systemKey,
            IntegrationEnvironment environment) =>
            endpoint;
    }

    private sealed class NullCredentialProvider
        : IIntegrationCredentialProvider
    {
        public ValueTask<IntegrationCredential?> GetAsync(
            IntegrationCredentialRequest request,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IntegrationCredential?>(null);
    }

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for SQL Server integration tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            IF DB_ID(@DatabaseName) IS NOT NULL
            BEGIN
                DECLARE @QuotedDatabaseName nvarchar(258) = QUOTENAME(@DatabaseName);
                EXEC(N'ALTER DATABASE ' + @QuotedDatabaseName + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');
                EXEC(N'DROP DATABASE ' + @QuotedDatabaseName + N';');
            END;
            """,
            connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.ExecuteNonQuery();
    }
}
