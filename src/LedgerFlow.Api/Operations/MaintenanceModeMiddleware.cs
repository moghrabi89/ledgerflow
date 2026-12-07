using System.Diagnostics;
using LedgerFlow.Application.Operations;

namespace LedgerFlow.Api.Operations;

public sealed class FinancialWriteMetadata
{
    private FinancialWriteMetadata()
    {
    }

    public static FinancialWriteMetadata Instance { get; } = new();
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

        var isFinancialWrite =
            context.GetEndpoint()?.Metadata.GetMetadata<FinancialWriteMetadata>() is not null;

        if (!maintenanceMode.IsEnabled || !isFinancialWrite)
        {
            await next(context);
            return;
        }

        var traceId =
            Activity.Current?.TraceId.ToString() ??
            context.TraceIdentifier;

        var result = Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Service maintenance in progress",
            detail: "Financial writes are temporarily unavailable while controlled maintenance is active.",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "MAINTENANCE_MODE",
                ["correlationId"] = context.TraceIdentifier,
                ["traceId"] = traceId
            });

        await result.ExecuteAsync(context);
    }
}
