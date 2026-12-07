using LedgerFlow.Application.Audit;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Audit;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class AuditQueryStoreTests
{
    [Fact]
    public async Task QueryIsCompanyScopedFilteredAndCursorPaged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAuditViewer_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long primaryCompanyId;
            long foreignCompanyId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var primary = Company("AUDIT1", "Audit Company One");
                var foreign = Company("AUDIT2", "Audit Company Two");
                context.Companies.AddRange(primary, foreign);
                await context.SaveChangesAsync(cancellationToken);

                primaryCompanyId = primary.Id;
                foreignCompanyId = foreign.Id;

                context.AuditEvents.AddRange(
                    Event(primaryCompanyId, "USER_CREATED", "User", 10, 8),
                    Event(primaryCompanyId, "PERIOD_LOCKED", "AccountingPeriod", 20, 9),
                    Event(primaryCompanyId, "PERIOD_REOPENED", "AccountingPeriod", 20, 10),
                    Event(foreignCompanyId, "PERIOD_LOCKED", "AccountingPeriod", 99, 11));

                await context.SaveChangesAsync(cancellationToken);
            }

            var store = new EfAuditQueryStore(connectionString);
            var firstPage = await store.QueryAsync(
                primaryCompanyId,
                Criteria(pageSize: 2),
                cancellationToken);

            Assert.Equal(2, firstPage.Items.Count);
            Assert.All(firstPage.Items, item => Assert.Equal(primaryCompanyId, item.CompanyId));
            Assert.Equal("PERIOD_REOPENED", firstPage.Items[0].EventType);
            Assert.NotNull(firstPage.NextBeforeId);

            var secondPage = await store.QueryAsync(
                primaryCompanyId,
                Criteria(beforeId: firstPage.NextBeforeId, pageSize: 2),
                cancellationToken);

            Assert.Single(secondPage.Items);
            Assert.Equal("USER_CREATED", secondPage.Items[0].EventType);
            Assert.Null(secondPage.NextBeforeId);

            var filtered = await store.QueryAsync(
                primaryCompanyId,
                Criteria(
                    eventType: "PERIOD_LOCKED",
                    entityType: "AccountingPeriod",
                    entityId: 20,
                    pageSize: 10),
                cancellationToken);

            var locked = Assert.Single(filtered.Items);
            Assert.Equal(primaryCompanyId, locked.CompanyId);
            Assert.Equal("PERIOD_LOCKED", locked.EventType);
            Assert.Equal(20, locked.EntityId);

            var foreignLookup = await store.QueryAsync(
                primaryCompanyId,
                Criteria(entityId: 99, pageSize: 10),
                cancellationToken);

            Assert.Empty(foreignLookup.Items);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Company Company(string code, string name) =>
        new()
        {
            Code = code,
            NameEn = name,
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static AuditEvent Event(
        long companyId,
        string eventType,
        string entityType,
        long entityId,
        int minute) =>
        new()
        {
            CompanyId = companyId,
            UserId = null,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = new DateTime(2026, 12, 7, 11, minute, 0, DateTimeKind.Utc),
            CorrelationId = Guid.NewGuid(),
            Reason = "Integration test"
        };

    private static AuditQueryCriteria Criteria(
        long? beforeId = null,
        string? eventType = null,
        string? entityType = null,
        long? entityId = null,
        int pageSize = 100) =>
        new(
            beforeId,
            null,
            null,
            null,
            eventType,
            entityType,
            entityId,
            pageSize);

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
