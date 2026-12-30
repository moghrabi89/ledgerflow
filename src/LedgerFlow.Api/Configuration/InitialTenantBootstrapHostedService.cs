using LedgerFlow.Application.Security;
using LedgerFlow.Infrastructure.Administration;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Api.Configuration;

public sealed partial class InitialTenantBootstrapHostedService(
    IConfiguration configuration,
    IPasswordHashService passwordHashService,
    ILogger<InitialTenantBootstrapHostedService> logger) : IHostedService
{
    private readonly IConfiguration _configuration =
        configuration ?? throw new ArgumentNullException(nameof(configuration));
    private readonly IPasswordHashService _passwordHashService =
        passwordHashService ?? throw new ArgumentNullException(nameof(passwordHashService));
    private readonly ILogger<InitialTenantBootstrapHostedService> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    public static bool TryReadRequest(
        IConfiguration configuration,
        out InitialTenantBootstrapRequest? request)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection("Bootstrap");
        var companyCode = section["CompanyCode"];
        var companyNameEn = section["CompanyNameEn"];
        var companyNameAr = section["CompanyNameAr"];
        var adminUsername = section["AdminUsername"];
        var adminDisplayName = section["AdminDisplayName"];
        var adminCredential = section["AdminPassword"];

        if (string.IsNullOrWhiteSpace(companyCode) ||
            string.IsNullOrWhiteSpace(companyNameEn) ||
            string.IsNullOrWhiteSpace(adminUsername) ||
            string.IsNullOrWhiteSpace(adminDisplayName) ||
            string.IsNullOrWhiteSpace(adminCredential))
        {
            request = null;
            return false;
        }

        request = new InitialTenantBootstrapRequest(
            companyCode,
            companyNameEn,
            companyNameAr,
            adminUsername,
            adminDisplayName,
            adminCredential);
        return true;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_configuration.GetValue("Bootstrap:Enabled", false))
        {
            return;
        }

        var connectionString = _configuration.GetConnectionString("LedgerFlow");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            LogBootstrapSkipped(_logger, "ConnectionStrings:LedgerFlow is not configured.");
            return;
        }

        if (!TryReadRequest(_configuration, out var request) || request is null)
        {
            LogBootstrapSkipped(
                _logger,
                "Bootstrap section is enabled but required fields (CompanyCode, CompanyNameEn, AdminUsername, AdminDisplayName, AdminPassword) are incomplete.");
            return;
        }

        try
        {
            var result = await InitialTenantBootstrapper.EnsureBootstrappedAsync(
                connectionString,
                request,
                _passwordHashService,
                cancellationToken);

            if (result.Created)
            {
                LogTenantCreated(
                    _logger,
                    result.CompanyId ?? 0,
                    request.CompanyCode,
                    request.AdminUsername,
                    result.PermissionsInserted,
                    result.RolePermissionsInserted);
            }
            else if (result.DatabaseAvailable)
            {
                LogTenantAlreadyExists(_logger);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SqlException or DbUpdateException or InvalidOperationException or ArgumentException)
        {
            LogBootstrapFailed(_logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public static async Task<int> RunCliAsync(
        IConfiguration configuration,
        IPasswordHashService passwordHashService,
        ILogger<InitialTenantBootstrapHostedService> logger,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(passwordHashService);
        ArgumentNullException.ThrowIfNull(logger);

        var connectionString = configuration.GetConnectionString("LedgerFlow");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            LogBootstrapSkipped(logger, "ConnectionStrings:LedgerFlow is not configured.");
            return 1;
        }

        if (!TryReadRequest(configuration, out var request) || request is null)
        {
            LogBootstrapSkipped(
                logger,
                "Bootstrap configuration requires CompanyCode, CompanyNameEn, AdminUsername, AdminDisplayName, and AdminPassword.");
            return 1;
        }

        var result = await InitialTenantBootstrapper.EnsureBootstrappedAsync(
            connectionString,
            request,
            passwordHashService,
            cancellationToken);

        if (!result.DatabaseAvailable)
        {
            LogBootstrapSkipped(logger, "Database is unavailable or schema is not initialized.");
            return 1;
        }

        if (result.Created)
        {
            LogTenantCreated(
                logger,
                result.CompanyId ?? 0,
                request.CompanyCode,
                request.AdminUsername,
                result.PermissionsInserted,
                result.RolePermissionsInserted);
        }
        else
        {
            LogTenantAlreadyExists(logger);
        }

        return 0;
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Initial tenant bootstrapper created company {CompanyId} ({CompanyCode}) with administrator '{AdminUsername}', seeding {PermissionsInserted} permission(s) and {RolePermissionsInserted} role assignment(s).")]
    private static partial void LogTenantCreated(
        ILogger logger,
        long companyId,
        string companyCode,
        string adminUsername,
        int permissionsInserted,
        int rolePermissionsInserted);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Initial tenant bootstrapper found an existing company and made no changes.")]
    private static partial void LogTenantAlreadyExists(ILogger logger);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "Initial tenant bootstrapper skipped: {Reason}")]
    private static partial void LogBootstrapSkipped(ILogger logger, string reason);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Warning,
        Message = "Initial tenant bootstrapper could not complete because the database was unavailable, not initialized, or configuration was invalid.")]
    private static partial void LogBootstrapFailed(ILogger logger, Exception exception);
}
