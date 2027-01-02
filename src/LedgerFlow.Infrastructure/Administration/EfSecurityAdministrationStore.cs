using System.Data;
using System.Text.Json;
using LedgerFlow.Application.Administration;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Administration;

public sealed class EfSecurityAdministrationStore(string? connectionString)
    : ISecurityAdministrationStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<IReadOnlyList<AdministrationUserSnapshot>> ListUsersAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var users = await context.Users
            .AsNoTracking()
            .Where(user => user.CompanyId == companyId)
            .OrderBy(user => user.Username)
            .ThenBy(user => user.Id)
            .ToArrayAsync(cancellationToken);

        if (users.Length == 0)
        {
            return [];
        }

        var userIds = users.Select(user => user.Id).ToArray();
        var assignments = await (
                from assignment in context.UserRoles.AsNoTracking()
                join role in context.Roles.AsNoTracking() on assignment.RoleId equals role.Id
                where userIds.Contains(assignment.UserId) && role.CompanyId == companyId
                select assignment)
            .OrderBy(assignment => assignment.RoleId)
            .ToArrayAsync(cancellationToken);

        var rolesByUser = assignments
            .GroupBy(assignment => assignment.UserId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<long>)group
                    .Select(assignment => assignment.RoleId)
                    .Distinct()
                    .OrderBy(roleId => roleId)
                    .ToArray());

        return users
            .Select(user => ToUserSnapshot(
                user,
                rolesByUser.GetValueOrDefault(user.Id, [])))
            .ToArray();
    }

    public async Task<IReadOnlyList<AdministrationRoleSnapshot>> ListRolesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var roles = await context.Roles
            .AsNoTracking()
            .Where(role => role.CompanyId == companyId)
            .OrderBy(role => role.Name)
            .ThenBy(role => role.Id)
            .ToArrayAsync(cancellationToken);

        if (roles.Length == 0)
        {
            return [];
        }

        var roleIds = roles.Select(role => role.Id).ToArray();
        var permissionRows = await (
                from assignment in context.RolePermissionAssignments.AsNoTracking()
                join permission in context.PermissionDefinitions.AsNoTracking()
                    on assignment.PermissionId equals permission.Id
                where roleIds.Contains(assignment.RoleId)
                select new { assignment.RoleId, permission.PermissionKey })
            .ToArrayAsync(cancellationToken);

        var permissionsByRole = permissionRows
            .GroupBy(row => row.RoleId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group
                    .Select(row => row.PermissionKey)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(permission => permission, StringComparer.Ordinal)
                    .ToArray());

        return roles
            .Select(role => ToRoleSnapshot(
                role,
                permissionsByRole.GetValueOrDefault(role.Id, [])))
            .ToArray();
    }

    public async Task<SecurityAdministrationUserStoreResult> CreateUserAsync(
        SecurityAdministrationActor actor,
        string username,
        string displayName,
        string passwordHash,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = actor.CompanyId,
            Username = username,
            DisplayName = displayName,
            PasswordHash = passwordHash,
            IsActive = true,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.Users.Add(user);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(SecurityAdministrationStoreStatus.Duplicate, null);
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "USER_CREATED",
            EntityType = "User",
            EntityId = user.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            AfterJson = JsonSerializer.Serialize(new
            {
                user.Username,
                user.DisplayName,
                user.IsActive
            })
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(
            SecurityAdministrationStoreStatus.Succeeded,
            ToUserSnapshot(user, []));
    }

    public async Task<SecurityAdministrationUserStoreResult> SetUserStateAsync(
        SecurityAdministrationActor actor,
        long userId,
        bool isActive,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        if (userId == actor.UserId && !isActive)
        {
            return new(SecurityAdministrationStoreStatus.SelfModificationBlocked, null);
        }

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var user = await context.Users
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == actor.CompanyId && candidate.Id == userId,
                cancellationToken);

        if (user is null)
        {
            return new(SecurityAdministrationStoreStatus.NotFound, null);
        }

        var before = user.IsActive;
        context.Entry(user).Property(candidate => candidate.RowVersion).OriginalValue = expectedRowVersion;
        user.IsActive = isActive;
        context.Entry(user).Property(candidate => candidate.IsActive).IsModified = true;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = isActive ? "USER_ACTIVATED" : "USER_DEACTIVATED",
            EntityType = "User",
            EntityId = user.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = JsonSerializer.Serialize(new { IsActive = before }),
            AfterJson = JsonSerializer.Serialize(new { user.IsActive })
        });

        if (!await SaveMutationAsync(context, transaction, cancellationToken))
        {
            return new(SecurityAdministrationStoreStatus.ConcurrencyConflict, null);
        }

        return new(
            SecurityAdministrationStoreStatus.Succeeded,
            await CreateUserSnapshotAsync(context, user, cancellationToken));
    }

    public async Task<SecurityAdministrationUserStoreResult> ResetUserPasswordAsync(
        SecurityAdministrationActor actor,
        long userId,
        string passwordHash,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var user = await context.Users
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == actor.CompanyId && candidate.Id == userId,
                cancellationToken);

        if (user is null)
        {
            return new(SecurityAdministrationStoreStatus.NotFound, null);
        }

        var targetRoles = await (
                from assignment in context.UserRoles.AsNoTracking()
                join role in context.Roles.AsNoTracking() on assignment.RoleId equals role.Id
                where assignment.UserId == user.Id && role.CompanyId == actor.CompanyId
                select new { role.Id, role.IsSystemRole })
            .ToArrayAsync(cancellationToken);

        var targetRoleIds = targetRoles.Select(role => role.Id).Distinct().ToArray();
        var targetHasSystemRole = targetRoles.Any(role => role.IsSystemRole);

        var targetPermissions = targetRoleIds.Length == 0
            ? []
            : await (
                    from assignment in context.RolePermissionAssignments.AsNoTracking()
                    join permission in context.PermissionDefinitions.AsNoTracking()
                        on assignment.PermissionId equals permission.Id
                    where targetRoleIds.Contains(assignment.RoleId)
                    select permission.PermissionKey)
                .Distinct()
                .ToArrayAsync(cancellationToken);

        var targetHasUnheldPermission = targetPermissions.Any(
            permission => !actor.Permissions.Contains(permission));

        if (!actor.Permissions.Contains(PermissionKeys.UsersManage) ||
            targetHasUnheldPermission ||
            (targetHasSystemRole && !actor.Permissions.Contains(PermissionKeys.RolesManage)))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(SecurityAdministrationStoreStatus.Forbidden, null);
        }

        var beforeFailedAccessCount = user.FailedAccessCount;
        var beforeLockoutEndUtc = user.LockoutEndUtc;

        context.Entry(user).Property(candidate => candidate.RowVersion).OriginalValue = expectedRowVersion;
        user.PasswordHash = passwordHash;
        user.FailedAccessCount = 0;
        user.LockoutEndUtc = null;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "USER_PASSWORD_RESET",
            EntityType = "User",
            EntityId = user.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = JsonSerializer.Serialize(new
            {
                FailedAccessCount = beforeFailedAccessCount,
                LockoutEndUtc = beforeLockoutEndUtc
            }),
            AfterJson = JsonSerializer.Serialize(new
            {
                PasswordReset = true,
                FailedAccessCount = 0,
                LockoutEndUtc = (DateTime?)null
            })
        });

        if (!await SaveMutationAsync(context, transaction, cancellationToken))
        {
            return new(SecurityAdministrationStoreStatus.ConcurrencyConflict, null);
        }

        return new(
            SecurityAdministrationStoreStatus.Succeeded,
            await CreateUserSnapshotAsync(context, user, cancellationToken));
    }

    public async Task<SecurityAdministrationUserStoreResult> ReplaceUserRolesAsync(
        SecurityAdministrationActor actor,
        long userId,
        IReadOnlyList<long> roleIds,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        if (userId == actor.UserId)
        {
            return new(SecurityAdministrationStoreStatus.SelfModificationBlocked, null);
        }

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var user = await context.Users
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == actor.CompanyId && candidate.Id == userId,
                cancellationToken);

        if (user is null)
        {
            return new(SecurityAdministrationStoreStatus.NotFound, null);
        }

        var normalizedRoleIds = roleIds
            .Distinct()
            .OrderBy(roleId => roleId)
            .ToArray();

        if (normalizedRoleIds.Length > 0)
        {
            var validRoleIds = await context.Roles
                .AsNoTracking()
                .Where(role =>
                    role.CompanyId == actor.CompanyId &&
                    normalizedRoleIds.Contains(role.Id))
                .Select(role => role.Id)
                .OrderBy(roleId => roleId)
                .ToArrayAsync(cancellationToken);

            if (!validRoleIds.SequenceEqual(normalizedRoleIds))
            {
                return new(SecurityAdministrationStoreStatus.InvalidReference, null);
            }
        }

        var existingAssignments = await context.UserRoles
            .Where(assignment => assignment.UserId == user.Id)
            .ToArrayAsync(cancellationToken);

        var beforeRoleIds = existingAssignments
            .Select(assignment => assignment.RoleId)
            .Distinct()
            .OrderBy(roleId => roleId)
            .ToArray();

        context.Entry(user).Property(candidate => candidate.RowVersion).OriginalValue = expectedRowVersion;
        context.Entry(user).Property(candidate => candidate.DisplayName).IsModified = true;

        context.UserRoles.RemoveRange(existingAssignments);
        context.UserRoles.AddRange(normalizedRoleIds.Select(roleId => new UserRole
        {
            UserId = user.Id,
            RoleId = roleId
        }));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "USER_ROLES_CHANGED",
            EntityType = "User",
            EntityId = user.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = JsonSerializer.Serialize(new { RoleIds = beforeRoleIds }),
            AfterJson = JsonSerializer.Serialize(new { RoleIds = normalizedRoleIds })
        });

        if (!await SaveMutationAsync(context, transaction, cancellationToken))
        {
            return new(SecurityAdministrationStoreStatus.ConcurrencyConflict, null);
        }

        return new(
            SecurityAdministrationStoreStatus.Succeeded,
            ToUserSnapshot(user, normalizedRoleIds));
    }

    public async Task<SecurityAdministrationRoleStoreResult> CreateRoleAsync(
        SecurityAdministrationActor actor,
        string name,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var role = new SecurityRole
        {
            CompanyId = actor.CompanyId,
            Name = name,
            IsSystemRole = false,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.Roles.Add(role);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(SecurityAdministrationStoreStatus.Duplicate, null);
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "ROLE_CREATED",
            EntityType = "Role",
            EntityId = role.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            AfterJson = JsonSerializer.Serialize(new
            {
                role.Name,
                role.IsSystemRole
            })
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(
            SecurityAdministrationStoreStatus.Succeeded,
            ToRoleSnapshot(role, []));
    }

    public async Task<SecurityAdministrationRoleStoreResult> ReplaceRolePermissionsAsync(
        SecurityAdministrationActor actor,
        long roleId,
        IReadOnlyList<string> permissionKeys,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        var knownPermissions = PermissionKeys.All.ToHashSet(StringComparer.Ordinal);
        if (permissionKeys.Any(permission => !knownPermissions.Contains(permission)))
        {
            return new(SecurityAdministrationStoreStatus.InvalidReference, null);
        }

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var role = await context.Roles
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == actor.CompanyId && candidate.Id == roleId,
                cancellationToken);

        if (role is null)
        {
            return new(SecurityAdministrationStoreStatus.NotFound, null);
        }

        if (role.IsSystemRole)
        {
            return new(SecurityAdministrationStoreStatus.ProtectedSystemRole, null);
        }

        var actorUsesRole = await context.UserRoles
            .AsNoTracking()
            .AnyAsync(
                assignment => assignment.UserId == actor.UserId && assignment.RoleId == role.Id,
                cancellationToken);

        if (actorUsesRole)
        {
            return new(SecurityAdministrationStoreStatus.SelfModificationBlocked, null);
        }

        var normalizedPermissionKeys = permissionKeys
            .Distinct(StringComparer.Ordinal)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();

        var permissionDefinitions = await context.PermissionDefinitions
            .Where(permission => normalizedPermissionKeys.Contains(permission.PermissionKey))
            .ToListAsync(cancellationToken);

        var existingKeys = permissionDefinitions
            .Select(permission => permission.PermissionKey)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var permissionKey in normalizedPermissionKeys.Where(key => !existingKeys.Contains(key)))
        {
            var definition = new PermissionDefinition
            {
                PermissionKey = permissionKey,
                Description = permissionKey
            };
            context.PermissionDefinitions.Add(definition);
            permissionDefinitions.Add(definition);
        }

        var existingAssignments = await context.RolePermissionAssignments
            .Where(assignment => assignment.RoleId == role.Id)
            .ToArrayAsync(cancellationToken);

        var beforePermissionKeys = await (
                from assignment in context.RolePermissionAssignments.AsNoTracking()
                join permission in context.PermissionDefinitions.AsNoTracking()
                    on assignment.PermissionId equals permission.Id
                where assignment.RoleId == role.Id
                select permission.PermissionKey)
            .OrderBy(permission => permission)
            .ToArrayAsync(cancellationToken);

        context.Entry(role).Property(candidate => candidate.RowVersion).OriginalValue = expectedRowVersion;
        context.Entry(role).Property(candidate => candidate.Name).IsModified = true;

        if (permissionDefinitions.Any(definition => definition.Id == 0))
        {
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new(SecurityAdministrationStoreStatus.ConcurrencyConflict, null);
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new(SecurityAdministrationStoreStatus.InvalidReference, null);
            }
        }

        context.RolePermissionAssignments.RemoveRange(existingAssignments);
        context.RolePermissionAssignments.AddRange(permissionDefinitions.Select(permission => new RolePermissionAssignment
        {
            RoleId = role.Id,
            PermissionId = permission.Id
        }));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "ROLE_PERMISSIONS_CHANGED",
            EntityType = "Role",
            EntityId = role.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = JsonSerializer.Serialize(new { PermissionKeys = beforePermissionKeys }),
            AfterJson = JsonSerializer.Serialize(new { PermissionKeys = normalizedPermissionKeys })
        });

        if (!await SaveMutationAsync(context, transaction, cancellationToken))
        {
            return new(SecurityAdministrationStoreStatus.ConcurrencyConflict, null);
        }

        return new(
            SecurityAdministrationStoreStatus.Succeeded,
            ToRoleSnapshot(role, normalizedPermissionKeys));
    }

    private static async Task<bool> SaveMutationAsync(
        LedgerFlowDbContext context,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
    }

    private static async Task<AdministrationUserSnapshot> CreateUserSnapshotAsync(
        LedgerFlowDbContext context,
        ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var roleIds = await (
                from assignment in context.UserRoles.AsNoTracking()
                join role in context.Roles.AsNoTracking() on assignment.RoleId equals role.Id
                where assignment.UserId == user.Id && role.CompanyId == user.CompanyId
                select assignment.RoleId)
            .Distinct()
            .OrderBy(roleId => roleId)
            .ToArrayAsync(cancellationToken);

        return ToUserSnapshot(user, roleIds);
    }

    private static AdministrationUserSnapshot ToUserSnapshot(
        ApplicationUser user,
        IReadOnlyList<long> roleIds) =>
        new(
            user.Id,
            user.CompanyId,
            user.Username,
            user.DisplayName,
            user.IsActive,
            user.LastLoginAtUtc,
            roleIds,
            user.RowVersion.ToArray());

    private static AdministrationRoleSnapshot ToRoleSnapshot(
        SecurityRole role,
        IReadOnlyList<string> permissions) =>
        new(
            role.Id,
            role.CompanyId,
            role.Name,
            role.IsSystemRole,
            permissions,
            role.RowVersion.ToArray());

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for security administration.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }
}
