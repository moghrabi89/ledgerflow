using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.FinancialCommands;

public static class FinancialCommandEndpoints
{
    public static void MapFinancialCommandEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/commands/{commandId:guid}", GetAsync)
            .WithTags("Commands")
            .WithName("FinancialCommandOutcome")
            .Produces<FinancialCommandOutcomeResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> GetAsync(
        Guid commandId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FinancialCommandService service,
        CancellationToken cancellationToken)
    {
        if (!TryIdentity(principal, out var companyId, out var userId))
        {
            return Problem(
                httpContext,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var result = await service.GetAsync(companyId, userId, commandId, cancellationToken);
        if (result.Status == FinancialCommandLookupStatus.NotFound)
        {
            return Problem(
                httpContext,
                StatusCodes.Status404NotFound,
                "COMMAND_OUTCOME_NOT_FOUND",
                "Command outcome not found",
                "No durable financial-command outcome is available to the authenticated user.");
        }

        if (result.Status == FinancialCommandLookupStatus.Incomplete)
        {
            return Problem(
                httpContext,
                StatusCodes.Status409Conflict,
                "COMMAND_OUTCOME_INCOMPLETE",
                "Command outcome incomplete",
                "The command exists but its durable successful outcome is not available.");
        }

        var command = result.Command
            ?? throw new InvalidOperationException("Successful command lookup did not return a command.");
        using var document = JsonDocument.Parse(
            command.ResultPayloadJson
            ?? throw new InvalidOperationException("Successful command lookup did not return an outcome payload."));

        return Results.Ok(new FinancialCommandOutcomeResponse(
            command.CommandId,
            command.CommandType,
            "Succeeded",
            command.TargetEntityType,
            command.TargetEntityId,
            document.RootElement.Clone(),
            command.CompletedAtUtc
            ?? throw new InvalidOperationException("Successful command lookup did not return completion time.")));
    }

    private static bool TryIdentity(
        ClaimsPrincipal principal,
        out long companyId,
        out long userId)
    {
        companyId = 0;
        userId = 0;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out companyId) &&
               long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out userId);
    }

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail) =>
        Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["correlationId"] = context.TraceIdentifier,
                ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
            });
}
