using System.Data;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Security;

public sealed class EfSecurityIdentityStore(string? connectionString) : IUserIdentityStore
{
    private readonly string? _connectionString = connectionString;

    public Task<SecurityUser?> FindByUsernameAsync(
        string username,
        CancellationToken cancellationToken) =>
        FindByUsernameAsync(username, companyCode: null, cancellationToken);

    public async Task<SecurityUser?> FindByUsernameAsync(
        string username,
        string? companyCode,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        ApplicationUser[] users;
        if (!string.IsNullOrWhiteSpace(companyCode))
        {
            var normalizedCompanyCode = companyCode.Trim();
            users = await (
                    from user in context.Users.AsNoTracking()
                    join company in context.Companies.AsNoTracking() on user.CompanyId equals company.Id
                    where company.Code == normalizedCompanyCode && user.Username == username
                    orderby user.Id
                    select user)
                .Take(2)
                .ToArrayAsync(cancellationToken);
        }
        else
        {
            users = await context.Users
                .AsNoTracking()
                .Where(user => user.Username == username)
                .OrderBy(user => user.Id)
                .Take(2)
                .ToArrayAsync(cancellationToken);
        }

        if (users.Length != 1)
        {
            return null;
        }

        return await CreateSecurityUserAsync(context, users[0], cancellationToken);
    }

    public async Task<SecurityUser?> FindByIdAsync(long userId, CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var user = await context.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);

        return user is null
            ? null
            : await CreateSecurityUserAsync(context, user, cancellationToken);
    }

    public async Task<AuthenticationFailureState> RecordFailedLoginAsync(
        long userId,
        int maxFailedAccessAttempts,
        TimeSpan lockoutDuration,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var user = await context.Users
            .SingleAsync(candidate => candidate.Id == userId, cancellationToken);

        if (user.LockoutEndUtc is { } expiredLockout && expiredLockout <= nowUtc)
        {
            user.FailedAccessCount = 0;
            user.LockoutEndUtc = null;
        }

        user.FailedAccessCount++;
        var becameLocked = user.FailedAccessCount >= maxFailedAccessAttempts;

        if (becameLocked)
        {
            user.LockoutEndUtc = nowUtc.Add(lockoutDuration);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new AuthenticationFailureState(
            user.FailedAccessCount,
            user.LockoutEndUtc,
            becameLocked);
    }

    public async Task RecordSuccessfulLoginAsync(
        long userId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var updated = await context.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.FailedAccessCount, 0)
                    .SetProperty(user => user.LockoutEndUtc, (DateTime?)null)
                    .SetProperty(user => user.LastLoginAtUtc, nowUtc),
                cancellationToken);

        if (updated != 1)
        {
            throw new InvalidOperationException("The authenticated user no longer exists.");
        }
    }

    public async Task UpdatePasswordHashAsync(
        long userId,
        string passwordHash,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var updated = await context.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(user => user.PasswordHash, passwordHash),
                cancellationToken);

        if (updated != 1)
        {
            throw new InvalidOperationException("The authenticated user no longer exists.");
        }
    }

    public async Task WriteSecurityAuditAsync(
        SecurityAuditEntry auditEntry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(auditEntry);

        await using var context = CreateContext();
        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = auditEntry.CompanyId,
            UserId = auditEntry.UserId,
            EventType = auditEntry.EventType,
            EntityType = auditEntry.EntityType,
            EntityId = auditEntry.EntityId,
            OccurredAtUtc = auditEntry.OccurredAtUtc,
            ClientMachine = auditEntry.ClientMachine,
            CorrelationId = auditEntry.CorrelationId,
            Reason = auditEntry.Reason
        });

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task<SecurityUser> CreateSecurityUserAsync(
        LedgerFlowDbContext context,
        ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var permissions = await (
                from userRole in context.UserRoles.AsNoTracking()
                join role in context.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                join rolePermission in context.RolePermissionAssignments.AsNoTracking()
                    on role.Id equals rolePermission.RoleId
                join permission in context.PermissionDefinitions.AsNoTracking()
                    on rolePermission.PermissionId equals permission.Id
                where userRole.UserId == user.Id && role.CompanyId == user.CompanyId
                select permission.PermissionKey)
            .Distinct()
            .OrderBy(permission => permission)
            .ToArrayAsync(cancellationToken);

        return new SecurityUser(
            user.Id,
            user.CompanyId,
            user.Username,
            user.DisplayName,
            user.PasswordHash,
            user.IsActive,
            user.FailedAccessCount,
            user.LockoutEndUtc,
            permissions);
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for identity access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }
}
