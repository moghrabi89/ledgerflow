using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using Microsoft.AspNetCore.RateLimiting;

namespace LedgerFlow.Api.Integrations;

public static class IntegrationEndpoints
{
    public static void MapIntegrationEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup("/api/v1/integrations")
            .WithTags("Integrations");

        group.MapGet(
                "/status/{systemKey}",
                GetStatusAsync)
            .RequireAuthorization(PermissionKeys.SettingsManage)
            .WithName("GetIntegrationStatus")
            .Produces<IntegrationRuntimeStatusResponse>(
                StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet(
                "/outbox/{outboxMessageId:long}",
                GetOutboxAsync)
            .RequireAuthorization(PermissionKeys.SettingsManage)
            .WithName("GetIntegrationOutbox")
            .Produces<IntegrationOutboxResponse>(
                StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost(
                "/outbox/{outboxMessageId:long}/execute",
                ExecuteOutboxAsync)
            .RequireAuthorization(PermissionKeys.SettingsManage)
            .WithName("ExecuteIntegrationOutbox")
            .Produces<IntegrationExecutionResponse>(
                StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost(
                "/webhooks/{systemKey}",
                ReceiveWebhookAsync)
            .RequireAuthorization(
                IntegrationWebhookAuthenticationDefaults.Policy)
            .RequireRateLimiting(
                SecurityRateLimitPolicies.IntegrationWebhook)
            .WithName("ReceiveIntegrationWebhook")
            .Produces<IntegrationWebhookReceiptResponse>(
                StatusCodes.Status202Accepted)
            .Produces<IntegrationWebhookReceiptResponse>(
                StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    private static Task<IResult> GetStatusAsync(
        string systemKey,
        ClaimsPrincipal principal,
        HttpContext context,
        IntegrationOperationsService service,
        IntegrationRuntimeEnvironmentContext runtimeEnvironment)
    {
        if (!TryActor(
                principal,
                out var actor))
        {
            return Task.FromResult<IResult>(
                Problem(
                    context,
                    StatusCodes.Status401Unauthorized,
                    "AUTHENTICATION_REQUIRED",
                    "Authentication required",
                    "A valid bearer credential is required."));
        }

        var result = service.GetStatus(
            actor,
            systemKey,
            runtimeEnvironment.Environment);

        return Task.FromResult(
            result.Status switch
            {
                IntegrationOperationStatus.Succeeded
                    when result.Value is not null =>
                    Results.Ok(
                        ToStatusResponse(
                            result.Value)),
                IntegrationOperationStatus.Forbidden =>
                    Problem(
                        context,
                        StatusCodes.Status403Forbidden,
                        result.FailureCode ??
                            "INTEGRATION_PERMISSION_DENIED",
                        "Permission denied",
                        "The authenticated user is not permitted to administer integrations."),
                IntegrationOperationStatus.NotFound =>
                    Problem(
                        context,
                        StatusCodes.Status404NotFound,
                        result.FailureCode ??
                            "INTEGRATION_NOT_CONFIGURED",
                        "Integration not configured",
                        "No integration runtime configuration exists for the requested system."),
                IntegrationOperationStatus.ValidationFailed =>
                    Problem(
                        context,
                        StatusCodes.Status400BadRequest,
                        result.FailureCode ??
                            "INTEGRATION_CONFIGURATION_INVALID",
                        "Integration configuration invalid",
                        "The integration runtime configuration is invalid."),
                _ => throw new InvalidOperationException(
                    "Unknown integration status result.")
            });
    }

    private static async Task<IResult> GetOutboxAsync(
        long outboxMessageId,
        ClaimsPrincipal principal,
        HttpContext context,
        IntegrationOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(
                principal,
                out var actor))
        {
            return Problem(
                context,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var result = await service.GetOutboxAsync(
            actor,
            outboxMessageId,
            cancellationToken);

        return result.Status switch
        {
            IntegrationOperationStatus.Succeeded
                when result.Value is not null =>
                Results.Ok(
                    ToOutboxResponse(
                        result.Value)),
            IntegrationOperationStatus.Forbidden =>
                Problem(
                    context,
                    StatusCodes.Status403Forbidden,
                    result.FailureCode ??
                        "INTEGRATION_PERMISSION_DENIED",
                    "Permission denied",
                    "The authenticated user is not permitted to view integration operations."),
            IntegrationOperationStatus.NotFound =>
                Problem(
                    context,
                    StatusCodes.Status404NotFound,
                    result.FailureCode ??
                        "INTEGRATION_OUTBOX_NOT_FOUND",
                    "Integration outbox item not found",
                    "The requested integration outbox item was not found."),
            _ => throw new InvalidOperationException(
                "Unknown integration outbox read result.")
        };
    }

    private static async Task<IResult> ExecuteOutboxAsync(
        long outboxMessageId,
        ClaimsPrincipal principal,
        HttpContext context,
        IntegrationOperationsService service,
        IntegrationRuntimeEnvironmentContext runtimeEnvironment,
        CancellationToken cancellationToken)
    {
        if (!TryActor(
                principal,
                out var actor))
        {
            return Problem(
                context,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var result = await service.ExecuteOutboxAsync(
            actor,
            outboxMessageId,
            runtimeEnvironment.Environment,
            cancellationToken);

        return result.Status switch
        {
            IntegrationOperationStatus.Succeeded
                when result.Value is not null =>
                Results.Ok(
                    new IntegrationExecutionResponse(
                        result.Value.Status.ToString(),
                        result.Value.OutboxMessageId,
                        result.Value.AttemptNumber,
                        result.Value.FailureKind?.ToString(),
                        result.Value.FailureCode,
                        result.Value.NextAttemptAtUtc)),
            IntegrationOperationStatus.Forbidden =>
                Problem(
                    context,
                    StatusCodes.Status403Forbidden,
                    result.FailureCode ??
                        "INTEGRATION_PERMISSION_DENIED",
                    "Permission denied",
                    "The authenticated user is not permitted to execute integration operations."),
            IntegrationOperationStatus.NotFound =>
                Problem(
                    context,
                    StatusCodes.Status404NotFound,
                    result.FailureCode ??
                        "INTEGRATION_OUTBOX_NOT_FOUND",
                    "Integration outbox item not found",
                    "The requested integration outbox item was not found."),
            IntegrationOperationStatus.NotConfigured =>
                Problem(
                    context,
                    StatusCodes.Status409Conflict,
                    result.FailureCode ??
                        "INTEGRATION_NOT_CONFIGURED",
                    "Integration not configured",
                    "The integration cannot execute until its server-side runtime configuration is complete."),
            IntegrationOperationStatus.Conflict =>
                Problem(
                    context,
                    StatusCodes.Status409Conflict,
                    result.FailureCode ??
                        "INTEGRATION_OUTBOX_NOT_EXECUTABLE",
                    "Integration outbox item not executable",
                    "The requested integration outbox item cannot execute in its current state."),
            IntegrationOperationStatus.ValidationFailed =>
                Problem(
                    context,
                    StatusCodes.Status400BadRequest,
                    result.FailureCode ??
                        "INTEGRATION_CONFIGURATION_INVALID",
                    "Integration configuration invalid",
                    "The integration runtime configuration is invalid."),
            _ => throw new InvalidOperationException(
                "Unknown integration execution result.")
        };
    }

    private static async Task<IResult> ReceiveWebhookAsync(
        HttpContext context,
        IntegrationWebhookReceiverService receiver,
        CancellationToken cancellationToken)
    {
        if (!context.Items.TryGetValue(
                IntegrationWebhookAuthenticationDefaults.ContextItemKey,
                out var item) ||
            item is not IntegrationValidatedWebhook webhook)
        {
            return Problem(
                context,
                StatusCodes.Status401Unauthorized,
                "INTEGRATION_WEBHOOK_AUTHENTICATION_FAILED",
                "Webhook authentication failed",
                "The integration webhook authentication proof is invalid or expired.");
        }

        var correlationId =
            Guid.TryParse(
                context.TraceIdentifier,
                out var parsed)
                ? parsed
                : Guid.NewGuid();

        var result = await receiver.ReceiveAsync(
            webhook,
            correlationId,
            cancellationToken);

        return result.Status switch
        {
            IntegrationWebhookReceiveStatus.Accepted =>
                Results.Json(
                    new IntegrationWebhookReceiptResponse(
                        "Accepted",
                        false,
                        correlationId),
                    statusCode:
                        StatusCodes.Status202Accepted),
            IntegrationWebhookReceiveStatus.Duplicate =>
                Results.Ok(
                    new IntegrationWebhookReceiptResponse(
                        "Duplicate",
                        true,
                        correlationId)),
            IntegrationWebhookReceiveStatus.Rejected =>
                Problem(
                    context,
                    StatusCodes.Status400BadRequest,
                    result.FailureCode ??
                        "INTEGRATION_WEBHOOK_INVALID",
                    "Webhook rejected",
                    "The integration webhook failed validation."),
            _ => throw new InvalidOperationException(
                "Unknown integration webhook result.")
        };
    }

    private static IntegrationRuntimeStatusResponse ToStatusResponse(
        IntegrationRuntimeStatusSnapshot snapshot) =>
        new(
            snapshot.SystemKey,
            snapshot.Environment.ToString(),
            snapshot.EndpointConfigured,
            snapshot.BaseUri?.ToString(),
            snapshot.TimeoutSeconds,
            snapshot.CredentialConfigured,
            snapshot.ConnectorRegistered,
            snapshot.ConnectorContractVersion?.ToString(),
            snapshot.WebhookConfigured,
            snapshot.WebhookContractVersion?.ToString(),
            snapshot.WebhookMaxPayloadBytes,
            snapshot.WebhookAllowedClockSkewSeconds);

    private static IntegrationOutboxResponse ToOutboxResponse(
        IntegrationOutboxSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.SystemKey,
            snapshot.Operation,
            snapshot.CorrelationId,
            snapshot.ContractVersion.ToString(),
            snapshot.Status,
            snapshot.AttemptCount,
            snapshot.MaxAttempts,
            snapshot.NextAttemptAtUtc,
            snapshot.RemoteAcknowledged,
            snapshot.RemoteExternalId,
            snapshot.LastFailureCode,
            snapshot.CreatedAtUtc,
            snapshot.LastAttemptAtUtc,
            snapshot.CompletedAtUtc,
            snapshot.DeadLetteredAtUtc);

    private static bool TryActor(
        ClaimsPrincipal principal,
        out IntegrationOperationsActor actor)
    {
        var companyValue = principal.FindFirst(
            LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(
            ClaimTypes.NameIdentifier)?.Value;

        if (long.TryParse(
                companyValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var companyId) &&
            long.TryParse(
                userValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var userId))
        {
            actor = new IntegrationOperationsActor(
                companyId,
                userId,
                principal.FindAll(
                        LedgerFlowClaimTypes.Permission)
                    .Select(claim => claim.Value));
            return true;
        }

        actor = null!;
        return false;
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
            extensions:
                new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["traceId"] =
                        context.TraceIdentifier
                });
}
