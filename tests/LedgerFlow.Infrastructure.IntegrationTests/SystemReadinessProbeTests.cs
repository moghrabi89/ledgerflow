using LedgerFlow.Infrastructure.Operations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class SystemReadinessProbeTests
{
    [Fact]
    public async Task MissingConnectionStringFailsClosed()
    {
        var probe = new EfSystemReadinessProbe(null);

        var result = await probe.CheckAsync(TestContext.Current.CancellationToken);

        Assert.False(result.DatabaseReachable);
        Assert.False(result.SchemaCompatible);
        Assert.False(result.IsReady);
        Assert.NotEqual("unknown", result.ExpectedSchemaVersion);
        Assert.Equal("unknown", result.AppliedSchemaVersion);
    }

    [Fact]
    public async Task MigratedDatabaseIsReadyAndReportsMatchingSchema()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReadiness_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var beforeMigration = new EfSystemReadinessProbe(connectionString);
            var before = await beforeMigration.CheckAsync(cancellationToken);
            Assert.False(before.IsReady);

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);
            }

            var afterMigration = new EfSystemReadinessProbe(connectionString);
            var after = await afterMigration.CheckAsync(cancellationToken);

            Assert.True(after.DatabaseReachable);
            Assert.True(after.SchemaCompatible);
            Assert.True(after.IsReady);
            Assert.Equal(after.ExpectedSchemaVersion, after.AppliedSchemaVersion);
            Assert.NotEqual("unknown", after.AppliedSchemaVersion);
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
