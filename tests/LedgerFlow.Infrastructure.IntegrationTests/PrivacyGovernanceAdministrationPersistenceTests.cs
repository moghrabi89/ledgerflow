using LedgerFlow.Application.Privacy;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Privacy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PrivacyGovernanceAdministrationPersistenceTests
{
    [Fact]
    public async Task ProcessingRegistryConsentAndWithdrawalRoundTripWithMinimizedAudit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var master = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyGovernanceAdmin_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(master, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedCompanyAndUserAsync(context, cancellationToken);
            var store = new EfPrivacyGovernanceAdministrationStore(connectionString);
            var actor = Actor(fixture.CompanyId, fixture.UserId);

            var retention = await store.CreateRetentionPolicyAsync(
                actor,
                new RetentionPolicyDefinition(
                    "CUSTOMER-FINANCE",
                    DataClassification.SensitivePersonal,
                    new DateOnly(2026, 1, 1),
                    null,
                    3650),
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, retention.Status);
            Assert.NotNull(retention.Value);

            var notice = await store.CreateNoticeVersionAsync(
                actor,
                new PrivacyNoticeVersionDefinition(
                    "CUSTOMER-NOTICE",
                    "1.0",
                    new string('A', 64),
                    actor.OccurredAtUtc,
                    new DateOnly(2026, 12, 9),
                    null),
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, notice.Status);
            Assert.NotNull(notice.Value);

            var activity = await store.CreateProcessingActivityAsync(
                actor,
                ProcessingDefinition(retention.Value.Id, notice.Value.Id),
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, activity.Status);
            Assert.NotNull(activity.Value);

            var consent = await store.GrantConsentAsync(
                actor,
                new PrivacyConsentGrantDefinition(
                    activity.Value.Id,
                    notice.Value.Id,
                    "Party",
                    42,
                    "CONSENT-EVIDENCE-001",
                    actor.OccurredAtUtc),
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, consent.Status);
            Assert.NotNull(consent.Value);

            var withdrawn = await store.WithdrawConsentAsync(
                actor,
                consent.Value.Id,
                "Subject withdrew consent.",
                consent.Value.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, withdrawn.Status);
            Assert.NotNull(withdrawn.Value);
            Assert.NotNull(withdrawn.Value.WithdrawnAtUtc);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(1, await verification.PrivacyProcessingActivities.CountAsync(cancellationToken));
            Assert.Equal(1, await verification.PrivacyConsentRecords.CountAsync(cancellationToken));

            var consentAudit = await verification.AuditEvents
                .Where(entry => entry.EntityType == "PrivacyConsentRecord")
                .Select(entry => new { entry.Reason, entry.BeforeJson, entry.AfterJson })
                .ToArrayAsync(cancellationToken);
            Assert.NotEmpty(consentAudit);
            Assert.All(consentAudit, entry =>
            {
                Assert.Null(entry.Reason);
                Assert.DoesNotContain("Party", entry.BeforeJson ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain("Party", entry.AfterJson ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain("CONSENT-EVIDENCE-001", entry.BeforeJson ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain("CONSENT-EVIDENCE-001", entry.AfterJson ?? string.Empty, StringComparison.Ordinal);
            });
        }
        finally
        {
            DropDatabase(master, databaseName);
        }
    }

    [Fact]
    public async Task ActivityRejectsCrossCompanyGovernanceReferences()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var master = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyGovernanceIsolation_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(master, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var first = await SeedCompanyAndUserAsync(context, cancellationToken);
            var second = await SeedCompanyAndUserAsync(context, cancellationToken);

            var firstStore = new EfPrivacyGovernanceAdministrationStore(connectionString);
            var firstActor = Actor(first.CompanyId, first.UserId);
            var secondActor = Actor(second.CompanyId, second.UserId);

            var retention = await firstStore.CreateRetentionPolicyAsync(
                firstActor,
                new RetentionPolicyDefinition(
                    "FIRST-COMPANY",
                    DataClassification.SensitivePersonal,
                    new DateOnly(2026, 1, 1),
                    null,
                    365),
                cancellationToken);
            var notice = await firstStore.CreateNoticeVersionAsync(
                firstActor,
                new PrivacyNoticeVersionDefinition(
                    "FIRST-NOTICE",
                    "1.0",
                    new string('B', 64),
                    firstActor.OccurredAtUtc,
                    new DateOnly(2026, 12, 9),
                    null),
                cancellationToken);

            Assert.NotNull(retention.Value);
            Assert.NotNull(notice.Value);

            var result = await firstStore.CreateProcessingActivityAsync(
                secondActor,
                ProcessingDefinition(retention.Value.Id, notice.Value.Id),
                cancellationToken);

            Assert.Equal(PrivacyGovernanceStoreStatus.InvalidReference, result.Status);
        }
        finally
        {
            DropDatabase(master, databaseName);
        }
    }

    [Fact]
    public async Task LegalHoldPlacementAndReleaseAreAttributableAndConcurrencyProtected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var master = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyHoldAdmin_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(master, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedCompanyAndUserAsync(context, cancellationToken);

            var policy = new PrivacyRetentionPolicy
            {
                CompanyId = fixture.CompanyId,
                PolicyKey = "HOLD-POLICY",
                MinimumClassification = (byte)DataClassification.SensitivePersonal,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                RetentionDays = 365,
                CreatedByUserId = fixture.UserId
            };
            context.PrivacyRetentionPolicies.Add(policy);
            await context.SaveChangesAsync(cancellationToken);

            var governed = new PrivacyGovernedRecord
            {
                CompanyId = fixture.CompanyId,
                RecordType = "Party",
                RecordId = 42,
                Classification = (byte)DataClassification.SensitivePersonal,
                RetentionPolicyId = policy.Id,
                RecordDate = new DateOnly(2026, 1, 1),
                RetentionUntil = new DateOnly(2027, 1, 1),
                CreatedByUserId = fixture.UserId
            };
            context.PrivacyGovernedRecords.Add(governed);
            await context.SaveChangesAsync(cancellationToken);

            var store = new EfPrivacyGovernanceAdministrationStore(connectionString);
            var actor = Actor(fixture.CompanyId, fixture.UserId);
            var placed = await store.PlaceLegalHoldAsync(
                actor,
                new PlacePrivacyLegalHoldCommand(
                    governed.Id,
                    "LEGAL-HOLD-001",
                    "Preserve evidence."),
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, placed.Status);
            Assert.NotNull(placed.Value);

            var released = await store.ReleaseLegalHoldAsync(
                actor,
                placed.Value.Id,
                "Authorized release.",
                placed.Value.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, released.Status);
            Assert.NotNull(released.Value);
            Assert.NotNull(released.Value.ReleasedAtUtc);

            var stale = await store.ReleaseLegalHoldAsync(
                actor,
                placed.Value.Id,
                "Stale retry.",
                placed.Value.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.InvalidState, stale.Status);
        }
        finally
        {
            DropDatabase(master, databaseName);
        }
    }

    private static PrivacyProcessingActivityDefinition ProcessingDefinition(
        long retentionPolicyId,
        long noticeVersionId) =>
        new(
            "CUSTOMER-BILLING",
            "Customer billing",
            "Generate and reconcile customer billing.",
            "DEPLOYMENT-CONFIGURED-BASIS",
            "Identity and financial billing data.",
            "Natural-person customers.",
            "Authorized billing recipients.",
            false,
            null,
            "Access control, encryption and audit.",
            DataClassification.SensitivePersonal,
            retentionPolicyId,
            noticeVersionId,
            true,
            "LedgerFlow Controller",
            "controller-ref",
            "Approved Processor",
            "processor-ref",
            "Privacy DPO",
            "dpo-ref",
            PrivacyProcessingRiskLevel.High,
            PrivacyDpiaStatus.Completed,
            "DPIA-2026-001",
            new DateOnly(2026, 12, 9),
            null);

    private static PrivacyGovernanceActor Actor(long companyId, long userId) =>
        new(
            companyId,
            userId,
            new HashSet<string>(StringComparer.Ordinal),
            Guid.Parse("95da3e2a-cf74-4693-bce1-4ac6e3a09715"),
            new DateTime(2026, 12, 9, 16, 0, 0, DateTimeKind.Utc));

    private static async Task<Fixture> SeedCompanyAndUserAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        var company = new Company
        {
            Code = $"PG{Guid.NewGuid():N}"[..12],
            NameEn = "Privacy Governance Test",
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
            Username = $"pg-{Guid.NewGuid():N}"[..20],
            DisplayName = "Privacy Governance Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);
        return new Fixture(company.Id, user.Id);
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

    private sealed record Fixture(long CompanyId, long UserId);
}
