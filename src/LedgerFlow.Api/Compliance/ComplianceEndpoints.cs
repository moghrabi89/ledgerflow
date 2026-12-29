using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Compliance;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Compliance;

namespace LedgerFlow.Api.Compliance;

public static class ComplianceEndpoints
{
    private const string BasePath = "/api/v1/compliance";
    private const string ForbiddenCode = "COMPLIANCE_FORBIDDEN";

    public static void MapComplianceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(BasePath)
            .WithTags("Compliance")
            .RequireAuthorization();

        group.MapGet("/dashboard", GetDashboardAsync)
            .RequireAuthorization(PermissionKeys.ComplianceView)
            .WithName("GetComplianceDashboard")
            .Produces<ComplianceDashboardResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapGet("/dashboard/print-model", GetDashboardPrintModelAsync)
            .RequireAuthorization(PermissionKeys.ComplianceView)
            .WithName("GetComplianceDashboardPrintModel")
            .Produces<ComplianceExecutivePrintModelResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        group.MapGet("/seals", ListSealsAsync)
            .RequireAuthorization(PermissionKeys.AuditView)
            .WithName("ListAuditChainSeals")
            .Produces<IReadOnlyList<AuditChainSealResponse>>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapPost("/seals", SealAuditChainAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.AuditSeal)
            .WithName("SealAuditChain")
            .Produces<AuditChainSealResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapGet("/seals/verify", VerifyAuditChainAsync)
            .RequireAuthorization(PermissionKeys.AuditView)
            .WithName("VerifyAuditChain")
            .Produces<AuditChainVerificationResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapPost("/scans", RunComplianceScanAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ComplianceManage)
            .WithName("RunComplianceScan")
            .Produces<ComplianceScanSummaryResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapGet("/findings", ListFindingsAsync)
            .RequireAuthorization(PermissionKeys.ComplianceView)
            .WithName("ListComplianceFindings")
            .Produces<IReadOnlyList<ComplianceFindingResponse>>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapPost("/findings/{findingId:long}/acknowledge", AcknowledgeFindingAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ComplianceManage)
            .WithName("AcknowledgeComplianceFinding")
            .Produces<ComplianceFindingResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapPost("/findings/{findingId:long}/resolve", ResolveFindingAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ComplianceManage)
            .WithName("ResolveComplianceFinding")
            .Produces<ComplianceFindingResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapGet("/attestations", ListAttestationsAsync)
            .RequireAuthorization(PermissionKeys.ComplianceView)
            .WithName("ListComplianceAttestations")
            .Produces<IReadOnlyList<ComplianceAttestationResponse>>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapPost("/attestations", RecordAttestationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ComplianceAttest)
            .WithName("RecordComplianceAttestation")
            .Produces<ComplianceAttestationResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapPost("/attestations/{attestationId:long}/revoke", RevokeAttestationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ComplianceAttest)
            .WithName("RevokeComplianceAttestation")
            .Produces<ComplianceAttestationResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapGet("/evidence-packs", ListEvidencePacksAsync)
            .RequireAuthorization(PermissionKeys.AuditView)
            .WithName("ListAuditEvidencePacks")
            .Produces<IReadOnlyList<AuditEvidencePackSummaryResponse>>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapGet("/evidence-packs/{packId:long}", GetEvidencePackAsync)
            .RequireAuthorization(PermissionKeys.AuditView)
            .WithName("GetAuditEvidencePack")
            .Produces<AuditEvidencePackDetailResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapPost("/evidence-packs", GenerateEvidencePackAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.AuditExport)
            .WithName("GenerateAuditEvidencePack")
            .Produces<AuditEvidencePackDetailResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapGet("/evidence-packs/{packId:long}/verify", VerifyEvidencePackAsync)
            .RequireAuthorization(PermissionKeys.AuditView)
            .WithName("VerifyAuditEvidencePack")
            .Produces<AuditEvidencePackVerificationResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems();

        group.MapGet("/evidence-packs/{packId:long}/print-model", GetEvidencePackPrintModelAsync)
            .RequireAuthorization(PermissionKeys.AuditView)
            .WithName("GetAuditEvidencePackPrintModel")
            .Produces<ComplianceEvidencePackPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesComplianceProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static RouteHandlerBuilder ProducesComplianceProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> GetDashboardAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetDashboardAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GetDashboardPrintModelAsync(
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CompliancePrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseOutputPurpose(purpose, httpContext, out var outputPurpose, out var purposeProblem))
        {
            return purposeProblem!;
        }

        var result = await printModelService.ExecutiveSummaryAsync(
            actor,
            cancellationToken,
            outputPurpose);

        if (result.Status == CompliancePrintOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new ComplianceExecutivePrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.Dashboard),
                result.Value.OpenFindings.Select(ToResponse).ToArray(),
                result.Value.ActiveAttestations.Select(ToResponse).ToArray()));
        }

        return WritePrintFailure(httpContext, result);
    }

    private static async Task<IResult> ListSealsAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.ListSealsAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, seals => seals.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> SealAuditChainAsync(
        SealAuditChainRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var command = new SealAuditChainCommand(request.CommandId, request.Notes);
        var result = await service.SealAuditChainAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> VerifyAuditChainAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.VerifyAuditChainAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> RunComplianceScanAsync(
        RunComplianceScanRequest? request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var command = new RunComplianceScanCommand(
            request?.FromUtc,
            request?.ToUtc,
            request?.Notes);

        var result = await service.RunComplianceScanAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListFindingsAsync(
        string? category,
        string? severity,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        ComplianceFindingCategory? parsedCategory = null;
        if (!string.IsNullOrWhiteSpace(category))
        {
            if (!TryParseEnum(category, out ComplianceFindingCategory categoryValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    ComplianceIssueCodes.ValidationFailed,
                    "Invalid compliance finding category",
                    $"Compliance finding category '{category}' is invalid.");
            }

            parsedCategory = categoryValue;
        }

        ComplianceFindingSeverity? parsedSeverity = null;
        if (!string.IsNullOrWhiteSpace(severity))
        {
            if (!TryParseEnum(severity, out ComplianceFindingSeverity severityValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    ComplianceIssueCodes.ValidationFailed,
                    "Invalid compliance finding severity",
                    $"Compliance finding severity '{severity}' is invalid.");
            }

            parsedSeverity = severityValue;
        }

        ComplianceFindingStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out ComplianceFindingStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    ComplianceIssueCodes.ValidationFailed,
                    "Invalid compliance finding status",
                    $"Compliance finding status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        var query = new ComplianceFindingQuery(parsedCategory, parsedSeverity, parsedStatus);
        var result = await service.ListFindingsAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, findings => findings.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> AcknowledgeFindingAsync(
        long findingId,
        AcknowledgeComplianceFindingRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new AcknowledgeComplianceFindingCommand(request.Notes, rowVersion);
        var result = await service.AcknowledgeFindingAsync(actor, findingId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ResolveFindingAsync(
        long findingId,
        ResolveComplianceFindingRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new ResolveComplianceFindingCommand(
            request.ResolutionNotes ?? string.Empty,
            rowVersion);

        var result = await service.ResolveFindingAsync(actor, findingId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListAttestationsAsync(
        string? checkpointKey,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        ComplianceAttestationStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out ComplianceAttestationStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    ComplianceIssueCodes.ValidationFailed,
                    "Invalid compliance attestation status",
                    $"Compliance attestation status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        var query = new ComplianceAttestationQuery(
            string.IsNullOrWhiteSpace(checkpointKey) ? null : checkpointKey.Trim(),
            parsedStatus);

        var result = await service.ListAttestationsAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, attestations => attestations.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> RecordAttestationAsync(
        RecordComplianceAttestationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var command = new RecordComplianceAttestationCommand(
            CheckpointKey: request.CheckpointKey ?? string.Empty,
            ScopeDescription: request.ScopeDescription ?? string.Empty,
            AuthorityReference: request.AuthorityReference ?? string.Empty,
            AttestedBy: request.AttestedBy ?? string.Empty,
            AttestedOn: request.AttestedOn,
            ValidUntil: request.ValidUntil,
            IsExternalProfessionalSignOff: request.IsExternalProfessionalSignOff,
            ResidualRisks: request.ResidualRisks);

        var result = await service.RecordAttestationAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> RevokeAttestationAsync(
        long attestationId,
        RevokeComplianceAttestationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new RevokeComplianceAttestationCommand(
            request.RevocationReason ?? string.Empty,
            rowVersion);

        var result = await service.RevokeAttestationAsync(actor, attestationId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListEvidencePacksAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.ListEvidencePacksAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, packs => packs.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GetEvidencePackAsync(
        long packId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetEvidencePackAsync(actor, packId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GenerateEvidencePackAsync(
        GenerateAuditEvidencePackRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var command = new GenerateAuditEvidencePackCommand(
            CommandId: request.CommandId,
            FromUtc: request.FromUtc,
            ToUtc: request.ToUtc,
            FiscalYearId: request.FiscalYearId,
            Notes: request.Notes);

        var result = await service.GenerateEvidencePackAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> VerifyEvidencePackAsync(
        long packId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAuditComplianceService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.VerifyEvidencePackAsync(actor, packId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GetEvidencePackPrintModelAsync(
        long packId,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        CompliancePrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseOutputPurpose(purpose, httpContext, out var outputPurpose, out var purposeProblem))
        {
            return purposeProblem!;
        }

        var result = await printModelService.EvidencePackSummaryAsync(
            actor,
            packId,
            cancellationToken,
            outputPurpose);

        if (result.Status == CompliancePrintOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new ComplianceEvidencePackPrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.PackSummary),
                ToResponse(result.Value.Verification)));
        }

        return WritePrintFailure(httpContext, result);
    }

    private static IResult ToHttpResult<TSource, TResponse>(
        HttpContext httpContext,
        ComplianceResult<TSource> result,
        Func<TSource, TResponse> map)
    {
        if (result.Status == ComplianceOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(map(result.Value));
        }

        var primary = result.Issues.Count > 0 ? result.Issues[0] : null;
        var detail = result.Issues.Count > 1
            ? string.Join(" ", result.Issues.Select(issue => issue.Message))
            : primary?.Message;

        return result.Status switch
        {
            ComplianceOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                primary?.Code ?? ForbiddenCode,
                "Forbidden",
                detail ?? "The authenticated user is not permitted to perform this compliance operation."),
            ComplianceOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                primary?.Code ?? ComplianceIssueCodes.ResourceNotFound,
                "Compliance resource not found",
                detail ?? "The requested compliance resource was not found."),
            ComplianceOperationStatus.ValidationFailed => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                primary?.Code ?? ComplianceIssueCodes.ValidationFailed,
                "Compliance validation failed",
                detail ?? "The compliance request failed validation."),
            ComplianceOperationStatus.Conflict or
            ComplianceOperationStatus.ConcurrencyConflict => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status409Conflict,
                primary?.Code ?? (result.Status == ComplianceOperationStatus.ConcurrencyConflict
                    ? ComplianceIssueCodes.ConcurrencyConflict
                    : ComplianceIssueCodes.Conflict),
                "Compliance operation conflict",
                detail ?? "The compliance operation could not be completed due to a state or concurrency conflict."),
            _ => throw new InvalidOperationException("Unknown compliance operation result.")
        };
    }

    private static IResult WritePrintFailure<T>(
        HttpContext httpContext,
        CompliancePrintResult<T> result)
    {
        var issue = result.Issues.Count > 0 ? result.Issues[0] : null;

        return result.Status switch
        {
            CompliancePrintOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                ForbiddenCode,
                "Forbidden",
                "The authenticated user is not permitted to output this compliance document."),
            CompliancePrintOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                issue?.Code ?? ComplianceIssueCodes.ResourceNotFound,
                "Compliance resource not found",
                issue?.Message ?? "The requested compliance document was not found."),
            CompliancePrintOperationStatus.Conflict => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status409Conflict,
                issue?.Code ?? ComplianceIssueCodes.Conflict,
                "Compliance document not printable",
                issue?.Message ?? "The requested compliance document cannot be printed in its current state."),
            CompliancePrintOperationStatus.IntegrityFault => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status500InternalServerError,
                issue?.Code ?? CompliancePrintIssueCodes.CompanyProfileMissing,
                "Compliance output integrity fault",
                issue?.Message ?? "The compliance print model failed an integrity check."),
            _ => throw new InvalidOperationException("Unknown compliance print operation result.")
        };
    }

    private static bool TryParseOutputPurpose(
        string? purpose,
        HttpContext httpContext,
        out CompliancePrintOutputPurpose parsed,
        out IResult? problem)
    {
        parsed = CompliancePrintOutputPurpose.Print;
        problem = null;
        if (string.IsNullOrWhiteSpace(purpose))
        {
            return true;
        }

        if (TryParseEnum(purpose, out parsed))
        {
            return true;
        }

        problem = ApiProblemResults.Create(
            httpContext,
            StatusCodes.Status400BadRequest,
            ComplianceIssueCodes.ValidationFailed,
            "Invalid output purpose",
            $"Output purpose '{purpose}' is invalid. Allowed values are Print or Export.");
        return false;
    }

    private static bool TryDecodeRowVersion(
        string? rowVersionBase64,
        HttpContext httpContext,
        out byte[] rowVersion,
        out IResult? problem)
    {
        rowVersion = [];
        problem = null;
        if (string.IsNullOrWhiteSpace(rowVersionBase64))
        {
            problem = ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                ComplianceIssueCodes.ValidationFailed,
                "Missing row version",
                "RowVersionBase64 is required and must be a valid base64-encoded 8-byte token.");
            return false;
        }

        try
        {
            var decoded = Convert.FromBase64String(rowVersionBase64.Trim());
            if (decoded.Length != 8)
            {
                problem = ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    ComplianceIssueCodes.ValidationFailed,
                    "Invalid row version",
                    "RowVersionBase64 must decode to an 8-byte SQL Server rowversion token.");
                return false;
            }

            rowVersion = decoded;
            return true;
        }
        catch (FormatException)
        {
            problem = ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                ComplianceIssueCodes.ValidationFailed,
                "Invalid row version",
                "RowVersionBase64 is not a valid base64 string.");
            return false;
        }
    }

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
        TimeProvider timeProvider,
        out ComplianceActor actor)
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
        var correlationId = Guid.TryParse(httpContext.TraceIdentifier, out var parsedCorrelation)
            ? parsedCorrelation
            : Guid.NewGuid();
        var clientMachine = httpContext.Request.Headers["X-Client-Machine"].FirstOrDefault()
            ?? httpContext.Connection.RemoteIpAddress?.ToString();

        actor = new ComplianceActor(
            companyId,
            userId,
            permissions,
            correlationId,
            timeProvider.GetUtcNow(),
            clientMachine);
        return true;
    }

    private static bool TryPrintActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        out CompliancePrintActor actor)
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
        var correlationId = Guid.TryParse(httpContext.TraceIdentifier, out var parsedCorrelation)
            ? parsedCorrelation
            : Guid.NewGuid();

        actor = new CompliancePrintActor(
            companyId,
            userId,
            permissions,
            correlationId,
            timeProvider.GetUtcNow());
        return true;
    }

    private static AuditChainSealResponse ToResponse(AuditChainSealSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.SequenceNo,
            snapshot.FromAuditEventId,
            snapshot.ToAuditEventId,
            snapshot.EventCount,
            snapshot.PreviousSealHashSha256Hex,
            snapshot.ChainRootSha256Hex,
            snapshot.SealHashSha256Hex,
            snapshot.SealedByUserId,
            snapshot.SealedAtUtc,
            snapshot.Notes,
            snapshot.CommandId);

    private static AuditChainVerificationResponse ToResponse(AuditChainVerificationSnapshot snapshot) =>
        new(
            snapshot.CompanyId,
            snapshot.IsValid,
            snapshot.VerifiedSealCount,
            snapshot.TotalSealCount,
            snapshot.LatestSealedAuditEventId,
            snapshot.UnsealedAuditEventCount,
            snapshot.BrokenSequenceNo,
            snapshot.FailureReason,
            snapshot.VerifiedAtUtc);

    private static ComplianceFindingResponse ToResponse(ComplianceFindingSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.FindingCode,
            snapshot.Category.ToString(),
            snapshot.Severity.ToString(),
            snapshot.Status.ToString(),
            snapshot.SubjectType,
            snapshot.SubjectId,
            snapshot.Title,
            snapshot.Details,
            snapshot.FingerprintSha256Hex,
            snapshot.DetectedAtUtc,
            snapshot.DetectedByUserId,
            snapshot.AcknowledgedByUserId,
            snapshot.AcknowledgedAtUtc,
            snapshot.ResolutionNotes,
            snapshot.ResolvedByUserId,
            snapshot.ResolvedAtUtc,
            Convert.ToBase64String(snapshot.RowVersion));

    private static ComplianceScanSummaryResponse ToResponse(ComplianceScanSummarySnapshot snapshot) =>
        new(
            snapshot.CompanyId,
            snapshot.ScannedAtUtc,
            snapshot.NewFindingsCreated,
            snapshot.ExistingOpenFindingsMatched,
            snapshot.TotalOpenFindings,
            snapshot.CriticalOpenCount,
            snapshot.HighOpenCount,
            snapshot.WarningOpenCount,
            snapshot.InfoOpenCount,
            snapshot.Findings.Select(ToResponse).ToArray());

    private static ComplianceCheckpointStatusResponse ToResponse(ComplianceCheckpointStatusSnapshot snapshot) =>
        new(
            snapshot.CheckpointKey,
            snapshot.Title,
            snapshot.Readiness.ToString(),
            snapshot.IsActive,
            snapshot.ValidUntil,
            snapshot.AuthorityReference,
            snapshot.AttestedBy,
            snapshot.IsExternalProfessionalSignOff,
            snapshot.Summary);

    private static ComplianceDashboardResponse ToResponse(ComplianceDashboardSnapshot snapshot) =>
        new(
            snapshot.CompanyId,
            snapshot.GeneratedAtUtc,
            snapshot.EvaluationDate,
            snapshot.TotalAuditSeals,
            snapshot.LatestSealSequenceNo,
            snapshot.LatestSealedAtUtc,
            snapshot.UnsealedAuditEventCount,
            snapshot.OpenFindingsCount,
            snapshot.AcknowledgedFindingsCount,
            snapshot.ResolvedFindingsCount,
            snapshot.CriticalOpenFindingsCount,
            snapshot.HighOpenFindingsCount,
            snapshot.ActiveAttestationsCount,
            snapshot.ExpiringAttestationsCount,
            snapshot.ExpiredAttestationsCount,
            snapshot.ActiveRetentionPoliciesCount,
            snapshot.ActiveLegalHoldsCount,
            snapshot.EvidencePacksCount,
            snapshot.DocumentEvidenceVersionsCount,
            snapshot.Checkpoints.Select(ToResponse).ToArray());

    private static ComplianceAttestationResponse ToResponse(ComplianceAttestationSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.AttestationCode,
            snapshot.CheckpointKey,
            snapshot.ScopeDescription,
            snapshot.AuthorityReference,
            snapshot.AttestedBy,
            snapshot.AttestedOn,
            snapshot.ValidUntil,
            snapshot.Status.ToString(),
            snapshot.IsExternalProfessionalSignOff,
            snapshot.ResidualRisks,
            snapshot.RecordedByUserId,
            snapshot.RecordedAtUtc,
            snapshot.RevokedByUserId,
            snapshot.RevokedAtUtc,
            snapshot.RevocationReason,
            Convert.ToBase64String(snapshot.RowVersion));

    private static AuditEvidencePackSummaryResponse ToResponse(AuditEvidencePackSummarySnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.PackCode,
            snapshot.FiscalYearId,
            snapshot.FromUtc,
            snapshot.ToUtc,
            snapshot.AuditEventCount,
            snapshot.SealCount,
            snapshot.FindingCount,
            snapshot.DocumentEvidenceCount,
            snapshot.ManifestSha256Hex,
            snapshot.GeneratedByUserId,
            snapshot.GeneratedAtUtc,
            snapshot.Notes,
            snapshot.CommandId);

    private static AuditEvidencePackDetailResponse ToResponse(AuditEvidencePackDetailSnapshot snapshot) =>
        new(
            ToResponse(snapshot.Summary),
            snapshot.ManifestJson);

    private static AuditEvidencePackVerificationResponse ToResponse(AuditEvidencePackVerificationSnapshot snapshot) =>
        new(
            snapshot.PackId,
            snapshot.CompanyId,
            snapshot.PackCode,
            snapshot.IsManifestHashValid,
            snapshot.ExpectedManifestSha256Hex,
            snapshot.ComputedManifestSha256Hex,
            snapshot.VerifiedAtUtc,
            snapshot.FailureReason);

    private static CompliancePrintContextResponse ToResponse(CompliancePrintContext context) =>
        new(
            context.CompanyId,
            context.CompanyCode,
            context.CompanyNameEn,
            context.CompanyNameAr,
            context.BaseCurrencyCode,
            context.CurrencyScale,
            context.DocumentType,
            context.TitleEn,
            context.TitleAr,
            context.GeneratedAtUtc,
            context.GeneratedByUserId,
            context.IsOfficial,
            context.TaxRegistrationNo,
            context.NationalOrCompanyNo,
            context.ReportHeaderEn,
            context.ReportHeaderAr,
            context.ReportLogoAssetName);
}
