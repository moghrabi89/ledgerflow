using LedgerFlow.Application.Administration;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Tests;

public sealed class SecurityAdministrationServiceTests
{
    [Fact]
    public async Task CreateUserRequiresUsersManageBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new SecurityAdministrationService(store, new TestPasswordHashService());

        var result = await service.CreateUserAsync(
            Actor(),
            new CreateAdministrationUserCommand(
                "new.user",
                "New User",
                "Strong-Password-2026!"),
            TestContext.Current.CancellationToken);

        Assert.Equal(SecurityAdministrationOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.CreateUserCalls);
    }

    [Fact]
    public async Task CreateUserHashesPasswordBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new SecurityAdministrationService(store, new TestPasswordHashService());

        var result = await service.CreateUserAsync(
            Actor(PermissionKeys.UsersManage),
            new CreateAdministrationUserCommand(
                " new.user ",
                " New User ",
                "Strong-Password-2026!"),
            TestContext.Current.CancellationToken);

        Assert.Equal(SecurityAdministrationOperationStatus.Succeeded, result.Status);
        Assert.Equal(1, store.CreateUserCalls);
        Assert.Equal("new.user", store.LastUsername);
        Assert.Equal("New User", store.LastDisplayName);
        Assert.Equal("HASH::Strong-Password-2026!", store.LastPasswordHash);
        Assert.DoesNotContain("Strong-Password-2026!", result.User?.Username ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdministratorCannotDeactivateOrReassignOwnRoles()
    {
        var store = new RecordingStore();
        var service = new SecurityAdministrationService(store, new TestPasswordHashService());
        var actor = Actor(PermissionKeys.UsersManage, PermissionKeys.RolesManage);

        var deactivate = await service.SetUserStateAsync(
            actor,
            actor.UserId,
            new SetAdministrationUserStateCommand(
                false,
                "Self disable",
                RowVersion()),
            TestContext.Current.CancellationToken);

        var roles = await service.SetUserRolesAsync(
            actor,
            actor.UserId,
            new SetAdministrationUserRolesCommand(
                [15],
                "Self role change",
                RowVersion()),
            TestContext.Current.CancellationToken);

        Assert.Equal(SecurityAdministrationOperationStatus.SelfModificationBlocked, deactivate.Status);
        Assert.Equal(SecurityAdministrationOperationStatus.SelfModificationBlocked, roles.Status);
        Assert.Equal(0, store.SetUserStateCalls);
        Assert.Equal(0, store.ReplaceUserRolesCalls);
    }

    [Fact]
    public async Task UserRoleAssignmentRequiresBothHighRiskPermissions()
    {
        var store = new RecordingStore();
        var service = new SecurityAdministrationService(store, new TestPasswordHashService());

        var result = await service.SetUserRolesAsync(
            Actor(PermissionKeys.UsersManage),
            22,
            new SetAdministrationUserRolesCommand(
                [15],
                "Approved access change",
                RowVersion()),
            TestContext.Current.CancellationToken);

        Assert.Equal(SecurityAdministrationOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.ReplaceUserRolesCalls);
    }

    [Fact]
    public async Task UnknownPermissionKeyIsRejectedBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new SecurityAdministrationService(store, new TestPasswordHashService());

        var result = await service.SetRolePermissionsAsync(
            Actor(PermissionKeys.RolesManage),
            15,
            new SetAdministrationRolePermissionsCommand(
                ["Definitely.Not.A.Permission"],
                "Permission update",
                RowVersion()),
            TestContext.Current.CancellationToken);

        Assert.Equal(SecurityAdministrationOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.ValidationErrors,
            error => error.Contains("Unknown permission key", StringComparison.Ordinal));
        Assert.Equal(0, store.ReplaceRolePermissionsCalls);
    }

    [Fact]
    public void PermissionCatalogRequiresRolesManageAndIncludesAdministrationPermissions()
    {
        var service = new SecurityAdministrationService(
            new RecordingStore(),
            new TestPasswordHashService());

        Assert.Empty(SecurityAdministrationService.ListPermissionKeys(Actor()));

        var catalog = SecurityAdministrationService.ListPermissionKeys(Actor(PermissionKeys.RolesManage));
        Assert.Contains(PermissionKeys.UsersManage, catalog);
        Assert.Contains(PermissionKeys.RolesManage, catalog);
        Assert.Contains(PermissionKeys.CurrenciesView, catalog);
        Assert.Contains(PermissionKeys.CurrenciesManage, catalog);
        Assert.Contains(PermissionKeys.FxRevaluationView, catalog);
        Assert.Contains(PermissionKeys.FxRevaluationPost, catalog);
        Assert.Contains(PermissionKeys.FxRevaluationReverse, catalog);
        Assert.Contains(PermissionKeys.TaxDocumentsPost, catalog);
        Assert.Contains(PermissionKeys.TaxDocumentsReverse, catalog);
        Assert.Contains(PermissionKeys.TaxPeriodsManage, catalog);
        Assert.Contains(PermissionKeys.TaxActivationManage, catalog);
        Assert.Contains(PermissionKeys.TaxReportsView, catalog);
        Assert.Contains(PermissionKeys.PurchasingView, catalog);
        Assert.Contains(PermissionKeys.PurchasingProfilesManage, catalog);
        Assert.Contains(PermissionKeys.PurchasingRequisitionsManage, catalog);
        Assert.Contains(PermissionKeys.PurchasingRequisitionsApprove, catalog);
        Assert.Contains(PermissionKeys.PurchasingOrdersManage, catalog);
        Assert.Contains(PermissionKeys.PurchasingOrdersApprove, catalog);
        Assert.Contains(PermissionKeys.PurchasingReceiptsRecord, catalog);
        Assert.Contains(PermissionKeys.SupplierDocumentsManage, catalog);
        Assert.Contains(PermissionKeys.SupplierDocumentsPost, catalog);
        Assert.Contains(PermissionKeys.SupplierDocumentsReverse, catalog);
        Assert.Contains(PermissionKeys.SupplierSettlementsManage, catalog);
        Assert.Contains(PermissionKeys.PayablesReportsView, catalog);
    }

    private static SecurityAdministrationActor Actor(params string[] permissions) =>
        new(
            1,
            10,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("e0beaff3-36ea-447b-a13c-b0e8ee982729"),
            new DateTime(2026, 12, 7, 11, 0, 0, DateTimeKind.Utc));

    private static byte[] RowVersion() => BitConverter.GetBytes(1L);

    private sealed class TestPasswordHashService : IPasswordHashService
    {
        public string DummyHash => "DUMMY";

        public string HashPassword(string password) => $"HASH::{password}";

        public PasswordVerificationOutcome VerifyHashedPassword(
            string hashedPassword,
            string providedPassword) =>
            string.Equals(hashedPassword, HashPassword(providedPassword), StringComparison.Ordinal)
                ? PasswordVerificationOutcome.Success
                : PasswordVerificationOutcome.Failed;
    }

    private sealed class RecordingStore : ISecurityAdministrationStore
    {
        public int CreateUserCalls { get; private set; }
        public int SetUserStateCalls { get; private set; }
        public int ReplaceUserRolesCalls { get; private set; }
        public int ReplaceRolePermissionsCalls { get; private set; }

        public string? LastUsername { get; private set; }
        public string? LastDisplayName { get; private set; }
        public string? LastPasswordHash { get; private set; }

        public Task<IReadOnlyList<AdministrationUserSnapshot>> ListUsersAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AdministrationUserSnapshot>>([]);

        public Task<IReadOnlyList<AdministrationRoleSnapshot>> ListRolesAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AdministrationRoleSnapshot>>([]);

        public Task<SecurityAdministrationUserStoreResult> CreateUserAsync(
            SecurityAdministrationActor actor,
            string username,
            string displayName,
            string passwordHash,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreateUserCalls++;
            LastUsername = username;
            LastDisplayName = displayName;
            LastPasswordHash = passwordHash;

            return Task.FromResult(new SecurityAdministrationUserStoreResult(
                SecurityAdministrationStoreStatus.Succeeded,
                User(20, username, displayName)));
        }

        public Task<SecurityAdministrationUserStoreResult> SetUserStateAsync(
            SecurityAdministrationActor actor,
            long userId,
            bool isActive,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetUserStateCalls++;
            return Task.FromResult(new SecurityAdministrationUserStoreResult(
                SecurityAdministrationStoreStatus.Succeeded,
                User(userId, "user", "User") with { IsActive = isActive }));
        }

        public Task<SecurityAdministrationUserStoreResult> ResetUserPasswordAsync(
            SecurityAdministrationActor actor,
            long userId,
            string passwordHash,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SecurityAdministrationUserStoreResult(
                SecurityAdministrationStoreStatus.Succeeded,
                User(userId, "user", "User")));

        public Task<SecurityAdministrationUserStoreResult> ReplaceUserRolesAsync(
            SecurityAdministrationActor actor,
            long userId,
            IReadOnlyList<long> roleIds,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReplaceUserRolesCalls++;
            return Task.FromResult(new SecurityAdministrationUserStoreResult(
                SecurityAdministrationStoreStatus.Succeeded,
                User(userId, "user", "User") with { RoleIds = roleIds }));
        }

        public Task<SecurityAdministrationRoleStoreResult> CreateRoleAsync(
            SecurityAdministrationActor actor,
            string name,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SecurityAdministrationRoleStoreResult(
                SecurityAdministrationStoreStatus.Succeeded,
                Role(15, name)));

        public Task<SecurityAdministrationRoleStoreResult> ReplaceRolePermissionsAsync(
            SecurityAdministrationActor actor,
            long roleId,
            IReadOnlyList<string> permissionKeys,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReplaceRolePermissionsCalls++;
            return Task.FromResult(new SecurityAdministrationRoleStoreResult(
                SecurityAdministrationStoreStatus.Succeeded,
                Role(roleId, "Role") with { Permissions = permissionKeys }));
        }

        private static AdministrationUserSnapshot User(
            long id,
            string username,
            string displayName) =>
            new(
                id,
                1,
                username,
                displayName,
                true,
                null,
                [],
                RowVersion());

        private static AdministrationRoleSnapshot Role(long id, string name) =>
            new(
                id,
                1,
                name,
                false,
                [],
                RowVersion());
    }
}
