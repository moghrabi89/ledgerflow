using System.Text.Json;
using LedgerFlow.Application.Operations;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Operations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class ApplicationReleaseStoreTests
{
    [Fact]
    public async Task ReleaseRecordingIsAtomicAuditedAndIdempotent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowRelease_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "RELEASE",
                    NameEn = "Release Test Company",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "release-admin",
                    DisplayName = "Release Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;
            }

            var store = new EfApplicationReleaseStore(connectionString);
            var occurredAtUtc = new DateTime(2026, 12, 8, 8, 15, 0, DateTimeKind.Utc);
            var correlationId = Guid.Parse("59561de6-e519-4051-b3ca-6015db3dc626");
            var artifactHash = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
            var mutation = new ApplicationReleaseMutation(
                "0.1.0",
                "1.0",
                "20261206110000_AddPersistenceIntegrityGuards",
                "0123456789abcdef0123456789abcdef01234567",
                artifactHash,
                "controlled deployment");

            var first = await store.RecordAsync(
                companyId,
                userId,
                correlationId,
                occurredAtUtc,
                mutation,
                cancellationToken);
            var second = await store.RecordAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(1),
                mutation,
                cancellationToken);

            Assert.Equal(ApplicationReleaseStoreWriteStatus.Recorded, first.Status);
            Assert.Equal(ApplicationReleaseStoreWriteStatus.AlreadyRecorded, second.Status);
            Assert.NotNull(first.Release);
            Assert.NotNull(second.Release);
            Assert.Equal(first.Release.Id, second.Release.Id);
            Assert.Equal(mutation.GitCommitSha, first.Release.GitCommitSha);
            Assert.Equal(mutation.ApiVersion, first.Release.ApiVersion);
            Assert.Equal(artifactHash, first.Release.ArtifactSha256);

            var latest = await store.GetLatestAsync(companyId, cancellationToken);
            Assert.NotNull(latest);
            Assert.Equal(first.Release.Id, latest.Id);
            Assert.Equal("controlled deployment", latest.OperatorNotes);

            await using var verification = CreateContext(connectionString);
            var releases = await verification.ApplicationReleases
                .AsNoTracking()
                .Where(candidate => candidate.CompanyId == companyId)
                .ToArrayAsync(cancellationToken);
            var audits = await verification.AuditEvents
                .AsNoTracking()
                .Where(candidate =>
                    candidate.CompanyId == companyId &&
                    candidate.EventType == "APPLICATION_RELEASE_RECORDED")
                .ToArrayAsync(cancellationToken);

            Assert.Single(releases);
            Assert.Single(audits);
            Assert.Equal(userId, releases[0].InstalledByUserId);
            Assert.Equal(correlationId, audits[0].CorrelationId);
            Assert.Equal(releases[0].Id, audits[0].EntityId);

            using var provenance = JsonDocument.Parse(
                releases[0].Notes ?? throw new InvalidOperationException("Release provenance was not stored."));
            Assert.Equal("1.0", provenance.RootElement.GetProperty("ApiVersion").GetString());
            Assert.Equal(mutation.GitCommitSha, provenance.RootElement.GetProperty("GitCommitSha").GetString());

            using var auditState = JsonDocument.Parse(
                audits[0].AfterJson ?? throw new InvalidOperationException("Release audit state was not stored."));
            Assert.Equal(
                Convert.ToHexString(artifactHash).ToLowerInvariant(),
                auditState.RootElement.GetProperty("ArtifactSha256").GetString());
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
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
