using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Privacy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PrivacySubjectRequestPersistenceTests
{
    [Fact]
    public async Task ErasureReviewIsBlockedWhileRetentionIsActive()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var master = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyRequestRetention_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(master, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedFixtureAsync(
                context,
                new DateOnly(2026, 1, 1),
                new DateOnly(2027, 12, 31),
                cancellationToken);

            var store = new EfPrivacySubjectRequestStore(connectionString);
            var actor = Actor(fixture.CompanyId, fixture.UserId);
            var created = await store.CreateAsync(
                actor,
                Definition(
                    actor.OccurredAtUtc,
                    PrivacySubjectRequestKind.ErasureOrConcealment,
                    fixture.GovernedRecordId,
                    "DSR-RETENTION"),
                cancellationToken);

            Assert.Equal(PrivacySubjectRequestStoreStatus.Success, created.Status);
            Assert.NotNull(created.Request);

            var reviewed = await store.StartReviewAsync(
                actor,
                created.Request.Id,
                created.Request.RowVersion,
                cancellationToken);

            Assert.Equal(PrivacySubjectRequestStoreStatus.Success, reviewed.Status);
            Assert.NotNull(reviewed.Request);
            Assert.Equal(
                PrivacySubjectRequestStatus.BlockedRetentionConflict,
                reviewed.Request.Status);
            Assert.Equal("ACTIVE_RETENTION", reviewed.Request.DecisionReason);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                1,
                await verification.PrivacyGovernedRecords.CountAsync(
                    record => record.Id == fixture.GovernedRecordId,
                    cancellationToken));
            Assert.Contains(
                await verification.AuditEvents
                    .Where(entry => entry.EntityType == "PrivacySubjectRequest")
                    .Select(entry => entry.EventType)
                    .ToArrayAsync(cancellationToken),
                eventType => eventType == "PRIVACY_SUBJECT_REQUEST_BLOCKED");
        }
        finally
        {
            DropDatabase(master, databaseName);
        }
    }

    [Fact]
    public async Task ErasureReviewIsBlockedByActiveLegalHoldAfterRetentionExpires()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var master = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyRequestHold_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(master, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedFixtureAsync(
                context,
                new DateOnly(2025, 1, 1),
                new DateOnly(2026, 1, 1),
                cancellationToken);

            context.PrivacyLegalHolds.Add(new PrivacyLegalHold
            {
                CompanyId = fixture.CompanyId,
                PrivacyGovernedRecordId = fixture.GovernedRecordId,
                HoldKey = "HOLD-DSR-001",
                Reason = "Controlled legal preservation.",
                PlacedAtUtc = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
                PlacedByUserId = fixture.UserId
            });
            await context.SaveChangesAsync(cancellationToken);

            var store = new EfPrivacySubjectRequestStore(connectionString);
            var actor = Actor(fixture.CompanyId, fixture.UserId);
            var created = await store.CreateAsync(
                actor,
                Definition(
                    actor.OccurredAtUtc,
                    PrivacySubjectRequestKind.ErasureOrConcealment,
                    fixture.GovernedRecordId,
                    "DSR-HOLD"),
                cancellationToken);

            Assert.NotNull(created.Request);
            var reviewed = await store.StartReviewAsync(
                actor,
                created.Request.Id,
                created.Request.RowVersion,
                cancellationToken);

            Assert.Equal(
                PrivacySubjectRequestStatus.BlockedRetentionConflict,
                reviewed.Request!.Status);
            Assert.Equal("ACTIVE_LEGAL_HOLD", reviewed.Request.DecisionReason);
        }
        finally
        {
            DropDatabase(master, databaseName);
        }
    }

    [Fact]
    public async Task ApprovedRequestCanCompleteWithoutDeletingGovernedRecord()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var master = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyRequestComplete_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(master, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedFixtureAsync(
                context,
                new DateOnly(2025, 1, 1),
                new DateOnly(2026, 1, 1),
                cancellationToken);

            var store = new EfPrivacySubjectRequestStore(connectionString);
            var actor = Actor(fixture.CompanyId, fixture.UserId);
            var created = await store.CreateAsync(
                actor,
                Definition(
                    actor.OccurredAtUtc,
                    PrivacySubjectRequestKind.ErasureOrConcealment,
                    fixture.GovernedRecordId,
                    "DSR-COMPLETE"),
                cancellationToken);

            Assert.NotNull(created.Request);
            var reviewed = await store.StartReviewAsync(
                actor,
                created.Request.Id,
                created.Request.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacySubjectRequestStatus.InReview, reviewed.Request!.Status);

            var decided = await store.DecideAsync(
                actor,
                reviewed.Request.Id,
                true,
                "Authorized after retention review.",
                reviewed.Request.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacySubjectRequestStatus.Approved, decided.Request!.Status);

            var completed = await store.CompleteAsync(
                actor,
                decided.Request.Id,
                "CASE-EXECUTION-2026-001",
                decided.Request.RowVersion,
                cancellationToken);

            Assert.Equal(PrivacySubjectRequestStatus.Completed, completed.Request!.Status);
            Assert.Equal("CASE-EXECUTION-2026-001", completed.Request.CompletionReference);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                1,
                await verification.PrivacyGovernedRecords.CountAsync(
                    record => record.Id == fixture.GovernedRecordId,
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.PrivacySubjectRequests.CountAsync(
                    request => request.Id == completed.Request.Id,
                    cancellationToken));
        }
        finally
        {
            DropDatabase(master, databaseName);
        }
    }

    private static PrivacySubjectRequestActor Actor(long companyId, long userId) =>
        new(
            companyId,
            userId,
            new HashSet<string>(
                [PermissionKeys.PrivacyRequestsManage],
                StringComparer.Ordinal),
            Guid.Parse("5aa3d2dd-0c75-4e0a-a39f-297b69d7af27"),
            new DateTime(2026, 12, 9, 16, 0, 0, DateTimeKind.Utc));

    private static PrivacySubjectRequestDefinition Definition(
        DateTime receivedAtUtc,
        PrivacySubjectRequestKind kind,
        long governedRecordId,
        string key) =>
        new(
            key,
            kind,
            "Party",
            42,
            "Controlled subject-rights request.",
            receivedAtUtc,
            receivedAtUtc.AddDays(20),
            [governedRecordId]);

    private static async Task<Fixture> SeedFixtureAsync(
        LedgerFlowDbContext context,
        DateOnly recordDate,
        DateOnly retentionUntil,
        CancellationToken cancellationToken)
    {
        var company = new Company
        {
            Code = $"PRV{Guid.NewGuid():N}"[..12],
            NameEn = "Privacy Subject Request Test",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"privacy-{Guid.NewGuid():N}"[..20],
            DisplayName = "Privacy Reviewer",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);

        var policy = new PrivacyRetentionPolicy
        {
            CompanyId = company.Id,
            PolicyKey = "DSR-TEST",
            MinimumClassification = (byte)DataClassification.SensitivePersonal,
            EffectiveFrom = new DateOnly(2025, 1, 1),
            RetentionDays = 365,
            CreatedByUserId = user.Id
        };
        context.PrivacyRetentionPolicies.Add(policy);
        await context.SaveChangesAsync(cancellationToken);

        var record = new PrivacyGovernedRecord
        {
            CompanyId = company.Id,
            RecordType = "Party",
            RecordId = 42,
            Classification = (byte)DataClassification.SensitivePersonal,
            RetentionPolicyId = policy.Id,
            RecordDate = recordDate,
            RetentionUntil = retentionUntil,
            CreatedByUserId = user.Id
        };
        context.PrivacyGovernedRecords.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        return new Fixture(company.Id, user.Id, record.Id);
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

    private sealed record Fixture(long CompanyId, long UserId, long GovernedRecordId);
}
