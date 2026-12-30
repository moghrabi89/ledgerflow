using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Administration;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class InitialTenantBootstrapTests
{
    [Fact]
    public async Task EmptyDatabaseBootstrapsCompanyRoleAdminUserAndAllPermissionsIdempotently()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = ResolveTestConnectionString();
        var databaseName = $"LedgerFlowInitialTenant_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            await using (var migrateContext = CreateContext(connectionString))
            {
                await migrateContext.Database.MigrateAsync(cancellationToken);
            }

            var passwordHashService = new AspNetPasswordHashService();
            var adminSecret = string.Concat("Initial", "-Bootstrap-Admin-2026!");
            var request = new InitialTenantBootstrapRequest(
                CompanyCode: "HQ01",
                CompanyNameEn: "Headquarters Trading LLC",
                CompanyNameAr: "شركة المقر الرئيسي للتجارة",
                AdminUsername: "sysadmin",
                AdminDisplayName: "System Administrator",
                AdminPassword: adminSecret);

            var firstRun = await InitialTenantBootstrapper.EnsureBootstrappedAsync(
                connectionString,
                request,
                passwordHashService,
                cancellationToken);

            Assert.True(firstRun.DatabaseAvailable);
            Assert.True(firstRun.Created);
            Assert.NotNull(firstRun.CompanyId);
            Assert.NotNull(firstRun.AdminRoleId);
            Assert.NotNull(firstRun.AdminUserId);
            Assert.Equal(PermissionKeys.All.Count, firstRun.PermissionsInserted);
            Assert.Equal(PermissionKeys.All.Count, firstRun.RolePermissionsInserted);

            await using (var verification = CreateContext(connectionString))
            {
                var company = await verification.Companies.SingleAsync(cancellationToken);
                Assert.Equal("HQ01", company.Code);
                Assert.Equal("Headquarters Trading LLC", company.NameEn);
                Assert.Equal("شركة المقر الرئيسي للتجارة", company.NameAr);
                Assert.Equal("JOD", company.BaseCurrencyCode);
                Assert.Equal((byte)3, company.CurrencyScale);
                Assert.True(company.IsActive);

                var settings = await verification.CompanySettings.SingleAsync(cancellationToken);
                Assert.Equal(company.Id, settings.CompanyId);
                Assert.Equal((byte)1, settings.DefaultFiscalStartMonth);
                Assert.Equal((byte)1, settings.DefaultFiscalStartDay);
                Assert.Equal((short)5, settings.RetentionYears);

                var role = await verification.Roles.SingleAsync(cancellationToken);
                Assert.Equal(company.Id, role.CompanyId);
                Assert.Equal("Administrator", role.Name);
                Assert.True(role.IsSystemRole);

                var user = await verification.Users.SingleAsync(cancellationToken);
                Assert.Equal(company.Id, user.CompanyId);
                Assert.Equal("sysadmin", user.Username);
                Assert.Equal("System Administrator", user.DisplayName);
                Assert.True(user.IsActive);
                Assert.NotEqual(adminSecret, user.PasswordHash);

                Assert.Equal(
                    PasswordVerificationOutcome.Success,
                    passwordHashService.VerifyHashedPassword(user.PasswordHash, adminSecret));

                var identityHasher = new PasswordHasher<ApplicationUser>();
                var identityResult = identityHasher.VerifyHashedPassword(user, user.PasswordHash, adminSecret);
                Assert.True(
                    identityResult is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded);

                var userRole = await verification.UserRoles.SingleAsync(cancellationToken);
                Assert.Equal(user.Id, userRole.UserId);
                Assert.Equal(role.Id, userRole.RoleId);

                var assignedPermissions = await (
                        from assignment in verification.RolePermissionAssignments.AsNoTracking()
                        join permission in verification.PermissionDefinitions.AsNoTracking()
                            on assignment.PermissionId equals permission.Id
                        where assignment.RoleId == role.Id
                        select permission.PermissionKey)
                    .ToArrayAsync(cancellationToken);

                Assert.Equal(PermissionKeys.All.Count, assignedPermissions.Length);
                Assert.True(
                    PermissionKeys.All.ToHashSet(StringComparer.Ordinal).SetEquals(assignedPermissions));
            }

            // Re-running with different details must be a strict no-op and never overwrite existing tenant.
            var secondRequest = request with
            {
                CompanyCode = "OTHER",
                CompanyNameEn = "Should Not Overwrite",
                AdminUsername = "otheradmin"
            };
            var secondRun = await InitialTenantBootstrapper.EnsureBootstrappedAsync(
                connectionString,
                secondRequest,
                passwordHashService,
                cancellationToken);

            Assert.True(secondRun.DatabaseAvailable);
            Assert.False(secondRun.Created);
            Assert.Null(secondRun.CompanyId);
            Assert.Equal(0, secondRun.PermissionsInserted);
            Assert.Equal(0, secondRun.RolePermissionsInserted);

            await using (var afterSecond = CreateContext(connectionString))
            {
                var company = await afterSecond.Companies.SingleAsync(cancellationToken);
                Assert.Equal("HQ01", company.Code);
                var user = await afterSecond.Users.SingleAsync(cancellationToken);
                Assert.Equal("sysadmin", user.Username);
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

    private static string ResolveTestConnectionString()
    {
        var configured = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(configured)
            ? @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=True;"
            : configured;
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
