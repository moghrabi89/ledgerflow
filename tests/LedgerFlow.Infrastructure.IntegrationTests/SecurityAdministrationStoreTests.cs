using LedgerFlow.Application.Administration;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Administration;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class SecurityAdministrationStoreTests
{
    [Fact]
    public async Task AdministrationMutationsAreCompanyScopedConcurrentAndAtomicallyAudited()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSecurityAdministration_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        const string resetSecret = "Hash-That-Must-Never-Appear-In-Audit";

        try
        {
            long companyId;
            long actorUserId;
            long foreignRoleId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "DEMO",
                    NameEn = "Demo Company",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var foreignCompany = new Company
                {
                    Code = "OTHER",
                    NameEn = "Other Company",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };

                context.Companies.AddRange(company, foreignCompany);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var actor = new ApplicationUser
                {
                    CompanyId = company.Id,
                    Username = "security-admin",
                    DisplayName = "Security Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var foreignRole = new SecurityRole
                {
                    CompanyId = foreignCompany.Id,
                    Name = "Foreign Role",
                    IsSystemRole = false,
                    CreatedAtUtc = DateTime.UtcNow
                };

                context.Users.Add(actor);
                context.Roles.Add(foreignRole);
                await context.SaveChangesAsync(cancellationToken);

                actorUserId = actor.Id;
                foreignRoleId = foreignRole.Id;
            }

            var store = new EfSecurityAdministrationStore(connectionString);
            var actorContext = new SecurityAdministrationActor(
                companyId,
                actorUserId,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.UsersManage,
                    PermissionKeys.RolesManage,
                    PermissionKeys.ReportsView
                },
                Guid.Parse("3b907f7d-4c58-4fd4-b8f0-41bf644d1dd2"),
                new DateTime(2026, 12, 7, 11, 30, 0, DateTimeKind.Utc));

            var createdUserResult = await store.CreateUserAsync(
                actorContext,
                "ops.user",
                "Operations User",
                "initial-hash",
                cancellationToken);
            var createdUser = Assert.IsType<AdministrationUserSnapshot>(createdUserResult.User);
            Assert.Equal(SecurityAdministrationStoreStatus.Succeeded, createdUserResult.Status);
            Assert.Equal(8, createdUser.RowVersion.Length);
            Assert.Empty(createdUser.RoleIds);

            var createdRoleResult = await store.CreateRoleAsync(
                actorContext with
                {
                    CorrelationId = Guid.Parse("3a258281-54de-41e4-8e3f-5acfeee94504")
                },
                "Operations",
                cancellationToken);
            var createdRole = Assert.IsType<AdministrationRoleSnapshot>(createdRoleResult.Role);
            Assert.Equal(SecurityAdministrationStoreStatus.Succeeded, createdRoleResult.Status);

            var permissionsResult = await store.ReplaceRolePermissionsAsync(
                actorContext with
                {
                    CorrelationId = Guid.Parse("652a8244-71b7-4949-a459-a7a2ca3e39d5")
                },
                createdRole.Id,
                [PermissionKeys.UsersManage, PermissionKeys.ReportsView],
                "Grant operational permissions",
                createdRole.RowVersion,
                cancellationToken);
            var permissionRole = Assert.IsType<AdministrationRoleSnapshot>(permissionsResult.Role);
            Assert.Equal(SecurityAdministrationStoreStatus.Succeeded, permissionsResult.Status);
            Assert.Contains(PermissionKeys.UsersManage, permissionRole.Permissions);
            Assert.Contains(PermissionKeys.ReportsView, permissionRole.Permissions);

            var rolesResult = await store.ReplaceUserRolesAsync(
                actorContext with
                {
                    CorrelationId = Guid.Parse("6e3432de-b2fe-4242-bb26-bab13ca4c23c")
                },
                createdUser.Id,
                [permissionRole.Id],
                "Assign operations role",
                createdUser.RowVersion,
                cancellationToken);
            var userWithRole = Assert.IsType<AdministrationUserSnapshot>(rolesResult.User);
            Assert.Equal(SecurityAdministrationStoreStatus.Succeeded, rolesResult.Status);
            Assert.Equal(new[] { permissionRole.Id }, userWithRole.RoleIds);

            var staleResult = await store.ReplaceUserRolesAsync(
                actorContext with
                {
                    CorrelationId = Guid.Parse("9a8ec7b3-f834-4c29-845b-bb4fb57f0ee5")
                },
                createdUser.Id,
                [],
                "Stale role change",
                createdUser.RowVersion,
                cancellationToken);
            Assert.Equal(SecurityAdministrationStoreStatus.ConcurrencyConflict, staleResult.Status);

            var foreignReferenceResult = await store.ReplaceUserRolesAsync(
                actorContext with
                {
                    CorrelationId = Guid.Parse("06246d08-3ce7-4d15-a217-83e1145d8cf9")
                },
                createdUser.Id,
                [foreignRoleId],
                "Cross-company role attempt",
                userWithRole.RowVersion,
                cancellationToken);
            Assert.Equal(SecurityAdministrationStoreStatus.InvalidReference, foreignReferenceResult.Status);

            var resetResult = await store.ResetUserPasswordAsync(
                actorContext with
                {
                    CorrelationId = Guid.Parse("74e1ea6f-b986-4ca8-828a-b06a14c40b0f")
                },
                createdUser.Id,
                resetSecret,
                "Helpdesk verified reset",
                userWithRole.RowVersion,
                cancellationToken);
            var resetUser = Assert.IsType<AdministrationUserSnapshot>(resetResult.User);
            Assert.Equal(SecurityAdministrationStoreStatus.Succeeded, resetResult.Status);

            var deactivateResult = await store.SetUserStateAsync(
                actorContext with
                {
                    CorrelationId = Guid.Parse("f72415d4-cf3c-4f06-a081-7e36e2080a1c")
                },
                createdUser.Id,
                false,
                "User left the team",
                resetUser.RowVersion,
                cancellationToken);
            var inactiveUser = Assert.IsType<AdministrationUserSnapshot>(deactivateResult.User);
            Assert.Equal(SecurityAdministrationStoreStatus.Succeeded, deactivateResult.Status);
            Assert.False(inactiveUser.IsActive);

            var actorSnapshot = (await store.ListUsersAsync(companyId, cancellationToken))
                .Single(user => user.Id == actorUserId);
            var selfDeactivate = await store.SetUserStateAsync(
                actorContext,
                actorUserId,
                false,
                "Unsafe self-disable",
                actorSnapshot.RowVersion,
                cancellationToken);
            Assert.Equal(SecurityAdministrationStoreStatus.SelfModificationBlocked, selfDeactivate.Status);

            await using var verification = CreateContext(connectionString);
            var persistedUser = await verification.Users
                .AsNoTracking()
                .SingleAsync(user => user.Id == createdUser.Id, cancellationToken);
            Assert.Equal(resetSecret, persistedUser.PasswordHash);
            Assert.False(persistedUser.IsActive);
            Assert.Equal(0, persistedUser.FailedAccessCount);
            Assert.Null(persistedUser.LockoutEndUtc);

            var assignments = await verification.UserRoles
                .AsNoTracking()
                .Where(assignment => assignment.UserId == createdUser.Id)
                .ToArrayAsync(cancellationToken);
            Assert.Single(assignments);
            Assert.Equal(permissionRole.Id, assignments[0].RoleId);

            var permissionDefinitions = await verification.PermissionDefinitions
                .AsNoTracking()
                .Select(permission => permission.PermissionKey)
                .ToArrayAsync(cancellationToken);
            Assert.Contains(PermissionKeys.UsersManage, permissionDefinitions);
            Assert.Contains(PermissionKeys.ReportsView, permissionDefinitions);

            var persistedRolePermissions = await (
                    from assignment in verification.RolePermissionAssignments.AsNoTracking()
                    join permission in verification.PermissionDefinitions.AsNoTracking()
                        on assignment.PermissionId equals permission.Id
                    where assignment.RoleId == permissionRole.Id
                    select permission.PermissionKey)
                .OrderBy(permission => permission)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(
                new[] { PermissionKeys.ReportsView, PermissionKeys.UsersManage }
                    .OrderBy(permission => permission)
                    .ToArray(),
                persistedRolePermissions);

            var auditEvents = await verification.AuditEvents
                .AsNoTracking()
                .Where(audit => audit.CompanyId == companyId)
                .OrderBy(audit => audit.Id)
                .ToArrayAsync(cancellationToken);

            Assert.Contains(auditEvents, audit => audit.EventType == "USER_CREATED");
            Assert.Contains(auditEvents, audit => audit.EventType == "ROLE_CREATED");
            Assert.Contains(auditEvents, audit => audit.EventType == "ROLE_PERMISSIONS_CHANGED");
            Assert.Contains(auditEvents, audit => audit.EventType == "USER_ROLES_CHANGED");
            Assert.Contains(auditEvents, audit => audit.EventType == "USER_PASSWORD_RESET");
            Assert.Contains(auditEvents, audit => audit.EventType == "USER_DEACTIVATED");
            Assert.Single(auditEvents, audit => audit.EventType == "USER_ROLES_CHANGED");

            foreach (var audit in auditEvents)
            {
                Assert.DoesNotContain(resetSecret, audit.BeforeJson ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain(resetSecret, audit.AfterJson ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain("PasswordHash", audit.BeforeJson ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("PasswordHash", audit.AfterJson ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }

            var primaryRoles = await store.ListRolesAsync(companyId, cancellationToken);
            Assert.DoesNotContain(primaryRoles, role => role.Id == foreignRoleId);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ResetUserPasswordRejectsPrivilegeEscalationAgainstSystemRoleOrHigherPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSecurityResetEsc_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long helpdeskUserId;
            long adminUserId;
            long accountantUserId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "PRIV",
                    NameEn = "Privilege Guard Company",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var helpdesk = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "helpdesk",
                    DisplayName = "Helpdesk",
                    PasswordHash = "initial-helpdesk-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var admin = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "sys.admin",
                    DisplayName = "System Administrator",
                    PasswordHash = "initial-admin-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var accountant = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "chief.accountant",
                    DisplayName = "Chief Accountant",
                    PasswordHash = "initial-accountant-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.AddRange(helpdesk, admin, accountant);

                var adminRole = new SecurityRole
                {
                    CompanyId = companyId,
                    Name = "Administrator",
                    IsSystemRole = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var postingRole = new SecurityRole
                {
                    CompanyId = companyId,
                    Name = "Chief Accountant",
                    IsSystemRole = false,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Roles.AddRange(adminRole, postingRole);
                await context.SaveChangesAsync(cancellationToken);

                var usersManagePerm = await context.PermissionDefinitions
                    .SingleOrDefaultAsync(p => p.PermissionKey == PermissionKeys.UsersManage, cancellationToken);
                if (usersManagePerm is null)
                {
                    usersManagePerm = new PermissionDefinition
                    {
                        PermissionKey = PermissionKeys.UsersManage,
                        Description = "Manage users"
                    };
                    context.PermissionDefinitions.Add(usersManagePerm);
                }

                var journalPostPerm = await context.PermissionDefinitions
                    .SingleOrDefaultAsync(p => p.PermissionKey == PermissionKeys.JournalPost, cancellationToken);
                if (journalPostPerm is null)
                {
                    journalPostPerm = new PermissionDefinition
                    {
                        PermissionKey = PermissionKeys.JournalPost,
                        Description = "Post journals"
                    };
                    context.PermissionDefinitions.Add(journalPostPerm);
                }

                await context.SaveChangesAsync(cancellationToken);

                context.UserRoles.AddRange(
                    new UserRole { UserId = admin.Id, RoleId = adminRole.Id },
                    new UserRole { UserId = accountant.Id, RoleId = postingRole.Id });
                context.RolePermissionAssignments.AddRange(
                    new RolePermissionAssignment { RoleId = adminRole.Id, PermissionId = usersManagePerm.Id },
                    new RolePermissionAssignment { RoleId = postingRole.Id, PermissionId = journalPostPerm.Id });
                await context.SaveChangesAsync(cancellationToken);

                helpdeskUserId = helpdesk.Id;
                adminUserId = admin.Id;
                accountantUserId = accountant.Id;
            }

            var store = new EfSecurityAdministrationStore(connectionString);
            var users = await store.ListUsersAsync(companyId, cancellationToken);
            var adminSnapshot = users.Single(u => u.Id == adminUserId);
            var accountantSnapshot = users.Single(u => u.Id == accountantUserId);

            // 1. User with ONLY Users.Manage CANNOT reset an Administrator's password.
            var usersManageOnlyActor = new SecurityAdministrationActor(
                companyId,
                helpdeskUserId,
                new HashSet<string>(StringComparer.Ordinal) { PermissionKeys.UsersManage },
                Guid.NewGuid(),
                DateTime.UtcNow);

            var blockedAdminReset = await store.ResetUserPasswordAsync(
                usersManageOnlyActor,
                adminUserId,
                "compromised-hash",
                "Attempted privilege escalation",
                adminSnapshot.RowVersion,
                cancellationToken);
            Assert.Equal(SecurityAdministrationStoreStatus.Forbidden, blockedAdminReset.Status);

            // 2. User with Users.Manage + Roles.Manage CANNOT reset a user who holds a permission the actor lacks.
            var rolesManageWithoutPostingActor = new SecurityAdministrationActor(
                companyId,
                helpdeskUserId,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.UsersManage,
                    PermissionKeys.RolesManage
                },
                Guid.NewGuid(),
                DateTime.UtcNow);

            var blockedHigherPermReset = await store.ResetUserPasswordAsync(
                rolesManageWithoutPostingActor,
                accountantUserId,
                "compromised-hash-2",
                "Target holds JournalPost",
                accountantSnapshot.RowVersion,
                cancellationToken);
            Assert.Equal(SecurityAdministrationStoreStatus.Forbidden, blockedHigherPermReset.Status);

            // 3. User with Users.Manage + Roles.Manage + superset of target permissions CAN reset Administrator's password.
            var fullAdminReset = await store.ResetUserPasswordAsync(
                rolesManageWithoutPostingActor,
                adminUserId,
                "authorized-admin-reset-hash",
                "Authorized password reset",
                adminSnapshot.RowVersion,
                cancellationToken);
            Assert.Equal(SecurityAdministrationStoreStatus.Succeeded, fullAdminReset.Status);

            await using var verification = CreateContext(connectionString);
            var persistedAdmin = await verification.Users.AsNoTracking().SingleAsync(u => u.Id == adminUserId, cancellationToken);
            var persistedAccountant = await verification.Users.AsNoTracking().SingleAsync(u => u.Id == accountantUserId, cancellationToken);
            Assert.Equal("authorized-admin-reset-hash", persistedAdmin.PasswordHash);
            Assert.Equal("initial-accountant-hash", persistedAccountant.PasswordHash);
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
