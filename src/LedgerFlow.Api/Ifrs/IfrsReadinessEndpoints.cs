using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Ifrs;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Api.Ifrs;

public static class IfrsReadinessEndpoints
{
    private const string BasePath = "/api/v1/ifrs";

    public static void MapIfrsReadinessEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(BasePath)
            .WithTags("IFRS Readiness")
            .RequireAuthorization();

        group.MapGet("/workspace", GetWorkspaceSummaryAsync)
            .RequireAuthorization(PermissionKeys.IfrsView)
            .WithName("GetIfrsWorkspace")
            .Produces<IfrsWorkspaceSummaryResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapGet("/policies/resolve", ResolveEffectivePolicyAsync)
            .RequireAuthorization(PermissionKeys.IfrsView)
            .WithName("ResolveEffectiveAccountingPolicy")
            .Produces<AccountingPolicyVersionResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapGet("/mappings/{mappingVersionId:long}/completeness", EvaluateReportMappingCompletenessAsync)
            .RequireAuthorization(PermissionKeys.IfrsView)
            .WithName("EvaluateReportMappingCompleteness")
            .Produces<ReportMappingCompletenessResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapGet("/activation-gate", EvaluateProductionActivationGateAsync)
            .RequireAuthorization(PermissionKeys.IfrsView)
            .WithName("EvaluateIfrsProductionActivationGate")
            .Produces<ProductionActivationGateResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapPost("/policies", CreatePolicyVersionDraftAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.IfrsManagePolicies)
            .WithName("CreateAccountingPolicyVersion")
            .Produces<AccountingPolicyVersionResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapPut("/policies/{policyVersionId:long}", UpdatePolicyVersionDraftAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.IfrsManagePolicies)
            .WithName("UpdateAccountingPolicyVersion")
            .Produces<AccountingPolicyVersionResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapPost("/policies/{policyVersionId:long}/activate", ActivatePolicyVersionAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.IfrsActivate)
            .WithName("ActivateAccountingPolicyVersion")
            .Produces<AccountingPolicyVersionResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapPost("/mappings", CreateReportMappingVersionDraftAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.IfrsManageMappings)
            .WithName("CreateReportMappingVersion")
            .Produces<ReportMappingVersionResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapPost("/mappings/{mappingVersionId:long}/activate", ActivateReportMappingVersionAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.IfrsActivate)
            .WithName("ActivateReportMappingVersion")
            .Produces<ReportMappingVersionResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapPost("/authorities/verifications", RecordAuthorityVerificationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.IfrsActivate)
            .WithName("RecordIfrsAuthorityVerification")
            .Produces<IfrsAuthorityVerificationResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();

        group.MapPost("/ifrs18-assessments", SaveIfrs18ReadinessAssessmentAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.IfrsActivate)
            .WithName("SaveIfrs18ReadinessAssessment")
            .Produces<Ifrs18ReadinessAssessmentResponse>(StatusCodes.Status200OK)
            .ProducesIfrsProblems();
    }

    private static RouteHandlerBuilder ProducesIfrsProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> GetWorkspaceSummaryAsync(
        long? fiscalYearId,
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (fiscalYearId.HasValue && fiscalYearId.Value < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessService.InvalidCommandErrorCode,
                "Invalid fiscal year identifier",
                "The fiscalYearId query parameter must be a positive identifier when provided.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var summary = await service.GetWorkspaceSummaryAsync(
                    actor,
                    fiscalYearId,
                    asOfDate,
                    cancellationToken);
                return Results.Ok(ToResponse(summary));
            });
    }

    private static async Task<IResult> ResolveEffectivePolicyAsync(
        string? policyCode,
        string? entityProfile,
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (string.IsNullOrWhiteSpace(policyCode))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid policy code",
                "The policyCode query parameter is required.");
        }

        if (!TryParseEnum<IfrsEntityReportingProfile>(entityProfile, out var parsedProfile))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid entity reporting profile",
                $"Entity reporting profile '{entityProfile}' is invalid.");
        }

        if (!asOfDate.HasValue || asOfDate.Value == default)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid as-of date",
                "The asOfDate query parameter is required.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var resolved = await service.ResolveEffectivePolicyAsync(
                    actor,
                    policyCode.Trim(),
                    parsedProfile,
                    asOfDate.Value,
                    cancellationToken);

                if (resolved is null)
                {
                    return ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status404NotFound,
                        IfrsReadinessService.ResourceNotFoundErrorCode,
                        "Effective policy not found",
                        $"No effective accounting policy version was found for '{policyCode.Trim()}' ({parsedProfile}) on {asOfDate.Value:yyyy-MM-dd}.");
                }

                return Results.Ok(ToResponse(resolved));
            });
    }

    private static async Task<IResult> EvaluateReportMappingCompletenessAsync(
        long mappingVersionId,
        long? fiscalYearId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (mappingVersionId < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessService.InvalidCommandErrorCode,
                "Invalid report mapping version identifier",
                "The mappingVersionId route parameter must be a positive identifier.");
        }

        if (!fiscalYearId.HasValue || fiscalYearId.Value < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessService.InvalidCommandErrorCode,
                "Invalid fiscal year identifier",
                "The fiscalYearId query parameter is required and must be a positive identifier.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var result = await service.EvaluateReportMappingCompletenessAsync(
                    actor,
                    mappingVersionId,
                    fiscalYearId.Value,
                    cancellationToken);
                return Results.Ok(ToResponse(result));
            });
    }

    private static async Task<IResult> EvaluateProductionActivationGateAsync(
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
        TimeProvider? timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var evaluationDate = asOfDate ?? DateOnly.FromDateTime((timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        if (evaluationDate == default)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid as-of date",
                "The asOfDate query parameter must be a valid calendar date.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var gate = await service.EvaluateProductionActivationGateAsync(
                    actor,
                    evaluationDate,
                    cancellationToken);
                return Results.Ok(ToResponse(gate));
            });
    }

    private static async Task<IResult> CreatePolicyVersionDraftAsync(
        CreateAccountingPolicyVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<AccountingPolicyScope>(request.Scope, out var scope))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid accounting policy scope",
                $"Accounting policy scope '{request.Scope}' is invalid.");
        }

        if (!TryParseEnum<IfrsEntityReportingProfile>(request.EntityProfile, out var entityProfile))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid entity reporting profile",
                $"Entity reporting profile '{request.EntityProfile}' is invalid.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var policy = await service.CreatePolicyVersionDraftAsync(
                    actor,
                    new CreatePolicyVersionDraftCommand(
                        request.CommandId,
                        request.PolicyCode ?? string.Empty,
                        request.Title ?? string.Empty,
                        scope,
                        entityProfile,
                        request.StandardReference ?? string.Empty,
                        request.StandardVersion ?? string.Empty,
                        request.EffectiveFrom,
                        request.EffectiveTo,
                        request.ApprovedTreatment ?? string.Empty,
                        request.ReportMappingImpact ?? string.Empty,
                        request.ReviewerReference),
                    cancellationToken);
                return Results.Ok(ToResponse(policy));
            });
    }

    private static async Task<IResult> UpdatePolicyVersionDraftAsync(
        long policyVersionId,
        UpdateAccountingPolicyVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<AccountingPolicyScope>(request.Scope, out var scope))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid accounting policy scope",
                $"Accounting policy scope '{request.Scope}' is invalid.");
        }

        if (!TryParseEnum<IfrsEntityReportingProfile>(request.EntityProfile, out var entityProfile))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid entity reporting profile",
                $"Entity reporting profile '{request.EntityProfile}' is invalid.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var policy = await service.UpdatePolicyVersionDraftAsync(
                    actor,
                    new UpdatePolicyVersionDraftCommand(
                        policyVersionId,
                        request.CommandId,
                        request.RowVersion ?? string.Empty,
                        request.Title ?? string.Empty,
                        scope,
                        entityProfile,
                        request.StandardReference ?? string.Empty,
                        request.StandardVersion ?? string.Empty,
                        request.EffectiveFrom,
                        request.EffectiveTo,
                        request.ApprovedTreatment ?? string.Empty,
                        request.ReportMappingImpact ?? string.Empty,
                        request.ReviewerReference),
                    cancellationToken);
                return Results.Ok(ToResponse(policy));
            });
    }

    private static async Task<IResult> ActivatePolicyVersionAsync(
        long policyVersionId,
        ActivateAccountingPolicyVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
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
                var policy = await service.ActivatePolicyVersionAsync(
                    actor,
                    new ActivatePolicyVersionCommand(
                        policyVersionId,
                        request.CommandId,
                        request.RowVersion ?? string.Empty,
                        request.SupersedePriorActiveVersion,
                        request.ReviewerReference,
                        request.WorkflowApprovalRequestId),
                    cancellationToken);
                return Results.Ok(ToResponse(policy));
            });
    }

    private static async Task<IResult> CreateReportMappingVersionDraftAsync(
        CreateReportMappingVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<IfrsEntityReportingProfile>(request.EntityProfile, out var entityProfile))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid entity reporting profile",
                $"Entity reporting profile '{request.EntityProfile}' is invalid.");
        }

        var lines = new List<ReportMappingLineInput>(request.Lines?.Count ?? 0);
        if (request.Lines is not null)
        {
            foreach (var line in request.Lines)
            {
                if (!TryParseEnum<ReportStatementKind>(line.StatementKind, out var statementKind))
                {
                    return ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status400BadRequest,
                        IfrsReadinessRules.InvalidInputErrorCode,
                        "Invalid report statement kind",
                        $"Report statement kind '{line.StatementKind}' is invalid for line '{line.LineCode}'.");
                }

                if (!TryParseEnum<AccountClass>(line.ExpectedAccountClass, out var expectedAccountClass))
                {
                    return ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status400BadRequest,
                        IfrsReadinessRules.InvalidInputErrorCode,
                        "Invalid expected account class",
                        $"Expected account class '{line.ExpectedAccountClass}' is invalid for line '{line.LineCode}'.");
                }

                lines.Add(new ReportMappingLineInput(
                    line.LineCode ?? string.Empty,
                    statementKind,
                    line.SectionCode ?? string.Empty,
                    line.DisplayOrder,
                    line.NameEn ?? string.Empty,
                    line.NameAr,
                    expectedAccountClass,
                    line.IsContraAllowed,
                    line.LinkedPolicyCode));
            }
        }

        var accountMappings = (request.AccountMappings ?? [])
            .Select(item => new ReportAccountMappingInput(
                item.AccountId,
                item.LineCode ?? string.Empty))
            .ToArray();

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var mapping = await service.CreateReportMappingVersionDraftAsync(
                    actor,
                    new CreateReportMappingVersionDraftCommand(
                        request.CommandId,
                        request.MappingCode ?? string.Empty,
                        request.NameEn ?? string.Empty,
                        request.NameAr ?? string.Empty,
                        entityProfile,
                        request.EffectiveFrom,
                        request.EffectiveTo,
                        lines,
                        accountMappings,
                        request.ReviewerReference),
                    cancellationToken);
                return Results.Ok(ToResponse(mapping));
            });
    }

    private static async Task<IResult> ActivateReportMappingVersionAsync(
        long mappingVersionId,
        ActivateReportMappingVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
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
                var mapping = await service.ActivateReportMappingVersionAsync(
                    actor,
                    new ActivateReportMappingVersionCommand(
                        mappingVersionId,
                        request.FiscalYearId,
                        request.CommandId,
                        request.RowVersion ?? string.Empty,
                        request.SupersedePriorActiveVersion,
                        request.ReviewerReference,
                        request.WorkflowApprovalRequestId),
                    cancellationToken);
                return Results.Ok(ToResponse(mapping));
            });
    }

    private static async Task<IResult> RecordAuthorityVerificationAsync(
        RecordIfrsAuthorityVerificationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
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
                var verification = await service.RecordAuthorityVerificationAsync(
                    actor,
                    new RecordAuthorityVerificationCommand(
                        request.CommandId,
                        request.AuthorityCode ?? string.Empty,
                        request.SourceTitle ?? string.Empty,
                        request.SourceReference ?? string.Empty,
                        request.VerifiedAtUtc,
                        request.NextReviewDueDate,
                        request.HasConflict,
                        request.EvidenceReference ?? string.Empty,
                        request.PrIfrsApproved,
                        request.PrIfrsReviewerReference),
                    cancellationToken);
                return Results.Ok(ToResponse(verification));
            });
    }

    private static async Task<IResult> SaveIfrs18ReadinessAssessmentAsync(
        SaveIfrs18ReadinessAssessmentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IIfrsReadinessService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<IfrsEntityReportingProfile>(request.EntityProfile, out var entityProfile))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                "Invalid entity reporting profile",
                $"Entity reporting profile '{request.EntityProfile}' is invalid.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var assessment = await service.SaveIfrs18ReadinessAssessmentAsync(
                    actor,
                    new SaveIfrs18ReadinessAssessmentCommand(
                        request.FiscalYearId,
                        request.CommandId,
                        entityProfile,
                        request.PresentationStructureReviewed,
                        request.MpmInventoryReviewed,
                        request.MappingDeltaReviewed,
                        request.ComparativeImpactReviewed,
                        request.TransitionPlanReviewed,
                        request.ReviewerReference,
                        request.Notes,
                        request.RowVersion),
                    cancellationToken);
                return Results.Ok(ToResponse(assessment));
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
        catch (IfrsDomainException ex)
        {
            if (string.Equals(ex.ErrorCode, IfrsReadinessService.PermissionDeniedErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status403Forbidden,
                    ex.ErrorCode,
                    "Forbidden",
                    ex.Message);
            }

            if (string.Equals(ex.ErrorCode, IfrsReadinessService.ResourceNotFoundErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status404NotFound,
                    ex.ErrorCode,
                    "Resource not found",
                    ex.Message);
            }

            if (IsBadRequestErrorCode(ex.ErrorCode))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    ex.ErrorCode,
                    "Invalid IFRS readiness request",
                    ex.Message);
            }

            var isConflict = IsConflictErrorCode(ex.ErrorCode);
            return ApiProblemResults.Create(
                httpContext,
                isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                isConflict ? "IFRS readiness state conflict" : "IFRS readiness validation failed",
                ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                IfrsReadinessService.ResourceNotFoundErrorCode,
                "Resource not found",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                IfrsReadinessService.PermissionDeniedErrorCode,
                "Forbidden",
                ex.Message);
        }
    }

    private static bool IsBadRequestErrorCode(string errorCode) =>
        string.Equals(errorCode, IfrsReadinessService.InvalidCommandErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, IfrsReadinessRules.InvalidInputErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, IfrsReadinessRules.InvalidEffectiveDateRangeErrorCode, StringComparison.Ordinal);

    private static bool IsConflictErrorCode(string errorCode) =>
        string.Equals(errorCode, IfrsReadinessService.WorkflowApprovalRequiredErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, IfrsReadinessRules.OverlappingPolicyEffectiveRangeErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, IfrsReadinessRules.PolicyResolutionConflictErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, "IFRS_INVALID_STATE_TRANSITION", StringComparison.Ordinal) ||
        string.Equals(errorCode, "IFRS_MAPPING_INCOMPLETE", StringComparison.Ordinal) ||
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REUSE_MISMATCH", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        return Enum.TryParse(trimmed, ignoreCase: true, out parsed) && Enum.IsDefined(parsed);
    }

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        out IfrsReadinessActor actor)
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

        actor = new IfrsReadinessActor(userId, companyId, permissions, clientMachine);
        return true;
    }

    private static AccountingPolicyVersionResponse ToResponse(AccountingPolicyVersionDto dto) =>
        new(
            dto.Id,
            dto.CompanyId,
            dto.PolicyCode,
            dto.Title,
            dto.Scope.ToString(),
            dto.EntityProfile.ToString(),
            dto.StandardReference,
            dto.StandardVersion,
            dto.VersionNumber,
            dto.EffectiveFrom,
            dto.EffectiveTo,
            dto.ApprovedTreatment,
            dto.ReportMappingImpact,
            dto.ReviewerReference,
            dto.Status.ToString(),
            dto.WorkflowApprovalRequestId,
            dto.CreatedByUserId,
            dto.CreatedAtUtc,
            dto.ActivatedByUserId,
            dto.ActivatedAtUtc,
            dto.SupersededAtUtc,
            dto.RowVersion);

    private static ReportMappingLineResponse ToResponse(ReportMappingLineDto dto) =>
        new(
            dto.Id,
            dto.ReportMappingVersionId,
            dto.LineCode,
            dto.StatementKind.ToString(),
            dto.SectionCode,
            dto.DisplayOrder,
            dto.NameEn,
            dto.NameAr,
            dto.ExpectedAccountClass.ToString(),
            dto.IsContraAllowed,
            dto.LinkedPolicyCode);

    private static ReportAccountMappingResponse ToResponse(ReportAccountMappingDto dto) =>
        new(
            dto.Id,
            dto.ReportMappingVersionId,
            dto.ReportMappingLineId,
            dto.LineCode,
            dto.AccountId,
            dto.AccountCode,
            dto.AccountNameEn,
            dto.AccountClass.ToString(),
            dto.IsPostingAccount,
            dto.MappedByUserId,
            dto.MappedAtUtc);

    private static ReportMappingVersionResponse ToResponse(ReportMappingVersionDto dto) =>
        new(
            dto.Id,
            dto.CompanyId,
            dto.MappingCode,
            dto.NameEn,
            dto.NameAr,
            dto.EntityProfile.ToString(),
            dto.VersionNumber,
            dto.EffectiveFrom,
            dto.EffectiveTo,
            dto.Status.ToString(),
            dto.CompletenessSha256,
            dto.ReviewerReference,
            dto.WorkflowApprovalRequestId,
            dto.CreatedByUserId,
            dto.CreatedAtUtc,
            dto.ActivatedByUserId,
            dto.ActivatedAtUtc,
            dto.RowVersion,
            dto.Lines.Select(ToResponse).ToArray(),
            dto.AccountMappings.Select(ToResponse).ToArray());

    private static ReportMappingCompletenessResponse ToResponse(ReportMappingCompletenessResultDto dto) =>
        new(
            dto.ReportMappingVersionId,
            dto.MappingCode,
            dto.VersionNumber,
            dto.FiscalYearId,
            dto.FiscalYearCode,
            dto.FiscalYearStartDate,
            dto.FiscalYearEndDate,
            dto.IsComplete,
            dto.MappedAccountCount,
            dto.UnmappedNonZeroAccountCount,
            dto.DuplicateAccountCount,
            dto.TotalMappedDebit,
            dto.TotalMappedCredit,
            dto.ContentSha256,
            dto.Issues.Select(issue => new ReportMappingCompletenessIssueResponse(
                issue.Code,
                issue.AccountId,
                issue.AccountCode,
                issue.LineCode,
                issue.Message,
                issue.IsBlocker)).ToArray(),
            new Dictionary<string, decimal>(dto.LineSignedBalances, StringComparer.Ordinal));

    private static IfrsAuthorityVerificationResponse ToResponse(IfrsAuthorityVerificationDto dto) =>
        new(
            dto.Id,
            dto.CompanyId,
            dto.AuthorityCode,
            dto.SourceTitle,
            dto.SourceReference,
            dto.VerifiedAtUtc,
            dto.NextReviewDueDate,
            dto.HasConflict,
            dto.EvidenceReference,
            dto.PrIfrsApproved,
            dto.PrIfrsReviewerReference,
            dto.EvaluatedStatus.ToString(),
            dto.RecordedByUserId,
            dto.RecordedAtUtc);

    private static ProductionActivationGateResponse ToResponse(ProductionActivationGateDto dto) =>
        new(
            dto.EvaluationDate,
            dto.Status.ToString(),
            dto.HasPrIfrsSignOff,
            dto.PrIfrsReviewerReference,
            dto.HasActivePolicies,
            dto.HasCompleteActiveMapping,
            dto.StaleOrMissingAuthorities.ToArray(),
            dto.BlockingReasons.ToArray());

    private static Ifrs18ReadinessAssessmentResponse ToResponse(Ifrs18ReadinessAssessmentDto dto) =>
        new(
            dto.Id,
            dto.CompanyId,
            dto.FiscalYearId,
            dto.FiscalYearCode,
            dto.FiscalYearStartDate,
            dto.FiscalYearEndDate,
            dto.EntityProfile.ToString(),
            dto.Status.ToString(),
            dto.PresentationStructureReviewed,
            dto.MpmInventoryReviewed,
            dto.MappingDeltaReviewed,
            dto.ComparativeImpactReviewed,
            dto.TransitionPlanReviewed,
            dto.ReviewerReference,
            dto.Notes,
            dto.AssessedByUserId,
            dto.AssessedAtUtc,
            dto.RowVersion,
            new Ifrs18ReadinessEvaluationResponse(
                dto.Evaluation.IsIfrs18EffectiveForPeriod,
                dto.Evaluation.IsJscSupervisedProfile,
                dto.Evaluation.CompletedDimensions,
                dto.Evaluation.TotalDimensions,
                dto.Evaluation.RecommendedStatus.ToString(),
                dto.Evaluation.MissingItems.ToArray()));

    private static IfrsWorkspaceSummaryResponse ToResponse(IfrsWorkspaceSummaryDto dto) =>
        new(
            dto.CompanyId,
            dto.AsOfDate,
            dto.FiscalYearId,
            dto.FiscalYearCode,
            dto.LegalClaimDisclaimer,
            dto.Policies.Select(ToResponse).ToArray(),
            dto.ReportMappings.Select(ToResponse).ToArray(),
            dto.LatestAuthorityVerifications.Select(ToResponse).ToArray(),
            ToResponse(dto.ProductionActivationGate),
            dto.Ifrs18Assessment is null ? null : ToResponse(dto.Ifrs18Assessment));
}
