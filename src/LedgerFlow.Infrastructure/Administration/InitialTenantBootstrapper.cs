using System.Data;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LedgerFlow.Infrastructure.Administration;

public sealed record InitialTenantBootstrapRequest(
    string CompanyCode,
    string CompanyNameEn,
    string? CompanyNameAr,
    string AdminUsername,
    string AdminDisplayName,
    string AdminPassword);

public sealed record InitialTenantBootstrapResult(
    bool DatabaseAvailable,
    bool Created,
    long? CompanyId,
    long? AdminRoleId,
    long? AdminUserId,
    int PermissionsInserted,
    int RolePermissionsInserted);

public static class InitialTenantBootstrapper
{
    private const string AdministratorRoleName = "Administrator";
    private const string DefaultBaseCurrencyCode = "JOD";
    private const byte DefaultCurrencyScale = 3;
    private const string DefaultTimeZoneId = "Asia/Amman";

    public static async Task<InitialTenantBootstrapResult> EnsureBootstrappedAsync(
        string? connectionString,
        InitialTenantBootstrapRequest request,
        IPasswordHashService passwordHashService,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(passwordHashService);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return new InitialTenantBootstrapResult(false, false, null, null, null, 0, 0);
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        await using var context = new LedgerFlowDbContext(options);
        return await EnsureBootstrappedAsync(context, request, passwordHashService, cancellationToken);
    }

    public static async Task<InitialTenantBootstrapResult> EnsureBootstrappedAsync(
        LedgerFlowDbContext context,
        InitialTenantBootstrapRequest request,
        IPasswordHashService passwordHashService,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(passwordHashService);

        var companyCode = ValidateRequired(request.CompanyCode, nameof(request.CompanyCode), 32);
        var companyNameEn = ValidateRequired(request.CompanyNameEn, nameof(request.CompanyNameEn), 200);
        var companyNameAr = string.IsNullOrWhiteSpace(request.CompanyNameAr)
            ? null
            : request.CompanyNameAr.Trim();
        var adminUsername = ValidateRequired(request.AdminUsername, nameof(request.AdminUsername), 100);
        var adminDisplayName = ValidateRequired(request.AdminDisplayName, nameof(request.AdminDisplayName), 200);

        if (string.IsNullOrWhiteSpace(request.AdminPassword) || request.AdminPassword.Length is < 12 or > 256)
        {
            throw new ArgumentException(
                "AdminPassword must contain between 12 and 256 non-blank characters.",
                nameof(request));
        }

        if (!await context.Database.CanConnectAsync(cancellationToken))
        {
            return new InitialTenantBootstrapResult(false, false, null, null, null, 0, 0);
        }

        if (!await RequiredTablesExistAsync(context, cancellationToken))
        {
            return new InitialTenantBootstrapResult(false, false, null, null, null, 0, 0);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        if (await context.Companies.AsNoTracking().AnyAsync(cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new InitialTenantBootstrapResult(true, false, null, null, null, 0, 0);
        }

        var nowUtc = DateTime.UtcNow;

        var company = new Company
        {
            Code = companyCode,
            NameEn = companyNameEn,
            NameAr = companyNameAr,
            BaseCurrencyCode = DefaultBaseCurrencyCode,
            CurrencyScale = DefaultCurrencyScale,
            IsActive = true,
            CreatedAtUtc = nowUtc
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(cancellationToken);

        var settings = new CompanySettings
        {
            CompanyId = company.Id,
            DefaultFiscalStartMonth = 1,
            DefaultFiscalStartDay = 1,
            RetentionYears = 5,
            LegalHoldEnabled = false,
            AllowSoftClose = false,
            RequireReversalReason = true,
            TimeZoneId = DefaultTimeZoneId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };
        context.CompanySettings.Add(settings);

        var adminRole = new SecurityRole
        {
            CompanyId = company.Id,
            Name = AdministratorRoleName,
            IsSystemRole = true,
            CreatedAtUtc = nowUtc
        };
        context.Roles.Add(adminRole);

        var adminUser = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = adminUsername,
            DisplayName = adminDisplayName,
            PasswordHash = passwordHashService.HashPassword(request.AdminPassword),
            IsActive = true,
            FailedAccessCount = 0,
            CreatedAtUtc = nowUtc
        };
        context.Users.Add(adminUser);
        await context.SaveChangesAsync(cancellationToken);

        context.UserRoles.Add(new UserRole
        {
            UserId = adminUser.Id,
            RoleId = adminRole.Id
        });
        await context.SaveChangesAsync(cancellationToken);

        var permissionsResult = await SecurityPermissionBootstrapper.EnsureSeededAsync(
            context,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return new InitialTenantBootstrapResult(
            true,
            true,
            company.Id,
            adminRole.Id,
            adminUser.Id,
            permissionsResult.PermissionsInserted,
            permissionsResult.RolePermissionsInserted);
    }

    private static string ValidateRequired(string? value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{fieldName} is required.", fieldName);
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"{fieldName} must not exceed {maxLength} characters.", fieldName);
        }

        return trimmed;
    }

    private static async Task<bool> RequiredTablesExistAsync(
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
                    WHEN OBJECT_ID(N'core.Company', N'U') IS NOT NULL
                     AND OBJECT_ID(N'core.CompanySettings', N'U') IS NOT NULL
                     AND OBJECT_ID(N'sec.Role', N'U') IS NOT NULL
                     AND OBJECT_ID(N'sec.[User]', N'U') IS NOT NULL
                     AND OBJECT_ID(N'sec.UserRole', N'U') IS NOT NULL
                     AND OBJECT_ID(N'sec.Permission', N'U') IS NOT NULL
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
