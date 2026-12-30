using LedgerFlow.Api.Middleware;
using LedgerFlow.Application.Operations;

namespace LedgerFlow.Api.Operations;

public sealed class FinancialWriteMetadata
{
    private FinancialWriteMetadata()
    {
    }

    public static FinancialWriteMetadata Instance { get; } = new();
}

internal sealed class MaintenanceModeOperationalBypassMetadata
{
    private MaintenanceModeOperationalBypassMetadata()
    {
    }

    public static readonly MaintenanceModeOperationalBypassMetadata Instance = new();
}

public sealed class ConfiguredMaintenanceModeState : IMaintenanceModeState
{
    public ConfiguredMaintenanceModeState(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        IsEnabled =
            bool.TryParse(
                configuration["Operations:MaintenanceMode"],
                out var configured) &&
            configured;
    }

    public bool IsEnabled { get; }
}

public sealed class MaintenanceModeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        IMaintenanceModeState maintenanceMode)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(maintenanceMode);

        if (!maintenanceMode.IsEnabled ||
            !IsMutatingMethod(context.Request.Method) ||
            IsAllowedAuthPath(context.Request.Path) ||
            context.GetEndpoint()?.Metadata.GetMetadata<MaintenanceModeOperationalBypassMetadata>() is not null)
        {
            await next(context);
            return;
        }

        var result = ApiProblemResults.Create(
            context,
            StatusCodes.Status503ServiceUnavailable,
            "MAINTENANCE_MODE_ACTIVE",
            "Service maintenance in progress",
            "Mutating operations are temporarily unavailable while controlled maintenance is active.");

        await result.ExecuteAsync(context);
    }

    private static bool IsMutatingMethod(string method) =>
        HttpMethods.IsPost(method) ||
        HttpMethods.IsPut(method) ||
        HttpMethods.IsPatch(method) ||
        HttpMethods.IsDelete(method);

    private static bool IsAllowedAuthPath(PathString path) =>
        path.Equals("/api/v1/auth/login", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/api/v1/auth/logout", StringComparison.OrdinalIgnoreCase);
}
