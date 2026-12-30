using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Administration;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class SecurityPermissionBootstrapTests
{
    [Fact]
    public async Task UpgradedDatabaseAdministratorSystemRoleReceivesAllPermissionsIdempotently()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPermissionBootstrap_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long administratorRoleId;
            long customRoleId;
            long nonAdminSystemRoleId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "UPG",
                    NameEn = "Upgraded Company",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var secondaryCompany = new Company
                {
                    Code = "UPG2",
                    NameEn = "Secondary Company",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.AddRange(company, secondaryCompany);
                await context.SaveChangesAsync(cancellationToken);

                var administratorRole = new SecurityRole
                {
                    CompanyId = company.Id,
                    Name = "Administrator",
                    IsSystemRole = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var customRole = new SecurityRole
                {
                    CompanyId = secondaryCompany.Id,
                    Name = "Administrator",
                    IsSystemRole = false,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var auditorSystemRole = new SecurityRole
                {
                    CompanyId = company.Id,
                    Name = "ReadOnlyAuditor",
                    IsSystemRole = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Roles.AddRange(administratorRole, customRole, auditorSystemRole);
                await context.SaveChangesAsync(cancellationToken);

                administratorRoleId = administratorRole.Id;
                customRoleId = customRole.Id;
                nonAdminSystemRoleId = auditorSystemRole.Id;

                var legacyPermission = new PermissionDefinition
                {
                    PermissionKey = PermissionKeys.SettingsManage,
                    Description = PermissionKeys.SettingsManage
                };
                context.PermissionDefinitions.Add(legacyPermission);
                await context.SaveChangesAsync(cancellationToken);

                context.RolePermissionAssignments.Add(new RolePermissionAssignment
                {
                    RoleId = administratorRoleId,
                    PermissionId = legacyPermission.Id
                });
                await context.SaveChangesAsync(cancellationToken);
            }

            await using (var context = CreateContext(connectionString))
            {
                var firstRun = await SecurityPermissionBootstrapper.EnsureSeededAsync(
                    context,
                    cancellationToken);

                Assert.True(firstRun.DatabaseAvailable);
                Assert.Equal(PermissionKeys.All.Count - 1, firstRun.PermissionsInserted);
                Assert.Equal(PermissionKeys.All.Count - 1, firstRun.RolePermissionsInserted);

                var seededKeys = await context.PermissionDefinitions
                    .AsNoTracking()
                    .Select(permission => permission.PermissionKey)
                    .ToArrayAsync(cancellationToken);

                Assert.Equal(PermissionKeys.All.Count, seededKeys.Length);
                Assert.True(seededKeys.Length >= 130);
                Assert.Contains(PermissionKeys.BudgetingView, seededKeys);
                Assert.Contains(PermissionKeys.PayrollRunsPost, seededKeys);
                Assert.Contains(PermissionKeys.ComplianceAttest, seededKeys);
                Assert.Contains(PermissionKeys.AnalyticsExport, seededKeys);
                Assert.Contains(PermissionKeys.OperationsDiagnosticsExport, seededKeys);

                var adminAssignedKeys = await (
                        from assignment in context.RolePermissionAssignments.AsNoTracking()
                        join permission in context.PermissionDefinitions.AsNoTracking()
                            on assignment.PermissionId equals permission.Id
                        where assignment.RoleId == administratorRoleId
                        select permission.PermissionKey)
                    .ToArrayAsync(cancellationToken);

                Assert.Equal(PermissionKeys.All.Count, adminAssignedKeys.Length);
                Assert.True(
                    PermissionKeys.All.ToHashSet(StringComparer.Ordinal).SetEquals(adminAssignedKeys));

                var customRoleCount = await context.RolePermissionAssignments
                    .AsNoTracking()
                    .CountAsync(assignment => assignment.RoleId == customRoleId, cancellationToken);
                var nonAdminSystemRoleCount = await context.RolePermissionAssignments
                    .AsNoTracking()
                    .CountAsync(assignment => assignment.RoleId == nonAdminSystemRoleId, cancellationToken);

                Assert.Equal(0, customRoleCount);
                Assert.Equal(0, nonAdminSystemRoleCount);

                var secondRun = await SecurityPermissionBootstrapper.EnsureSeededAsync(
                    context,
                    cancellationToken);

                Assert.True(secondRun.DatabaseAvailable);
                Assert.Equal(0, secondRun.PermissionsInserted);
                Assert.Equal(0, secondRun.RolePermissionsInserted);
            }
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
