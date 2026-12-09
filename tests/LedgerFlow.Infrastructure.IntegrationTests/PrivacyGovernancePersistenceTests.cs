using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PrivacyGovernancePersistenceTests
{
    [Fact]
    public async Task GovernedRecordPersistsRetentionPolicyAndLegalHold()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyGovernance_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);

            var (companyId, userId) = await SeedCompanyAndUserAsync(context, cancellationToken);

            var policy = new PrivacyRetentionPolicy
            {
                CompanyId = companyId,
                PolicyKey = "FINANCIAL-PERSONAL",
                MinimumClassification = (byte)DataClassification.SensitivePersonal,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                RetentionDays = 2555,
                IsActive = true,
                CreatedByUserId = userId
            };
            context.PrivacyRetentionPolicies.Add(policy);
            await context.SaveChangesAsync(cancellationToken);

            var record = new PrivacyGovernedRecord
            {
                CompanyId = companyId,
                RecordType = "Party",
                RecordId = 42,
                Classification = (byte)DataClassification.SensitivePersonal,
                RetentionPolicyId = policy.Id,
                RecordDate = new DateOnly(2026, 12, 9),
                RetentionUntil = new DateOnly(2033, 12, 8),
                CreatedByUserId = userId
            };
            context.PrivacyGovernedRecords.Add(record);
            await context.SaveChangesAsync(cancellationToken);

            context.PrivacyLegalHolds.Add(new PrivacyLegalHold
            {
                CompanyId = companyId,
                PrivacyGovernedRecordId = record.Id,
                HoldKey = "AUDIT-2026-001",
                Reason = "Controlled audit preservation.",
                PlacedAtUtc = new DateTime(2026, 12, 9, 15, 30, 0, DateTimeKind.Utc),
                PlacedByUserId = userId
            });
            await context.SaveChangesAsync(cancellationToken);

            var persisted = await context.PrivacyGovernedRecords
                .AsNoTracking()
                .SingleAsync(candidate => candidate.Id == record.Id, cancellationToken);
            var hold = await context.PrivacyLegalHolds
                .AsNoTracking()
                .SingleAsync(candidate => candidate.PrivacyGovernedRecordId == record.Id, cancellationToken);

            Assert.Equal((byte)DataClassification.SensitivePersonal, persisted.Classification);
            Assert.Equal(policy.Id, persisted.RetentionPolicyId);
            Assert.Equal(new DateOnly(2033, 12, 8), persisted.RetentionUntil);
            Assert.Null(hold.ReleasedAtUtc);
            Assert.Equal(8, persisted.RowVersion.Length);
            Assert.Equal(8, hold.RowVersion.Length);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DatabaseRejectsSecondActiveLegalHoldForSameGovernedRecord()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyHold_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long recordId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);
                (companyId, userId) = await SeedCompanyAndUserAsync(context, cancellationToken);
                recordId = await SeedGovernedRecordAsync(context, companyId, userId, cancellationToken);

                context.PrivacyLegalHolds.Add(new PrivacyLegalHold
                {
                    CompanyId = companyId,
                    PrivacyGovernedRecordId = recordId,
                    HoldKey = "HOLD-ONE",
                    Reason = "First active hold.",
                    PlacedAtUtc = DateTime.UtcNow,
                    PlacedByUserId = userId
                });
                await context.SaveChangesAsync(cancellationToken);
            }

            await using var duplicateContext = CreateContext(connectionString);
            duplicateContext.PrivacyLegalHolds.Add(new PrivacyLegalHold
            {
                CompanyId = companyId,
                PrivacyGovernedRecordId = recordId,
                HoldKey = "HOLD-TWO",
                Reason = "Second active hold must be rejected.",
                PlacedAtUtc = DateTime.UtcNow.AddMinutes(1),
                PlacedByUserId = userId
            });

            await Assert.ThrowsAsync<DbUpdateException>(
                () => duplicateContext.SaveChangesAsync(cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DatabaseRejectsRetentionWindowThatEndsBeforeRecordDate()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyRetention_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var (companyId, userId) = await SeedCompanyAndUserAsync(context, cancellationToken);

            var policy = new PrivacyRetentionPolicy
            {
                CompanyId = companyId,
                PolicyKey = "RETENTION-GUARD",
                MinimumClassification = (byte)DataClassification.Confidential,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                RetentionDays = 365,
                CreatedByUserId = userId
            };
            context.PrivacyRetentionPolicies.Add(policy);
            await context.SaveChangesAsync(cancellationToken);

            context.PrivacyGovernedRecords.Add(new PrivacyGovernedRecord
            {
                CompanyId = companyId,
                RecordType = "Voucher",
                RecordId = 7,
                Classification = (byte)DataClassification.Confidential,
                RetentionPolicyId = policy.Id,
                RecordDate = new DateOnly(2026, 12, 9),
                RetentionUntil = new DateOnly(2026, 12, 8),
                CreatedByUserId = userId
            });

            await Assert.ThrowsAsync<DbUpdateException>(
                () => context.SaveChangesAsync(cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<long> SeedGovernedRecordAsync(
        LedgerFlowDbContext context,
        long companyId,
        long userId,
        CancellationToken cancellationToken)
    {
        var policy = new PrivacyRetentionPolicy
        {
            CompanyId = companyId,
            PolicyKey = "LEGAL-HOLD-BASE",
            MinimumClassification = (byte)DataClassification.Confidential,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            RetentionDays = 365,
            CreatedByUserId = userId
        };
        context.PrivacyRetentionPolicies.Add(policy);
        await context.SaveChangesAsync(cancellationToken);

        var record = new PrivacyGovernedRecord
        {
            CompanyId = companyId,
            RecordType = "JournalEntry",
            RecordId = 1,
            Classification = (byte)DataClassification.Confidential,
            RetentionPolicyId = policy.Id,
            RecordDate = new DateOnly(2026, 12, 9),
            RetentionUntil = new DateOnly(2027, 12, 9),
            CreatedByUserId = userId
        };
        context.PrivacyGovernedRecords.Add(record);
        await context.SaveChangesAsync(cancellationToken);
        return record.Id;
    }

    private static async Task<(long CompanyId, long UserId)> SeedCompanyAndUserAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        var company = new Company
        {
            Code = "PRIV",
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
            Username = "privacy-admin",
            DisplayName = "Privacy Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);

        return (company.Id, user.Id);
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
