using LedgerFlow.Infrastructure.Administration;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Api.Configuration;

public sealed partial class SecurityPermissionBootstrapHostedService(
    IConfiguration configuration,
    ILogger<SecurityPermissionBootstrapHostedService> logger) : IHostedService
{
    private readonly IConfiguration _configuration =
        configuration ?? throw new ArgumentNullException(nameof(configuration));
    private readonly ILogger<SecurityPermissionBootstrapHostedService> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("LedgerFlow");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            var result = await SecurityPermissionBootstrapper.EnsureSeededAsync(
                connectionString,
                cancellationToken);

            if (result.PermissionsInserted > 0 || result.RolePermissionsInserted > 0)
            {
                LogSeeded(
                    _logger,
                    result.PermissionsInserted,
                    result.RolePermissionsInserted);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SqlException or DbUpdateException or InvalidOperationException)
        {
            LogBootstrapSkipped(_logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Security permission bootstrapper seeded {PermissionsInserted} permission(s) and {RolePermissionsInserted} administrator role assignment(s).")]
    private static partial void LogSeeded(
        ILogger logger,
        int permissionsInserted,
        int rolePermissionsInserted);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Security permission bootstrapper skipped seeding because the database was unavailable or not yet initialized.")]
    private static partial void LogBootstrapSkipped(ILogger logger, Exception exception);
}
