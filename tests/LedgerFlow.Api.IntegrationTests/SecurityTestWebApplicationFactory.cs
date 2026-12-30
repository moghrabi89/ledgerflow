using System.Globalization;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Administration;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public class SecurityTestWebApplicationFactory : WebApplicationFactory<Program>
{
    public SecurityTestWebApplicationFactory()
    {
        var passwordHasher = new AspNetPasswordHashService();
        Store = new TestSecurityIdentityStore(passwordHasher);
        AdministrationStore = new TestSecurityAdministrationStore();
    }

    public TestSecurityIdentityStore Store { get; }

    public TestSecurityAdministrationStore AdministrationStore { get; }

    public int? LoginRateLimitPermitLimit { get; init; }

    public int? LoginRateLimitWindowSeconds { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (LoginRateLimitPermitLimit is { } permitLimit)
        {
            builder.UseSetting(
                "Security:LoginRateLimitPermitLimit",
                permitLimit.ToString(CultureInfo.InvariantCulture));
        }

        if (LoginRateLimitWindowSeconds is { } windowSeconds)
        {
            builder.UseSetting(
                "Security:LoginRateLimitWindowSeconds",
                windowSeconds.ToString(CultureInfo.InvariantCulture));
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IUserIdentityStore>();
            services.AddSingleton<IUserIdentityStore>(Store);
            services.RemoveAll<ISecurityAdministrationStore>();
            services.AddSingleton<ISecurityAdministrationStore>(AdministrationStore);
            services.RemoveAll<ISystemReadinessProbe>();
            services.AddSingleton<ISystemReadinessProbe>(new TestSystemReadinessProbe());
        });
    }
}

public sealed class TestSecurityIdentityStore : IUserIdentityStore
{
    private readonly object _gate = new();
    private readonly Dictionary<long, SecurityUser> _users;
    private readonly List<SecurityAuditEntry> _auditEntries = [];

    public TestSecurityIdentityStore(IPasswordHashService passwordHasher)
    {
        var activeHash = passwordHasher.HashPassword("Correct-Horse-2026!");
        var secondaryHash = passwordHasher.HashPassword("Secondary-2026!");

        _users = new Dictionary<long, SecurityUser>
        {
            [1] = User(1, 1, "accountant1", "Accountant 1", activeHash, true, null, PermissionKeys.JournalView, PermissionKeys.JournalCreate, PermissionKeys.JournalEditDraft, PermissionKeys.JournalPost, PermissionKeys.ReceiptCreate, PermissionKeys.ReceiptPost, PermissionKeys.ReceiptPrint, PermissionKeys.PaymentCreate, PermissionKeys.PaymentPost, PermissionKeys.PaymentPrint, PermissionKeys.ReportsView, PermissionKeys.ReportsPrint, PermissionKeys.ReportsExport, PermissionKeys.SettingsManage, PermissionKeys.OperationsView, PermissionKeys.CurrenciesView, PermissionKeys.CurrenciesManage, PermissionKeys.FxRevaluationView, PermissionKeys.FxRevaluationPost, PermissionKeys.FxRevaluationReverse, PermissionKeys.AccountsView, PermissionKeys.AccountsCreate, PermissionKeys.AccountsEdit, PermissionKeys.PartiesView, PermissionKeys.PartiesCreate, PermissionKeys.PartiesEdit, PermissionKeys.PartiesDeactivate, PermissionKeys.DimensionsView, PermissionKeys.DimensionsManage, PermissionKeys.PeriodsLock, PermissionKeys.PeriodsReopen, PermissionKeys.WorkflowView, PermissionKeys.WorkflowSubmit),
            [2] = User(2, 1, "disabled1", "Disabled User", secondaryHash, false, null, "Reports.View"),
            [3] = User(3, 1, "locked1", "Locked User", secondaryHash, true, DateTime.UtcNow.AddMinutes(30), "Reports.View"),
            [4] = User(4, 1, "lockme", "Lock Me", secondaryHash, true, null, "Reports.View"),
            [5] = User(5, 1, "limited1", "Limited User", secondaryHash, true, null, PermissionKeys.JournalView, PermissionKeys.AccountsView, PermissionKeys.PartiesView, PermissionKeys.DimensionsView),
            [6] = User(6, 1, "shared", "Shared One", secondaryHash, true, null, "Reports.View"),
            [7] = User(7, 2, "shared", "Shared Two", secondaryHash, true, null, "Reports.View"),
            [8] = User(8, 1, "receipt-drafter", "Receipt Drafter", secondaryHash, true, null, PermissionKeys.ReceiptCreate),
            [9] = User(9, 1, "report-printer", "Report Printer", secondaryHash, true, null, PermissionKeys.ReportsPrint),
            [10] = User(10, 1, "report-exporter", "Report Exporter", secondaryHash, true, null, PermissionKeys.ReportsExport),
            [11] = User(11, 1, "security-admin", "Security Admin", passwordHasher.HashPassword("Admin-Security-2026!"), true, null, PermissionKeys.UsersManage, PermissionKeys.RolesManage, PermissionKeys.WorkflowView, PermissionKeys.WorkflowManagePolicies, PermissionKeys.WorkflowDelegate),
            [12] = User(12, 1, "users-admin", "Users Admin", passwordHasher.HashPassword("Users-Security-2026!"), true, null, PermissionKeys.UsersManage),
            [13] = User(13, 1, "auditor1", "Auditor 1", passwordHasher.HashPassword("Audit-Security-2026!"), true, null, PermissionKeys.AuditView),
            [14] = User(14, 2, "period-admin2", "Period Admin 2", passwordHasher.HashPassword("Company2-Period-2026!"), true, null, PermissionKeys.SettingsManage, PermissionKeys.PeriodsLock, PermissionKeys.PeriodsReopen, PermissionKeys.AuditView),
            [15] = User(15, 1, "workflow-checker", "Workflow Checker", passwordHasher.HashPassword("Checker-Workflow-2026!"), true, null, PermissionKeys.WorkflowView, PermissionKeys.WorkflowDecide, PermissionKeys.WorkflowApproveSupervisor),
            [16] = User(16, 1, "workflow-manager", "Workflow Manager", passwordHasher.HashPassword("Manager-Workflow-2026!"), true, null, PermissionKeys.WorkflowView, PermissionKeys.WorkflowDecide, PermissionKeys.WorkflowApproveSupervisor, PermissionKeys.WorkflowApproveManager),
            [17] = User(17, 1, "workflow-override", "Workflow Override", passwordHasher.HashPassword("Override-Workflow-2026!"), true, null, PermissionKeys.WorkflowView, PermissionKeys.WorkflowOverride),
            [18] = User(18, 1, "privacy-admin", "Privacy Admin", passwordHasher.HashPassword("Privacy-Admin-2026!"), true, null, PermissionKeys.PrivacyRequestsView, PermissionKeys.PrivacyRequestsManage, PermissionKeys.PrivacyGovernanceView, PermissionKeys.PrivacyGovernanceManage, PermissionKeys.DocumentsView, PermissionKeys.DocumentsDownload, PermissionKeys.DocumentsManage, PermissionKeys.DocumentsDelete, PermissionKeys.DocumentsRestricted),
            [19] = User(19, 1, "tax-admin", "Tax Administrator", passwordHasher.HashPassword("Tax-Admin-2026!"), true, null, PermissionKeys.TaxDocumentsPost, PermissionKeys.TaxDocumentsReverse, PermissionKeys.TaxPeriodsManage, PermissionKeys.TaxActivationManage, PermissionKeys.TaxReportsView),
            [20] = User(20, 1, "purchasing-admin", "Purchasing Administrator", passwordHasher.HashPassword("Purchasing-Admin-2026!"), true, null, PermissionKeys.PurchasingView, PermissionKeys.PurchasingProfilesManage, PermissionKeys.PurchasingRequisitionsManage, PermissionKeys.PurchasingRequisitionsApprove, PermissionKeys.PurchasingOrdersManage, PermissionKeys.PurchasingOrdersApprove, PermissionKeys.PurchasingReceiptsRecord, PermissionKeys.SupplierDocumentsManage, PermissionKeys.SupplierDocumentsPost, PermissionKeys.SupplierDocumentsReverse, PermissionKeys.SupplierSettlementsManage, PermissionKeys.PayablesReportsView),
            [21] = User(21, 1, "purchasing-approver", "Purchasing Approver", passwordHasher.HashPassword("Purchasing-Approver-2026!"), true, null, PermissionKeys.PurchasingView, PermissionKeys.PurchasingRequisitionsApprove, PermissionKeys.PurchasingOrdersApprove)
        };
    }

    public IReadOnlyList<SecurityAuditEntry> AuditEntries
    {
        get
        {
            lock (_gate)
            {
                return _auditEntries.ToArray();
            }
        }
    }

    private static readonly Dictionary<string, long> CompanyIdsByCode = new(StringComparer.OrdinalIgnoreCase)
    {
        ["COMP1"] = 1,
        ["COMP2"] = 2
    };

    public Task<SecurityUser?> FindByUsernameAsync(string username, CancellationToken cancellationToken) =>
        FindByUsernameAsync(username, companyCode: null, cancellationToken);

    public Task<SecurityUser?> FindByUsernameAsync(
        string username,
        string? companyCode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            IEnumerable<SecurityUser> query = _users.Values
                .Where(user => string.Equals(user.Username, username, StringComparison.Ordinal));

            if (!string.IsNullOrWhiteSpace(companyCode))
            {
                if (!CompanyIdsByCode.TryGetValue(companyCode.Trim(), out var companyId))
                {
                    return Task.FromResult<SecurityUser?>(null);
                }

                query = query.Where(user => user.CompanyId == companyId);
            }

            var matches = query
                .OrderBy(user => user.Id)
                .Take(2)
                .ToArray();

            return Task.FromResult<SecurityUser?>(matches.Length == 1 ? matches[0] : null);
        }
    }

    public Task<SecurityUser?> FindByIdAsync(long userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(_users.GetValueOrDefault(userId));
        }
    }

    public Task<AuthenticationFailureState> RecordFailedLoginAsync(
        long userId,
        int maxFailedAccessAttempts,
        TimeSpan lockoutDuration,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var user = _users[userId];
            var failedAccessCount = user.FailedAccessCount;
            var lockoutEndUtc = user.LockoutEndUtc;

            if (lockoutEndUtc is { } expiredLockout && expiredLockout <= nowUtc)
            {
                failedAccessCount = 0;
                lockoutEndUtc = null;
            }

            failedAccessCount++;
            var becameLocked = failedAccessCount >= maxFailedAccessAttempts;
            if (becameLocked)
            {
                lockoutEndUtc = nowUtc.Add(lockoutDuration);
            }

            _users[userId] = user with
            {
                FailedAccessCount = failedAccessCount,
                LockoutEndUtc = lockoutEndUtc
            };

            return Task.FromResult(new AuthenticationFailureState(
                failedAccessCount,
                lockoutEndUtc,
                becameLocked));
        }
    }

    public Task RecordSuccessfulLoginAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var user = _users[userId];
            _users[userId] = user with { FailedAccessCount = 0, LockoutEndUtc = null };
        }

        return Task.CompletedTask;
    }

    public Task UpdatePasswordHashAsync(long userId, string passwordHash, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            _users[userId] = _users[userId] with { PasswordHash = passwordHash };
        }

        return Task.CompletedTask;
    }

    public Task WriteSecurityAuditAsync(SecurityAuditEntry auditEntry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            _auditEntries.Add(auditEntry);
        }

        return Task.CompletedTask;
    }

    public SecurityUser GetUser(long userId)
    {
        lock (_gate)
        {
            return _users[userId];
        }
    }

    private static SecurityUser User(
        long id,
        long companyId,
        string username,
        string displayName,
        string passwordHash,
        bool isActive,
        DateTime? lockoutEndUtc,
        params string[] permissions) =>
        new(
            id,
            companyId,
            username,
            displayName,
            passwordHash,
            isActive,
            0,
            lockoutEndUtc,
            permissions);
}


public sealed class TestSecurityAdministrationStore : ISecurityAdministrationStore
{
    private static readonly byte[] Version = BitConverter.GetBytes(1L);

    public Task<IReadOnlyList<AdministrationUserSnapshot>> ListUsersAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AdministrationUserSnapshot> users =
        [
            User(11, companyId, "security-admin", "Security Admin"),
            User(12, companyId, "users-admin", "Users Admin")
        ];
        return Task.FromResult(users);
    }

    public Task<IReadOnlyList<AdministrationRoleSnapshot>> ListRolesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AdministrationRoleSnapshot> roles =
        [
            new(30, companyId, "Operations", false, [PermissionKeys.ReportsView], Version.ToArray())
        ];
        return Task.FromResult(roles);
    }

    public Task<SecurityAdministrationUserStoreResult> CreateUserAsync(
        SecurityAdministrationActor actor,
        string username,
        string displayName,
        string passwordHash,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new SecurityAdministrationUserStoreResult(
            SecurityAdministrationStoreStatus.Succeeded,
            User(20, actor.CompanyId, username, displayName)));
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
        if (userId == actor.UserId && !isActive)
        {
            return Task.FromResult(new SecurityAdministrationUserStoreResult(
                SecurityAdministrationStoreStatus.SelfModificationBlocked,
                null));
        }

        return Task.FromResult(new SecurityAdministrationUserStoreResult(
            SecurityAdministrationStoreStatus.Succeeded,
            User(userId, actor.CompanyId, "managed-user", "Managed User") with { IsActive = isActive }));
    }

    public Task<SecurityAdministrationUserStoreResult> ResetUserPasswordAsync(
        SecurityAdministrationActor actor,
        long userId,
        string passwordHash,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new SecurityAdministrationUserStoreResult(
            SecurityAdministrationStoreStatus.Succeeded,
            User(userId, actor.CompanyId, "managed-user", "Managed User")));
    }

    public Task<SecurityAdministrationUserStoreResult> ReplaceUserRolesAsync(
        SecurityAdministrationActor actor,
        long userId,
        IReadOnlyList<long> roleIds,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (userId == actor.UserId)
        {
            return Task.FromResult(new SecurityAdministrationUserStoreResult(
                SecurityAdministrationStoreStatus.SelfModificationBlocked,
                null));
        }

        return Task.FromResult(new SecurityAdministrationUserStoreResult(
            SecurityAdministrationStoreStatus.Succeeded,
            User(userId, actor.CompanyId, "managed-user", "Managed User") with { RoleIds = roleIds }));
    }

    public Task<SecurityAdministrationRoleStoreResult> CreateRoleAsync(
        SecurityAdministrationActor actor,
        string name,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new SecurityAdministrationRoleStoreResult(
            SecurityAdministrationStoreStatus.Succeeded,
            new AdministrationRoleSnapshot(30, actor.CompanyId, name, false, [], Version.ToArray())));
    }

    public Task<SecurityAdministrationRoleStoreResult> ReplaceRolePermissionsAsync(
        SecurityAdministrationActor actor,
        long roleId,
        IReadOnlyList<string> permissionKeys,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new SecurityAdministrationRoleStoreResult(
            SecurityAdministrationStoreStatus.Succeeded,
            new AdministrationRoleSnapshot(
                roleId,
                actor.CompanyId,
                "Operations",
                false,
                permissionKeys,
                BitConverter.GetBytes(2L))));
    }

    private static AdministrationUserSnapshot User(
        long id,
        long companyId,
        string username,
        string displayName) =>
        new(
            id,
            companyId,
            username,
            displayName,
            true,
            null,
            [],
            Version.ToArray());
}
