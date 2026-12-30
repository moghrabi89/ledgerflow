using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.FixedAssets;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts.FixedAssets;
using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Api.FixedAssets;

public static class FixedAssetRevaluationEndpoints
{
    private const string BasePath = "/api/v1/fixed-assets";

    public static void MapFixedAssetRevaluationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(BasePath).WithTags("FixedAssets");

        group.MapGet("/revaluations", ListRevaluationsAsync)
            .RequireAuthorization(PermissionKeys.FixedAssetsView)
            .WithName("ListFixedAssetRevaluations")
            .Produces<IReadOnlyList<FixedAssetRevaluationResponse>>(StatusCodes.Status200OK)
            .ProducesRevaluationProblems();

        group.MapPost("/assets/{assetId:long}/revalue", RevalueAssetAsync)
            .RequireAuthorization(PermissionKeys.FixedAssetsManage)
            .WithName("RevalueFixedAsset")
            .Produces<FixedAssetRevaluationResponse>(StatusCodes.Status200OK)
            .ProducesRevaluationProblems();

        group.MapPost("/impairments/{impairmentId:long}/reverse", ReverseImpairmentAsync)
            .RequireAuthorization(PermissionKeys.FixedAssetsManage)
            .WithName("ReverseFixedAssetImpairment")
            .Produces<FixedAssetImpairmentReversalResponse>(StatusCodes.Status200OK)
            .ProducesRevaluationProblems();
    }

    private static RouteHandlerBuilder ProducesRevaluationProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> ListRevaluationsAsync(
        long? assetId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsRevaluationService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var revaluations = await service.ListRevaluationsAsync(actor, assetId, cancellationToken);
                return Results.Ok(revaluations.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> RevalueAssetAsync(
        long assetId,
        RevalueFixedAssetRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsRevaluationService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var summary = await service.RevalueAssetAsync(
                    actor,
                    new RevalueFixedAssetCommand(
                        assetId,
                        request.CommandId,
                        request.RevaluationDate,
                        request.FairValue,
                        request.RevaluationSurplusAccountId,
                        request.RevaluationPnlAccountId,
                        request.Notes,
                        request.RowVersion),
                    cancellationToken);
                return Results.Ok(ToResponse(summary));
            });
    }

    private static async Task<IResult> ReverseImpairmentAsync(
        long impairmentId,
        ReverseImpairmentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsRevaluationService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var summary = await service.ReverseImpairmentAsync(
                    actor,
                    new ReverseImpairmentCommand(
                        impairmentId,
                        request.CommandId,
                        request.ReversalDate,
                        request.RecoverableAmount,
                        request.UndepreciatedHistoricalCarryingCeiling,
                        request.ReversalGainAccountId,
                        request.Reason ?? string.Empty,
                        request.RowVersion),
                    cancellationToken);
                return Results.Ok(ToResponse(summary));
            });
    }

    private static async Task<IResult> ExecuteAsync(
        HttpContext httpContext,
        Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (FixedAssetDomainException ex)
        {
            if (string.Equals(ex.ErrorCode, FixedAssetsService.PermissionDeniedErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status403Forbidden,
                    ex.ErrorCode,
                    "Forbidden",
                    ex.Message);
            }

            if (IsNotFoundErrorCode(ex.ErrorCode))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status404NotFound,
                    ex.ErrorCode,
                    "Fixed assets resource not found",
                    ex.Message);
            }

            var isConflict = IsConflictErrorCode(ex.ErrorCode);
            return ApiProblemResults.Create(
                httpContext,
                isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                isConflict ? "Fixed assets state conflict" : "Fixed assets validation failed",
                ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                "FA_RESOURCE_NOT_FOUND",
                "Resource not found",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                FixedAssetsService.PermissionDeniedErrorCode,
                "Forbidden",
                ex.Message);
        }
    }

    private static bool IsNotFoundErrorCode(string errorCode) =>
        string.Equals(errorCode, FixedAssetsService.AssetNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, FixedAssetsRevaluationService.ImpairmentNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, FixedAssetsService.CompanyNotFoundErrorCode, StringComparison.Ordinal);

    private static bool IsConflictErrorCode(string errorCode) =>
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("DUPLICATE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("ALREADY_", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IMMUTABLE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("STATE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REUSE_MISMATCH", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("NOT_ACTIVE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("NOT_POSTED", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("PERIOD_LOCKED", StringComparison.OrdinalIgnoreCase);

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        out FixedAssetActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        var permissions = new HashSet<string>(
            principal.FindAll(LedgerFlowClaimTypes.Permission).Select(claim => claim.Value),
            StringComparer.Ordinal);
        var clientMachine = httpContext.Request.Headers["X-Client-Machine"].FirstOrDefault()
            ?? httpContext.Connection.RemoteIpAddress?.ToString();

        actor = new FixedAssetActor(userId, companyId, permissions, clientMachine);
        return true;
    }

    private static FixedAssetRevaluationResponse ToResponse(FixedAssetRevaluationSummary summary) =>
        new(
            summary.Id,
            summary.CompanyId,
            summary.FixedAssetId,
            summary.AssetCode,
            summary.RevaluationNo,
            summary.RevaluationDate,
            summary.PreviousCarryingAmount,
            summary.FairValue,
            summary.OciDelta,
            summary.PnlDelta,
            summary.NewRevaluationSurplus,
            summary.NewPriorRevaluationLossInPnl,
            summary.RevaluationSurplusAccountId,
            summary.RevaluationPnlAccountId,
            summary.JournalEntryId,
            summary.Status,
            summary.Notes,
            summary.CreatedAtUtc,
            summary.RowVersion);

    private static FixedAssetImpairmentReversalResponse ToResponse(FixedAssetImpairmentReversalSummary summary) =>
        new(
            summary.ImpairmentId,
            summary.CompanyId,
            summary.FixedAssetId,
            summary.AssetCode,
            summary.ImpairmentNumber,
            summary.ReversalDate,
            summary.PreviousCarryingAmount,
            summary.RecoverableAmount,
            summary.UndepreciatedHistoricalCarryingCeiling,
            summary.ReversalAmount,
            summary.NewCarryingAmount,
            summary.RemainingImpairmentBalance,
            summary.ReversalJournalEntryId,
            summary.ReversalGainAccountId,
            summary.Status,
            summary.Reason,
            summary.ReversedAtUtc,
            summary.RowVersion);
}
