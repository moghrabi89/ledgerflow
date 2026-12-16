using LedgerFlow.Application.Operations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Operations;

public sealed class EfSystemReadinessProbe(string? connectionString) : ISystemReadinessProbe
{
    private static readonly Lazy<string> CachedExpectedSchemaVersion =
        new(ResolveExpectedSchemaVersion);
    private const string UnknownSchemaVersion = "unknown";
    private readonly string? _connectionString = connectionString;

    public async Task<SystemReadinessSnapshot> CheckAsync(CancellationToken cancellationToken)
    {
        var expectedSchemaVersion = ExpectedSchemaVersion();

        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            return NotReady(expectedSchemaVersion);
        }

        await using var context = CreateContext();

        try
        {
            if (!await context.Database.CanConnectAsync(cancellationToken))
            {
                return NotReady(expectedSchemaVersion);
            }

            var appliedMigrations = (await context.Database
                    .GetAppliedMigrationsAsync(cancellationToken))
                .ToArray();
            var pendingMigrations = (await context.Database
                    .GetPendingMigrationsAsync(cancellationToken))
                .ToArray();

            var appliedSchemaVersion =
                appliedMigrations.LastOrDefault() ?? UnknownSchemaVersion;
            var schemaCompatible =
                pendingMigrations.Length == 0 &&
                string.Equals(
                    appliedSchemaVersion,
                    expectedSchemaVersion,
                    StringComparison.Ordinal);

            return new SystemReadinessSnapshot(
                true,
                schemaCompatible,
                expectedSchemaVersion,
                appliedSchemaVersion);
        }
        catch (SqlException)
        {
            return NotReady(expectedSchemaVersion);
        }
        catch (InvalidOperationException)
        {
            return NotReady(expectedSchemaVersion);
        }
    }

    private LedgerFlowDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private static string ExpectedSchemaVersion() =>
        CachedExpectedSchemaVersion.Value;

    private static string ResolveExpectedSchemaVersion()
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(
                "Server=(local);Database=LedgerFlowSchemaProbe;Integrated Security=true;TrustServerCertificate=true")
            .Options;

        using var context = new LedgerFlowDbContext(options);
        return context.Database.GetMigrations().LastOrDefault() ?? UnknownSchemaVersion;
    }

    private static SystemReadinessSnapshot NotReady(string expectedSchemaVersion) =>
        new(
            false,
            false,
            expectedSchemaVersion,
            UnknownSchemaVersion);
}
