using System.Data;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LedgerFlow.Infrastructure.Administration;

public sealed record SecurityPermissionBootstrapResult(
    bool DatabaseAvailable,
    int PermissionsInserted,
    int RolePermissionsInserted);

public static class SecurityPermissionBootstrapper
{
    private const string AdministratorRoleName = "Administrator";

    public static async Task<SecurityPermissionBootstrapResult> EnsureSeededAsync(
        string? connectionString,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return new SecurityPermissionBootstrapResult(false, 0, 0);
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        await using var context = new LedgerFlowDbContext(options);
        return await EnsureSeededAsync(context, cancellationToken);
    }

    public static async Task<SecurityPermissionBootstrapResult> EnsureSeededAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!await context.Database.CanConnectAsync(cancellationToken))
        {
            return new SecurityPermissionBootstrapResult(false, 0, 0);
        }

        if (!await SecurityTablesExistAsync(context, cancellationToken))
        {
            return new SecurityPermissionBootstrapResult(false, 0, 0);
        }

        var existingPermissions = await context.PermissionDefinitions
            .AsNoTracking()
            .Select(permission => new { permission.Id, permission.PermissionKey })
            .ToArrayAsync(cancellationToken);

        var permissionIdsByKey = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in existingPermissions)
        {
            permissionIdsByKey[existing.PermissionKey] = existing.Id;
        }

        var missingPermissionEntities = new List<PermissionDefinition>();
        foreach (var permissionKey in PermissionKeys.All.Distinct(StringComparer.Ordinal))
        {
            if (!permissionIdsByKey.ContainsKey(permissionKey))
            {
                missingPermissionEntities.Add(new PermissionDefinition
                {
                    PermissionKey = permissionKey,
                    Description = permissionKey
                });
            }
        }

        var permissionsInserted = 0;
        if (missingPermissionEntities.Count > 0)
        {
            context.PermissionDefinitions.AddRange(missingPermissionEntities);
            await context.SaveChangesAsync(cancellationToken);
            permissionsInserted = missingPermissionEntities.Count;

            foreach (var inserted in missingPermissionEntities)
            {
                permissionIdsByKey[inserted.PermissionKey] = inserted.Id;
            }
        }

        var systemRoles = await context.Roles
            .AsNoTracking()
            .Where(role => role.IsSystemRole)
            .Select(role => new { role.Id, role.Name })
            .ToArrayAsync(cancellationToken);

        var administratorRoleIds = systemRoles
            .Where(role => string.Equals(
                role.Name.Trim(),
                AdministratorRoleName,
                StringComparison.OrdinalIgnoreCase))
            .Select(role => role.Id)
            .ToArray();

        if (administratorRoleIds.Length == 0)
        {
            return new SecurityPermissionBootstrapResult(true, permissionsInserted, 0);
        }

        var requiredPermissionIds = PermissionKeys.All
            .Distinct(StringComparer.Ordinal)
            .Where(permissionIdsByKey.ContainsKey)
            .Select(key => permissionIdsByKey[key])
            .Distinct()
            .ToArray();

        var existingAssignments = await context.RolePermissionAssignments
            .AsNoTracking()
            .Where(assignment => administratorRoleIds.Contains(assignment.RoleId))
            .Select(assignment => new { assignment.RoleId, assignment.PermissionId })
            .ToArrayAsync(cancellationToken);

        var existingAssignmentSet = new HashSet<(long RoleId, long PermissionId)>(existingAssignments.Length);
        foreach (var assignment in existingAssignments)
        {
            existingAssignmentSet.Add((assignment.RoleId, assignment.PermissionId));
        }

        var missingAssignments = new List<RolePermissionAssignment>();
        foreach (var roleId in administratorRoleIds)
        {
            foreach (var permissionId in requiredPermissionIds)
            {
                if (existingAssignmentSet.Add((roleId, permissionId)))
                {
                    missingAssignments.Add(new RolePermissionAssignment
                    {
                        RoleId = roleId,
                        PermissionId = permissionId
                    });
                }
            }
        }

        var rolePermissionsInserted = 0;
        if (missingAssignments.Count > 0)
        {
            context.RolePermissionAssignments.AddRange(missingAssignments);
            await context.SaveChangesAsync(cancellationToken);
            rolePermissionsInserted = missingAssignments.Count;
        }

        return new SecurityPermissionBootstrapResult(true, permissionsInserted, rolePermissionsInserted);
    }

    private static async Task<bool> SecurityTablesExistAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        if (!context.Database.IsSqlServer())
        {
            return true;
        }

        var connection = context.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText =
                """
                SELECT CASE
                    WHEN OBJECT_ID(N'sec.Permission', N'U') IS NOT NULL
                     AND OBJECT_ID(N'sec.Role', N'U') IS NOT NULL
                     AND OBJECT_ID(N'sec.RolePermission', N'U') IS NOT NULL
                    THEN 1
                    ELSE 0
                END
                """;
            var scalar = await command.ExecuteScalarAsync(cancellationToken);
            return scalar is int value && value == 1;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }
}
