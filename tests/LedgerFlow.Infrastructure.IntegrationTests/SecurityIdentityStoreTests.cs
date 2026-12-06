using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class SecurityIdentityStoreTests
{
    [Fact]
    public async Task IdentityStoreEnforcesCompanyScopedPermissionsLockoutAndSecurityAudit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSecurity_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);
            }

            var ids = await SeedIdentityGraphAsync(connectionString, cancellationToken);
            var store = new EfSecurityIdentityStore(connectionString);

            var user = await store.FindByUsernameAsync("security.user", cancellationToken);
            Assert.NotNull(user);
            Assert.Equal(ids.UserId, user.Id);
            Assert.Equal(ids.PrimaryCompanyId, user.CompanyId);
            Assert.Single(user.Permissions);
            Assert.Equal("Reports.View", user.Permissions[0]);
            Assert.DoesNotContain("Users.Manage", user.Permissions);

            for (var attempt = 1; attempt <= 5; attempt++)
            {
                var state = await store.RecordFailedLoginAsync(
                    ids.UserId,
                    5,
                    TimeSpan.FromMinutes(15),
                    DateTime.UtcNow,
                    cancellationToken);

                Assert.Equal(attempt, state.FailedAccessCount);
                Assert.Equal(attempt == 5, state.BecameLocked);
            }

            var locked = await store.FindByIdAsync(ids.UserId, cancellationToken);
            Assert.NotNull(locked);
            Assert.NotNull(locked.LockoutEndUtc);
            Assert.True(locked.LockoutEndUtc.Value > DateTime.UtcNow);

            await store.RecordSuccessfulLoginAsync(ids.UserId, DateTime.UtcNow, cancellationToken);
            await store.UpdatePasswordHashAsync(ids.UserId, "replacement-hash", cancellationToken);
            await store.WriteSecurityAuditAsync(
                new SecurityAuditEntry(
                    ids.PrimaryCompanyId,
                    ids.UserId,
                    "LOGIN_SUCCESS",
                    "User",
                    ids.UserId,
                    DateTime.UtcNow,
                    "CI-RUNNER",
                    Guid.NewGuid(),
                    null),
                cancellationToken);

            var reset = await store.FindByIdAsync(ids.UserId, cancellationToken);
            Assert.NotNull(reset);
            Assert.Equal(0, reset.FailedAccessCount);
            Assert.Null(reset.LockoutEndUtc);
            Assert.Equal("replacement-hash", reset.PasswordHash);

            await using (var context = CreateContext(connectionString))
            {
                var audit = await context.AuditEvents
                    .AsNoTracking()
                    .SingleAsync(entry => entry.EventType == "LOGIN_SUCCESS", cancellationToken);
                Assert.Equal(ids.UserId, audit.UserId);
                Assert.Equal("CI-RUNNER", audit.ClientMachine);
                Assert.Null(audit.BeforeJson);
                Assert.Null(audit.AfterJson);
            }

            await AddAmbiguousUsernameAsync(connectionString, ids.SecondaryCompanyId, cancellationToken);
            var ambiguous = await store.FindByUsernameAsync("security.user", cancellationToken);
            Assert.Null(ambiguous);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<SeededIdentityIds> SeedIdentityGraphAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);

        var primaryCompany = new Company
        {
            Code = "SEC01",
            NameEn = "Security Primary",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var secondaryCompany = new Company
        {
            Code = "SEC02",
            NameEn = "Security Secondary",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Companies.AddRange(primaryCompany, secondaryCompany);
        await context.SaveChangesAsync(cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = primaryCompany.Id,
            Username = "security.user",
            DisplayName = "Security User",
            PasswordHash = "initial-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var primaryRole = new SecurityRole
        {
            CompanyId = primaryCompany.Id,
            Name = "Reporter",
            IsSystemRole = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var foreignRole = new SecurityRole
        {
            CompanyId = secondaryCompany.Id,
            Name = "Foreign Admin",
            IsSystemRole = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var reportPermission = new PermissionDefinition
        {
            PermissionKey = "Reports.View",
            Description = "View reports"
        };
        var foreignPermission = new PermissionDefinition
        {
            PermissionKey = "Users.Manage",
            Description = "Manage users"
        };

        context.Users.Add(user);
        context.Roles.AddRange(primaryRole, foreignRole);
        context.PermissionDefinitions.AddRange(reportPermission, foreignPermission);
        await context.SaveChangesAsync(cancellationToken);

        context.UserRoles.AddRange(
            new UserRole { UserId = user.Id, RoleId = primaryRole.Id },
            new UserRole { UserId = user.Id, RoleId = foreignRole.Id });
        context.RolePermissionAssignments.AddRange(
            new RolePermissionAssignment { RoleId = primaryRole.Id, PermissionId = reportPermission.Id },
            new RolePermissionAssignment { RoleId = foreignRole.Id, PermissionId = foreignPermission.Id });
        await context.SaveChangesAsync(cancellationToken);

        return new SeededIdentityIds(user.Id, primaryCompany.Id, secondaryCompany.Id);
    }

    private static async Task AddAmbiguousUsernameAsync(
        string connectionString,
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        context.Users.Add(new ApplicationUser
        {
            CompanyId = companyId,
            Username = "security.user",
            DisplayName = "Ambiguous User",
            PasswordHash = "another-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    private static string RequiredTestConnectionString() =>
        Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION")
        ?? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for SQL integration tests.");

    private static string WithDatabase(string masterConnectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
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

    private sealed record SeededIdentityIds(
        long UserId,
        long PrimaryCompanyId,
        long SecondaryCompanyId);
}
