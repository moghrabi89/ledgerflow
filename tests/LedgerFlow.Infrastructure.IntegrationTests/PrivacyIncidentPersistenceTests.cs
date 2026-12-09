using LedgerFlow.Application.Privacy;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Privacy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PrivacyIncidentPersistenceTests
{
    [Fact]
    public async Task SeriousIncidentRequiresNotificationEvidenceAndAuditsOnlyMinimizedState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var master = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPrivacyIncident_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(master, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedCompanyAndUserAsync(context, cancellationToken);
            var store = new EfPrivacyIncidentStore(connectionString);
            var actor = Actor(fixture.CompanyId, fixture.UserId, Utc(20));

            var created = await store.CreateAsync(
                actor,
                new("INC-2026-001", "Sensitive breach summary.", Utc(12)),
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, created.Status);
            Assert.NotNull(created.Value);

            var assessed = await store.AssessAsync(
                actor,
                created.Value.Id,
                new(
                    PrivacyIncidentSeverity.High,
                    true,
                    7,
                    "Financial data and identifiers.",
                    "Contained and credentials rotated."),
                created.Value.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, assessed.Status);
            Assert.NotNull(assessed.Value);
            Assert.Equal(Utc(12).AddHours(24), assessed.Value.SubjectNotificationDueAtUtc);
            Assert.Equal(Utc(12).AddHours(72), assessed.Value.AuthorityNotificationDueAtUtc);

            var earlyClose = await store.CloseAsync(
                actor,
                assessed.Value.Id,
                "CLOSE-TOO-EARLY",
                assessed.Value.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.InvalidState, earlyClose.Status);

            var notified = await store.RecordNotificationsAsync(
                actor,
                assessed.Value.Id,
                new(
                    Utc(18),
                    "SUBJECT-NOTICE-001",
                    Utc(19),
                    "AUTHORITY-NOTICE-001"),
                assessed.Value.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, notified.Status);
            Assert.NotNull(notified.Value);

            var closed = await store.CloseAsync(
                actor,
                notified.Value.Id,
                "INCIDENT-CLOSE-001",
                notified.Value.RowVersion,
                cancellationToken);
            Assert.Equal(PrivacyGovernanceStoreStatus.Success, closed.Status);
            Assert.NotNull(closed.Value);
            Assert.Equal(PrivacyIncidentStatus.Closed, closed.Value.Status);

            await using var verify = CreateContext(connectionString);
            var audits = await verify.AuditEvents
                .AsNoTracking()
                .Where(entry => entry.EntityType == "PrivacyIncident")
                .Select(entry => new { entry.BeforeJson, entry.AfterJson })
                .ToArrayAsync(cancellationToken);
            Assert.NotEmpty(audits);
            Assert.All(audits, entry =>
            {
                Assert.DoesNotContain("Financial data and identifiers.", entry.BeforeJson ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain("Financial data and identifiers.", entry.AfterJson ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain("SUBJECT-NOTICE-001", entry.AfterJson ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain("AUTHORITY-NOTICE-001", entry.AfterJson ?? string.Empty, StringComparison.Ordinal);
            });
        }
        finally
        {
            DropDatabase(master, databaseName);
        }
    }

    private static PrivacyGovernanceActor Actor(long companyId, long userId, DateTime occurredAtUtc) =>
        new(
            companyId,
            userId,
            new HashSet<string>(StringComparer.Ordinal),
            Guid.Parse("c264ebea-a917-4d94-8240-b73598d03223"),
            occurredAtUtc);

    private static DateTime Utc(int hour) =>
        new(2026, 12, 9, hour, 0, 0, DateTimeKind.Utc);

    private static async Task<(long CompanyId, long UserId)> SeedCompanyAndUserAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        var company = new Company
        {
            Code = $"PI{Guid.NewGuid():N}"[..12],
            NameEn = "Privacy Incident Test",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = Utc(10)
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"pi-{Guid.NewGuid():N}"[..20],
            DisplayName = "Privacy Incident Operator",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = Utc(10)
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
        return new(options);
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
