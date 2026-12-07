using LedgerFlow.Api.Security;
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
    }

    public TestSecurityIdentityStore Store { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IUserIdentityStore>();
            services.AddSingleton<IUserIdentityStore>(Store);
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
            [1] = User(1, 1, "accountant1", "Accountant 1", activeHash, true, null, PermissionKeys.JournalView, PermissionKeys.JournalCreate, PermissionKeys.JournalEditDraft, PermissionKeys.JournalPost, PermissionKeys.ReceiptCreate, PermissionKeys.ReceiptPost, PermissionKeys.ReceiptPrint, PermissionKeys.PaymentCreate, PermissionKeys.PaymentPost, PermissionKeys.PaymentPrint, PermissionKeys.ReportsView, PermissionKeys.ReportsPrint, PermissionKeys.ReportsExport, PermissionKeys.SettingsManage, PermissionKeys.AccountsView, PermissionKeys.AccountsCreate, PermissionKeys.AccountsEdit, PermissionKeys.PartiesView, PermissionKeys.PartiesCreate, PermissionKeys.PartiesEdit, PermissionKeys.PartiesDeactivate, PermissionKeys.PeriodsLock, PermissionKeys.PeriodsReopen),
            [2] = User(2, 1, "disabled1", "Disabled User", secondaryHash, false, null, "Reports.View"),
            [3] = User(3, 1, "locked1", "Locked User", secondaryHash, true, DateTime.UtcNow.AddMinutes(30), "Reports.View"),
            [4] = User(4, 1, "lockme", "Lock Me", secondaryHash, true, null, "Reports.View"),
            [5] = User(5, 1, "limited1", "Limited User", secondaryHash, true, null, PermissionKeys.JournalView, PermissionKeys.AccountsView, PermissionKeys.PartiesView),
            [6] = User(6, 1, "shared", "Shared One", secondaryHash, true, null, "Reports.View"),
            [7] = User(7, 2, "shared", "Shared Two", secondaryHash, true, null, "Reports.View"),
            [8] = User(8, 1, "receipt-drafter", "Receipt Drafter", secondaryHash, true, null, PermissionKeys.ReceiptCreate),
            [9] = User(9, 1, "report-printer", "Report Printer", secondaryHash, true, null, PermissionKeys.ReportsPrint),
            [10] = User(10, 1, "report-exporter", "Report Exporter", secondaryHash, true, null, PermissionKeys.ReportsExport)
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

    public Task<SecurityUser?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var matches = _users.Values
                .Where(user => string.Equals(user.Username, username, StringComparison.Ordinal))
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
