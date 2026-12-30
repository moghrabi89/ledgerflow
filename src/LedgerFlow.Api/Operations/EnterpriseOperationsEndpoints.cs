using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Operations;

namespace LedgerFlow.Api.Operations;

public static class EnterpriseOperationsEndpoints
{
    private const string BasePath = "/api/v1/operations";
    private const string ForbiddenCode = "OPERATIONS_FORBIDDEN";

    public static void MapEnterpriseOperationsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(BasePath)
            .WithTags("Operations")
            .RequireAuthorization();

        group.MapGet("/health-capacity", GetHealthCapacityAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("GetOperationalHealthCapacity")
            .Produces<EnterpriseHealthCapacityResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapGet("/health-capacity/print-model", GetHealthCapacityPrintModelAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("GetOperationalHealthCapacityPrintModel")
            .Produces<OperationsReadinessSummaryPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        group.MapGet("/releases", ListReleasesAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("ListOperationalReleases")
            .Produces<IReadOnlyList<OperationalReleaseHistoryItemResponse>>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapGet("/rehearsals", ListRehearsalsAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("ListOperationalRehearsals")
            .Produces<IReadOnlyList<OperationalRehearsalRunResponse>>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapGet("/rehearsals/{rehearsalId:long}", GetRehearsalAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("GetOperationalRehearsal")
            .Produces<OperationalRehearsalRunResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapGet("/rehearsals/{rehearsalId:long}/print-model", GetRehearsalPrintModelAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("GetOperationalRehearsalPrintModel")
            .Produces<OperationsRehearsalCertificatePrintModelResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        group.MapPost("/rehearsals", RecordRehearsalAsync)
            .RequireAuthorization(PermissionKeys.OperationsManage)
            .WithName("RecordOperationalRehearsal")
            .Produces<OperationalRehearsalRunResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapGet("/sla-policies", ListSlaPoliciesAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("ListOperationalSlaPolicies")
            .Produces<IReadOnlyList<OperationalSlaPolicyResponse>>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapPost("/sla-policies", UpsertSlaPolicyAsync)
            .RequireAuthorization(PermissionKeys.OperationsManage)
            .WithName("UpsertOperationalSlaPolicy")
            .Produces<OperationalSlaPolicyResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapPost("/sla-policies/{policyId:long}/archive", ArchiveSlaPolicyAsync)
            .RequireAuthorization(PermissionKeys.OperationsManage)
            .WithName("ArchiveOperationalSlaPolicy")
            .Produces<OperationalSlaPolicyResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapGet("/diagnostics-bundles", ListDiagnosticsBundlesAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("ListOperationalDiagnosticsBundles")
            .Produces<IReadOnlyList<OperationalDiagnosticsBundleSummaryResponse>>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapGet("/diagnostics-bundles/{bundleId:long}", GetDiagnosticsBundleAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("GetOperationalDiagnosticsBundle")
            .Produces<OperationalDiagnosticsBundleDetailResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapGet("/diagnostics-bundles/{bundleId:long}/verify", VerifyDiagnosticsBundleAsync)
            .RequireAuthorization(PermissionKeys.OperationsView)
            .WithName("VerifyOperationalDiagnosticsBundle")
            .Produces<OperationalDiagnosticsBundleVerificationResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();

        group.MapPost("/diagnostics-bundles", GenerateDiagnosticsBundleAsync)
            .RequireAuthorization(PermissionKeys.OperationsDiagnosticsExport)
            .WithName("GenerateOperationalDiagnosticsBundle")
            .Produces<OperationalDiagnosticsBundleDetailResponse>(StatusCodes.Status200OK)
            .ProducesOperationsProblems();
    }

    private static RouteHandlerBuilder ProducesOperationsProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> GetHealthCapacityAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetHealthCapacityAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GetHealthCapacityPrintModelAsync(
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        OperationsPrintModelService printModelService,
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

        var result = await printModelService.ReadinessSummaryAsync(
            actor,
            cancellationToken,
            outputPurpose);

        if (result.Status == OperationsPrintOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new OperationsReadinessSummaryPrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.HealthCapacity),
                result.Value.RecentReleases.Select(ToResponse).ToArray()));
        }

        return WritePrintFailure(httpContext, result);
    }

    private static async Task<IResult> ListReleasesAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.ListReleaseHistoryAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, releases => releases.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> ListRehearsalsAsync(
        string? kind,
        string? outcome,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        OperationalRehearsalKind? parsedKind = null;
        if (!string.IsNullOrWhiteSpace(kind))
        {
            if (!TryParseEnum(kind, out OperationalRehearsalKind kindValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    OperationsIssueCodes.ValidationFailed,
                    "Invalid rehearsal kind",
                    $"Rehearsal kind '{kind}' is invalid.");
            }

            parsedKind = kindValue;
        }

        OperationalRehearsalOutcome? parsedOutcome = null;
        if (!string.IsNullOrWhiteSpace(outcome))
        {
            if (!TryParseEnum(outcome, out OperationalRehearsalOutcome outcomeValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    OperationsIssueCodes.ValidationFailed,
                    "Invalid rehearsal outcome",
                    $"Rehearsal outcome '{outcome}' is invalid.");
            }

            parsedOutcome = outcomeValue;
        }

        var query = new OperationalRehearsalQuery(parsedKind, parsedOutcome);
        var result = await service.ListRehearsalsAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, rehearsals => rehearsals.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GetRehearsalAsync(
        long rehearsalId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetRehearsalAsync(actor, rehearsalId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GetRehearsalPrintModelAsync(
        long rehearsalId,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        OperationsPrintModelService printModelService,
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

        if (rehearsalId <= 0)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                OperationsIssueCodes.ValidationFailed,
                "Invalid rehearsal ID",
                "RehearsalId must be positive.");
        }

        var result = await printModelService.RehearsalCertificateAsync(
            actor,
            rehearsalId,
            cancellationToken,
            outputPurpose);

        if (result.Status == OperationsPrintOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new OperationsRehearsalCertificatePrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.Rehearsal)));
        }

        return WritePrintFailure(httpContext, result);
    }

    private static async Task<IResult> RecordRehearsalAsync(
        RecordOperationalRehearsalRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(request.Kind, out OperationalRehearsalKind kind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                OperationsIssueCodes.ValidationFailed,
                "Invalid rehearsal kind",
                $"Rehearsal kind '{request.Kind}' is invalid. Allowed values are BackupRestore, UpgradeRollback, DeploymentCutover, or DisasterRecoveryDrill.");
        }

        var command = new RecordOperationalRehearsalCommand(
            CommandId: request.CommandId,
            Kind: kind,
            ApplicationVersion: request.ApplicationVersion ?? string.Empty,
            SchemaVersion: request.SchemaVersion ?? string.Empty,
            GitCommitSha: request.GitCommitSha ?? string.Empty,
            ArtifactSha256: request.ArtifactSha256 ?? string.Empty,
            MeasuredRpoSeconds: request.MeasuredRpoSeconds,
            MeasuredRtoSeconds: request.MeasuredRtoSeconds,
            IntegrityIssueCount: request.IntegrityIssueCount,
            TrialBalanceDiff: request.TrialBalanceDiff,
            ArReconciliationDiff: request.ArReconciliationDiff,
            ApReconciliationDiff: request.ApReconciliationDiff,
            DocumentRecoveryPassed: request.DocumentRecoveryPassed,
            PrivacyReconciliationPassed: request.PrivacyReconciliationPassed,
            Notes: request.Notes);

        var result = await service.RecordRehearsalAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListSlaPoliciesAsync(
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        OperationalSlaPolicyStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out OperationalSlaPolicyStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    OperationsIssueCodes.ValidationFailed,
                    "Invalid SLA policy status",
                    $"SLA policy status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        var query = new OperationalSlaPolicyQuery(parsedStatus);
        var result = await service.ListSlaPoliciesAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, policies => policies.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> UpsertSlaPolicyAsync(
        UpsertOperationalSlaPolicyRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        byte[]? expectedRowVersion = null;
        if (!string.IsNullOrWhiteSpace(request.ExpectedRowVersionBase64) &&
            !TryDecodeRowVersion(request.ExpectedRowVersionBase64, httpContext, out expectedRowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new UpsertOperationalSlaPolicyCommand(
            CommandId: request.CommandId,
            PolicyCode: request.PolicyCode ?? string.Empty,
            TargetRpoSeconds: request.TargetRpoSeconds,
            TargetRtoSeconds: request.TargetRtoSeconds,
            MaxBackupAgeHours: request.MaxBackupAgeHours,
            RehearsalCadenceDays: request.RehearsalCadenceDays,
            MaxDatabaseSizeMb: request.MaxDatabaseSizeMb,
            MaxOutboxBacklogCount: request.MaxOutboxBacklogCount,
            Notes: request.Notes,
            ExpectedRowVersion: expectedRowVersion);

        var result = await service.UpsertSlaPolicyAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ArchiveSlaPolicyAsync(
        long policyId,
        ArchiveOperationalSlaPolicyRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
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

        var command = new ArchiveOperationalSlaPolicyCommand(rowVersion, request.Notes);
        var result = await service.ArchiveSlaPolicyAsync(actor, policyId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListDiagnosticsBundlesAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.ListDiagnosticsBundlesAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, bundles => bundles.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GetDiagnosticsBundleAsync(
        long bundleId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetDiagnosticsBundleAsync(actor, bundleId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> VerifyDiagnosticsBundleAsync(
        long bundleId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.VerifyDiagnosticsBundleAsync(actor, bundleId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GenerateDiagnosticsBundleAsync(
        GenerateOperationalDiagnosticsBundleRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IEnterpriseOperationsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var command = new GenerateOperationalDiagnosticsBundleCommand(
            CommandId: request.CommandId,
            Notes: request.Notes);

        var result = await service.GenerateDiagnosticsBundleAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static IResult ToHttpResult<TSource, TResponse>(
        HttpContext httpContext,
        OperationsResult<TSource> result,
        Func<TSource, TResponse> map)
    {
        if (result.Status == OperationsOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(map(result.Value));
        }

        return ToFailureResult(httpContext, result.Status, result.Issues);
    }

    private static IResult ToFailureResult(
        HttpContext httpContext,
        OperationsOperationStatus status,
        IReadOnlyList<OperationsIssue> issues)
    {
        var primary = issues.Count > 0 ? issues[0] : null;
        var detail = issues.Count > 1
            ? string.Join(" ", issues.Select(issue => issue.Message))
            : primary?.Message;

        return status switch
        {
            OperationsOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                primary?.Code ?? ForbiddenCode,
                "Forbidden",
                detail ?? "The authenticated user is not permitted to perform this enterprise operations action."),
            OperationsOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                primary?.Code ?? OperationsIssueCodes.ResourceNotFound,
                "Operations resource not found",
                detail ?? "The requested operations resource was not found."),
            OperationsOperationStatus.ValidationFailed => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                primary?.Code ?? OperationsIssueCodes.ValidationFailed,
                "Operations validation failed",
                detail ?? "The enterprise operations request failed validation."),
            OperationsOperationStatus.Conflict or
            OperationsOperationStatus.ConcurrencyConflict => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status409Conflict,
                primary?.Code ?? (status == OperationsOperationStatus.ConcurrencyConflict
                    ? OperationsIssueCodes.ConcurrencyConflict
                    : OperationsIssueCodes.Conflict),
                "Operations conflict",
                detail ?? "The enterprise operations action could not be completed due to a state or concurrency conflict."),
            _ => throw new InvalidOperationException("Unknown enterprise operations result.")
        };
    }

    private static IResult WritePrintFailure<T>(
        HttpContext httpContext,
        OperationsPrintResult<T> result)
    {
        var issue = result.Issues.Count > 0 ? result.Issues[0] : null;

        return result.Status switch
        {
            OperationsPrintOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                ForbiddenCode,
                "Forbidden",
                "The authenticated user is not permitted to output this operations document."),
            OperationsPrintOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                issue?.Code ?? OperationsIssueCodes.ResourceNotFound,
                "Operations resource not found",
                issue?.Message ?? "The requested operations document was not found."),
            OperationsPrintOperationStatus.Conflict => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status409Conflict,
                issue?.Code ?? OperationsIssueCodes.Conflict,
                "Operations document not printable",
                issue?.Message ?? "The requested operations document cannot be printed in its current state."),
            OperationsPrintOperationStatus.IntegrityFault => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status500InternalServerError,
                issue?.Code ?? OperationsPrintIssueCodes.CompanyProfileMissing,
                "Operations output integrity fault",
                issue?.Message ?? "The operations print model failed an integrity check."),
            _ => throw new InvalidOperationException("Unknown operations print operation result.")
        };
    }

    private static bool TryParseOutputPurpose(
        string? purpose,
        HttpContext httpContext,
        out OperationsPrintOutputPurpose parsed,
        out IResult? problem)
    {
        parsed = OperationsPrintOutputPurpose.Print;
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
            OperationsIssueCodes.ValidationFailed,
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
                OperationsIssueCodes.ValidationFailed,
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
                    OperationsIssueCodes.ValidationFailed,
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
                OperationsIssueCodes.ValidationFailed,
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
        out OperationsActor actor)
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

        actor = new OperationsActor(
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
        out OperationsPrintActor actor)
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

        actor = new OperationsPrintActor(
            companyId,
            userId,
            permissions,
            correlationId,
            timeProvider.GetUtcNow());
        return true;
    }

    private static OperationalReleaseHistoryItemResponse ToResponse(OperationalReleaseHistoryItem item) =>
        new(
            item.Id,
            item.CompanyId,
            item.ApplicationVersion,
            item.ApiVersion,
            item.SchemaVersion,
            item.GitCommitSha,
            item.ArtifactSha256Hex,
            item.InstalledAtUtc,
            item.InstalledByUserId,
            item.OperatorNotes);

    private static OperationalRehearsalRunResponse ToResponse(OperationalRehearsalRunSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.RunCode,
            snapshot.Kind.ToString(),
            snapshot.Outcome.ToString(),
            snapshot.ApplicationVersion,
            snapshot.SchemaVersion,
            snapshot.GitCommitSha,
            snapshot.ArtifactSha256,
            snapshot.MeasuredRpoSeconds,
            snapshot.MeasuredRtoSeconds,
            snapshot.IntegrityIssueCount,
            snapshot.TrialBalanceDiff,
            snapshot.ArReconciliationDiff,
            snapshot.ApReconciliationDiff,
            snapshot.DocumentRecoveryPassed,
            snapshot.PrivacyReconciliationPassed,
            snapshot.EvidenceJson,
            snapshot.EvidenceSha256Hex,
            snapshot.Notes,
            snapshot.RecordedByUserId,
            snapshot.RecordedAtUtc,
            snapshot.CommandId);

    private static OperationalSlaPolicyResponse ToResponse(OperationalSlaPolicySnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.PolicyCode,
            snapshot.Status.ToString(),
            snapshot.TargetRpoSeconds,
            snapshot.TargetRtoSeconds,
            snapshot.MaxBackupAgeHours,
            snapshot.RehearsalCadenceDays,
            snapshot.MaxDatabaseSizeMb,
            snapshot.MaxOutboxBacklogCount,
            snapshot.Notes,
            snapshot.CreatedByUserId,
            snapshot.CreatedAtUtc,
            snapshot.UpdatedByUserId,
            snapshot.UpdatedAtUtc,
            snapshot.CommandId,
            Convert.ToBase64String(snapshot.RowVersion));

    private static EnterpriseHealthCapacityResponse ToResponse(EnterpriseHealthCapacitySnapshot snapshot) =>
        new(
            snapshot.CompanyId,
            snapshot.DatabaseReachable,
            snapshot.SchemaCompatible,
            snapshot.ExpectedSchemaVersion,
            snapshot.AppliedSchemaVersion,
            snapshot.MaintenanceModeEnabled,
            snapshot.DatabaseSizeMb,
            snapshot.IntegrityIssueCount,
            snapshot.PendingOutboxCount,
            snapshot.FailedOutboxCount,
            snapshot.LatestAuditSealSequenceNo,
            snapshot.LatestAuditSealUtc,
            snapshot.LatestRelease is null ? null : ToResponse(snapshot.LatestRelease),
            snapshot.ActiveSlaPolicy is null ? null : ToResponse(snapshot.ActiveSlaPolicy),
            snapshot.LastPassedRehearsalAgeDays,
            snapshot.LastMeasuredRpoSeconds,
            snapshot.LastMeasuredRtoSeconds,
            snapshot.ComplianceStatus.ToString(),
            snapshot.ComplianceFindings,
            snapshot.ProductionDeploymentClaim,
            snapshot.DisclaimerEn,
            snapshot.DisclaimerAr,
            snapshot.GeneratedAtUtc);

    private static OperationalDiagnosticsBundleSummaryResponse ToResponse(
        OperationalDiagnosticsBundleSummarySnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.BundleCode,
            snapshot.ApplicationVersion,
            snapshot.SchemaVersion,
            snapshot.GitCommitSha,
            snapshot.ComplianceStatus.ToString(),
            snapshot.ManifestSha256Hex,
            snapshot.Notes,
            snapshot.GeneratedByUserId,
            snapshot.GeneratedAtUtc,
            snapshot.CommandId);

    private static OperationalDiagnosticsBundleDetailResponse ToResponse(
        OperationalDiagnosticsBundleDetailSnapshot snapshot) =>
        new(
            ToResponse(snapshot.Summary),
            snapshot.ManifestJson);

    private static OperationalDiagnosticsBundleVerificationResponse ToResponse(
        OperationalDiagnosticsBundleVerificationSnapshot snapshot) =>
        new(
            snapshot.BundleId,
            snapshot.CompanyId,
            snapshot.BundleCode,
            snapshot.IsManifestHashValid,
            snapshot.ExpectedManifestSha256Hex,
            snapshot.ComputedManifestSha256Hex,
            snapshot.VerifiedAtUtc,
            snapshot.FailureReason);

    private static OperationsPrintContextResponse ToResponse(OperationsPrintContext context) =>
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
            context.ProductionDeploymentClaim,
            context.DisclaimerEn,
            context.DisclaimerAr,
            context.TaxRegistrationNo,
            context.NationalOrCompanyNo,
            context.ReportHeaderEn,
            context.ReportHeaderAr,
            context.ReportLogoAssetName);
}
