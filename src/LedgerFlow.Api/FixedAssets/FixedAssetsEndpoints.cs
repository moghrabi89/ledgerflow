using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.FixedAssets;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Api.FixedAssets;

public static class FixedAssetsEndpoints
{
    private const string BasePath = "/api/v1/fixed-assets";

    public static void MapFixedAssetsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(BasePath).WithTags("FixedAssets");

        group.MapGet("/categories", ListCategoriesAsync)
            .RequireAuthorization(PermissionKeys.FixedAssetsView)
            .WithName("ListFixedAssetCategories")
            .Produces<IReadOnlyList<AssetCategoryResponse>>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/categories", CreateCategoryAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsManage)
            .WithName("CreateFixedAssetCategory")
            .Produces<AssetCategoryResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapGet("/assets", ListAssetsAsync)
            .RequireAuthorization(PermissionKeys.FixedAssetsView)
            .WithName("ListFixedAssets")
            .Produces<IReadOnlyList<FixedAssetResponse>>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapGet("/assets/{assetId:long}", GetAssetAsync)
            .RequireAuthorization(PermissionKeys.FixedAssetsView)
            .WithName("GetFixedAsset")
            .Produces<FixedAssetResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/assets", CapitalizeAssetAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsManage)
            .WithName("CapitalizeFixedAsset")
            .Produces<FixedAssetResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/assets/{assetId:long}/reverse-capitalization", ReverseCapitalizationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsDispose)
            .WithName("ReverseFixedAssetCapitalization")
            .Produces<FixedAssetResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/assets/{assetId:long}/transfers", TransferAssetAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsManage)
            .WithName("TransferFixedAsset")
            .Produces<AssetTransferResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/assets/{assetId:long}/dispose", DisposeAssetAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsDispose)
            .WithName("DisposeFixedAsset")
            .Produces<AssetDisposalResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/assets/{assetId:long}/disposals/{disposalId:long}/reverse", ReverseDisposalAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsDispose)
            .WithName("ReverseFixedAssetDisposal")
            .Produces<AssetDisposalResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/assets/{assetId:long}/impair", ImpairAssetAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsDispose)
            .WithName("ImpairFixedAsset")
            .Produces<AssetImpairmentResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/depreciation-runs", RunPeriodDepreciationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsDepreciate)
            .WithName("RunFixedAssetDepreciation")
            .Produces<DepreciationRunResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapPost("/depreciation-runs/{runId:long}/reverse", ReverseDepreciationRunAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FixedAssetsDepreciate)
            .WithName("ReverseFixedAssetDepreciationRun")
            .Produces<DepreciationRunResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();

        group.MapGet("/register-report", GetRegisterReportAsync)
            .RequireAuthorization(PermissionKeys.FixedAssetsView)
            .WithName("GetFixedAssetRegisterReport")
            .Produces<FixedAssetRegisterReportResponse>(StatusCodes.Status200OK)
            .ProducesFixedAssetsProblems();
    }

    private static RouteHandlerBuilder ProducesFixedAssetsProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> ListCategoriesAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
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
                var categories = await service.ListCategoriesAsync(actor, cancellationToken);
                return Results.Ok(categories.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> CreateCategoryAsync(
        CreateAssetCategoryRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<DepreciationMethod>(request.DefaultDepreciationMethod, out var depreciationMethod))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                "FA_INVALID_DEPRECIATION_METHOD",
                "Invalid depreciation method",
                "The defaultDepreciationMethod field must be a supported method (StraightLine or DecliningBalance).");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.CreateCategoryAsync(
                    actor,
                    new CreateAssetCategoryCommand(
                        request.Code ?? string.Empty,
                        request.Name ?? string.Empty,
                        request.DefaultUsefulLifeMonths,
                        depreciationMethod,
                        request.DefaultDecliningBalanceRatePercent,
                        request.AssetCostAccountId,
                        request.AccumulatedDepreciationAccountId,
                        request.DepreciationExpenseAccountId,
                        request.DisposalGainAccountId,
                        request.DisposalLossAccountId,
                        request.ImpairmentLossAccountId),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> ListAssetsAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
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
                var assets = await service.ListAssetsAsync(actor, cancellationToken);
                return Results.Ok(assets.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> GetAssetAsync(
        long assetId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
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
                var asset = await service.GetAssetAsync(actor, assetId, cancellationToken);
                return asset is null
                    ? ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status404NotFound,
                        FixedAssetsService.AssetNotFoundErrorCode,
                        "Fixed asset not found",
                        $"Fixed asset {assetId} was not found.")
                    : Results.Ok(ToResponse(asset));
            });
    }

    private static async Task<IResult> CapitalizeAssetAsync(
        CapitalizeFixedAssetRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        DepreciationMethod? depreciationMethod = null;
        if (request.DepreciationMethod is not null)
        {
            if (!TryParseEnum<DepreciationMethod>(request.DepreciationMethod, out var parsedMethod))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    "FA_INVALID_DEPRECIATION_METHOD",
                    "Invalid depreciation method",
                    "The depreciationMethod field must be a supported method (StraightLine or DecliningBalance).");
            }

            depreciationMethod = parsedMethod;
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.CapitalizeAssetAsync(
                    actor,
                    new CapitalizeFixedAssetCommand(
                        request.CommandId,
                        request.AssetCode ?? string.Empty,
                        request.Name ?? string.Empty,
                        request.CategoryId,
                        request.ParentAssetId,
                        request.SerialNumber,
                        request.Location,
                        request.CustodianName,
                        request.BranchId,
                        request.DepartmentId,
                        request.CostCenterId,
                        request.ProjectId,
                        request.SupplierDocumentLineId,
                        request.AcquisitionDate,
                        request.InServiceDate,
                        request.CurrencyCode ?? string.Empty,
                        request.AcquisitionCostTransaction,
                        request.ExchangeRate,
                        request.SalvageValueBase,
                        request.UsefulLifeMonths,
                        depreciationMethod,
                        request.DecliningBalanceRatePercent,
                        request.OffsetAccountId,
                        request.Description ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> ReverseCapitalizationAsync(
        long assetId,
        ReverseFixedAssetEventRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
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
                var reversed = await service.ReverseCapitalizationAsync(
                    actor,
                    new ReverseCapitalizationCommand(
                        assetId,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(reversed));
            });
    }

    private static async Task<IResult> TransferAssetAsync(
        long assetId,
        TransferFixedAssetRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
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
                var transfer = await service.TransferAssetAsync(
                    actor,
                    new TransferFixedAssetCommand(
                        assetId,
                        request.TransferDate,
                        request.ToLocation,
                        request.ToCustodianName,
                        request.ToBranchId,
                        request.ToDepartmentId,
                        request.ToCostCenterId,
                        request.ToProjectId,
                        request.Notes ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(transfer));
            });
    }

    private static async Task<IResult> DisposeAssetAsync(
        long assetId,
        DisposeFixedAssetRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<AssetDisposalKind>(request.DisposalKind, out var disposalKind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                "FA_INVALID_DISPOSAL_KIND",
                "Invalid disposal kind",
                "The disposalKind field must be a supported kind (Sale, Scrapping, or Retirement).");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var disposal = await service.DisposeAssetAsync(
                    actor,
                    new DisposeFixedAssetCommand(
                        assetId,
                        request.CommandId,
                        request.DisposalDate,
                        disposalKind,
                        request.ProceedsBase,
                        request.ProceedsAccountId,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(disposal));
            });
    }

    private static async Task<IResult> ReverseDisposalAsync(
        long assetId,
        long disposalId,
        ReverseFixedAssetEventRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (assetId <= 0)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                FixedAssetsService.InvalidCommandErrorCode,
                "Invalid asset identifier",
                "The assetId route parameter must be positive.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var reversed = await service.ReverseDisposalAsync(
                    actor,
                    new ReverseDisposalCommand(
                        disposalId,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(reversed));
            });
    }

    private static async Task<IResult> ImpairAssetAsync(
        long assetId,
        ImpairFixedAssetRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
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
                var impairment = await service.ImpairAssetAsync(
                    actor,
                    new ImpairFixedAssetCommand(
                        assetId,
                        request.CommandId,
                        request.ImpairmentDate,
                        request.ImpairmentAmountBase,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(impairment));
            });
    }

    private static async Task<IResult> RunPeriodDepreciationAsync(
        RunPeriodDepreciationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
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
                var run = await service.RunPeriodDepreciationAsync(
                    actor,
                    new RunPeriodDepreciationCommand(
                        request.CommandId,
                        request.AccountingPeriodId,
                        request.RunDate,
                        request.Notes),
                    cancellationToken);
                return Results.Ok(ToResponse(run));
            });
    }

    private static async Task<IResult> ReverseDepreciationRunAsync(
        long runId,
        ReverseFixedAssetEventRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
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
                var reversed = await service.ReverseDepreciationRunAsync(
                    actor,
                    new ReverseDepreciationRunCommand(
                        runId,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(reversed));
            });
    }

    private static async Task<IResult> GetRegisterReportAsync(
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFixedAssetsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var effectiveDate = asOfDate ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var report = await service.GetRegisterReportAsync(
                    actor,
                    effectiveDate,
                    cancellationToken);
                return Results.Ok(ToResponse(report));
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
        errorCode.Contains("LIFO", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("BLOCKED", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("PERIOD_LOCKED", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return trimmed.All(char.IsAsciiLetter) &&
               Enum.TryParse(trimmed, ignoreCase: true, out parsed) &&
               Enum.IsDefined(parsed);
    }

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

    private static AssetCategoryResponse ToResponse(AssetCategoryView view) =>
        new(
            view.Id,
            view.CompanyId,
            view.Code,
            view.Name,
            view.DefaultUsefulLifeMonths,
            view.DefaultDepreciationMethod,
            view.DefaultDecliningBalanceRatePercent,
            view.AssetCostAccountId,
            view.AccumulatedDepreciationAccountId,
            view.DepreciationExpenseAccountId,
            view.DisposalGainAccountId,
            view.DisposalLossAccountId,
            view.ImpairmentLossAccountId,
            view.IsActive,
            view.RowVersion);

    private static FixedAssetResponse ToResponse(FixedAssetView view) =>
        new(
            view.Id,
            view.CompanyId,
            view.AssetCode,
            view.Name,
            view.CategoryId,
            view.ParentAssetId,
            view.SerialNumber,
            view.Location,
            view.CustodianName,
            view.BranchId,
            view.DepartmentId,
            view.CostCenterId,
            view.ProjectId,
            view.SupplierDocumentLineId,
            view.AcquisitionJournalEntryId,
            view.AcquisitionDate,
            view.InServiceDate,
            view.AcquisitionCurrencyCode,
            view.AcquisitionCostTransaction,
            view.AcquisitionExchangeRate,
            view.AcquisitionCostBase,
            view.SalvageValueBase,
            view.UsefulLifeMonths,
            view.DepreciationMethod,
            view.DecliningBalanceRatePercent,
            view.AccumulatedDepreciationBase,
            view.ImpairmentTotalBase,
            view.NetBookValueBase,
            view.DepreciationPeriodsPosted,
            view.Status,
            view.RowVersion);

    private static DepreciationRunResponse ToResponse(DepreciationRunView view) =>
        new(
            view.Id,
            view.RunNumber,
            view.AccountingPeriodId,
            view.RunDate,
            view.AssetCount,
            view.TotalDepreciationBase,
            view.JournalEntryId,
            view.Status,
            view.Lines.Select(line => new DepreciationRunLineResponse(
                line.Id,
                line.FixedAssetId,
                line.AssetCode,
                line.AssetName,
                line.DepreciationAmountBase,
                line.AccumulatedDepreciationAfterBase,
                line.NetBookValueAfterBase,
                line.WasProRata,
                line.WasCappedAtSalvage)).ToArray(),
            view.RowVersion);

    private static AssetTransferResponse ToResponse(AssetTransferView view) =>
        new(
            view.Id,
            view.FixedAssetId,
            view.TransferDate,
            view.FromLocation,
            view.ToLocation,
            view.FromCustodianName,
            view.ToCustodianName,
            view.FromBranchId,
            view.ToBranchId,
            view.FromDepartmentId,
            view.ToDepartmentId,
            view.FromCostCenterId,
            view.ToCostCenterId,
            view.FromProjectId,
            view.ToProjectId,
            view.Notes,
            view.CreatedAtUtc);

    private static AssetDisposalResponse ToResponse(AssetDisposalView view) =>
        new(
            view.Id,
            view.DisposalNumber,
            view.FixedAssetId,
            view.DisposalDate,
            view.DisposalKind,
            view.ProceedsBase,
            view.AcquisitionCostAtDisposalBase,
            view.AccumulatedDepreciationAtDisposalBase,
            view.NetBookValueAtDisposalBase,
            view.GainOrLossBase,
            view.JournalEntryId,
            view.Status,
            view.Reason,
            view.RowVersion);

    private static AssetImpairmentResponse ToResponse(AssetImpairmentView view) =>
        new(
            view.Id,
            view.ImpairmentNumber,
            view.FixedAssetId,
            view.ImpairmentDate,
            view.ImpairmentAmountBase,
            view.NetBookValueBeforeBase,
            view.NetBookValueAfterBase,
            view.JournalEntryId,
            view.Status,
            view.Reason,
            view.RowVersion);

    private static FixedAssetRegisterReportResponse ToResponse(FixedAssetRegisterReportView view) =>
        new(
            view.AsOfDate,
            view.BaseCurrencyCode,
            view.TotalAssetCount,
            view.ActiveAssetCount,
            view.SubledgerTotalCostBase,
            view.SubledgerTotalAccumulatedDepreciationBase,
            view.SubledgerTotalNetBookValueBase,
            view.GlAssetCostBalanceBase,
            view.GlAccumulatedDepreciationBalanceBase,
            view.CostDifferenceBase,
            view.AccumulatedDepreciationDifferenceBase,
            view.NetBookValueDifferenceBase,
            view.IsReconciled,
            view.Assets.Select(item => new AssetRegisterSummaryItemResponse(
                item.FixedAssetId,
                item.AssetCode,
                item.AssetName,
                item.CategoryCode,
                item.Status,
                item.InServiceDate,
                item.AcquisitionCostBase,
                item.AccumulatedDepreciationBase,
                item.ImpairmentTotalBase,
                item.NetBookValueBase,
                item.SalvageValueBase)).ToArray());
}
