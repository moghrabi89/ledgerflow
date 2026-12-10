using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Documents;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts.Documents;
using LedgerFlow.Domain.Privacy;
using Microsoft.AspNetCore.Mvc;

namespace LedgerFlow.Api.Documents;

public static class DocumentEvidenceEndpoints
{
    private const string ExpectedHashHeader = "X-Content-SHA256";

    public static void MapDocumentEvidenceEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/v1/documents")
            .WithTags("Documents");

        group.MapGet("", ListAsync)
            .RequireAuthorization(PermissionKeys.DocumentsView)
            .WithName("ListDocumentEvidence");

        group.MapGet("/policy", GetPolicyAsync)
            .RequireAuthorization(PermissionKeys.DocumentsView)
            .WithName("GetDocumentEvidencePolicy");

        group.MapGet("/recovery/audit", RecoveryAuditAsync)
            .RequireAuthorization(PermissionKeys.DocumentsManage)
            .WithName("AuditDocumentEvidenceRecovery");

        group.MapGet("/{id:long}", GetAsync)
            .RequireAuthorization(PermissionKeys.DocumentsView)
            .WithName("GetDocumentEvidence");

        group.MapGet("/{id:long}/versions", ListVersionsAsync)
            .RequireAuthorization(PermissionKeys.DocumentsView)
            .WithName("ListDocumentEvidenceVersions");

        group.MapPost("", UploadAsync)
            .RequireAuthorization(PermissionKeys.DocumentsManage)
            .WithName("UploadDocumentEvidence");

        group.MapPost("/{id:long}/versions", AddVersionAsync)
            .RequireAuthorization(PermissionKeys.DocumentsManage)
            .WithName("AddDocumentEvidenceVersion");

        group.MapGet("/{id:long}/content", DownloadLatestAsync)
            .RequireAuthorization(PermissionKeys.DocumentsDownload)
            .WithName("DownloadLatestDocumentEvidence");

        group.MapGet("/{id:long}/versions/{versionNumber:int}/content", DownloadVersionAsync)
            .RequireAuthorization(PermissionKeys.DocumentsDownload)
            .WithName("DownloadDocumentEvidenceVersion");

        group.MapDelete("/{id:long}", DeleteAsync)
            .RequireAuthorization(PermissionKeys.DocumentsDelete)
            .WithName("DeleteDocumentEvidence");
    }

    private static async Task<IResult> GetPolicyAsync(
        string recordType,
        long recordId,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GetPolicyAsync(
            actor,
            recordType,
            recordId,
            cancellationToken);

        if (result.Status == DocumentEvidenceOperationStatus.Success &&
            result.Value is { } value)
        {
            return Results.Ok(new DocumentEvidencePolicyResponse(
                value.RecordType,
                value.RecordId,
                (byte)value.Classification,
                value.RetentionUntil));
        }

        if (result.Status == DocumentEvidenceOperationStatus.NotFound)
        {
            return Problem(
                context,
                404,
                "Document evidence policy not found",
                "DOCUMENT_POLICY_NOT_FOUND",
                result.Errors);
        }

        return MapFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> RecoveryAuditAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceRecoveryService recoveryService,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await recoveryService.AuditAsync(
            actor,
            cancellationToken);
        return ReadResult(
            context,
            result,
            value => Results.Ok(new DocumentEvidenceRecoveryAuditResponse(
                value.IsHealthy,
                value.ActiveExpectedCount,
                value.VerifiedActiveCount,
                value.MissingActiveCount,
                value.CorruptActiveCount,
                value.UnreadableActiveCount,
                value.OrphanBinaryCount,
                value.DeletionPendingBinaryCount,
                value.DeletedBinaryStillPresentCount,
                value.TemporaryArtifactCount)));
    }

    private static async Task<IResult> ListAsync(
        string recordType,
        long recordId,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListAsync(
            actor,
            recordType,
            recordId,
            cancellationToken);
        return ReadResult(
            context,
            result,
            rows => Results.Ok(rows.Select(ToResponse).ToArray()));
    }

    private static async Task<IResult> GetAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GetAsync(actor, id, cancellationToken);
        return ReadResult(context, result, row => Results.Ok(ToResponse(row)));
    }

    private static async Task<IResult> ListVersionsAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListVersionsAsync(actor, id, cancellationToken);
        return ReadResult(
            context,
            result,
            rows => Results.Ok(rows.Select(ToResponse).ToArray()));
    }

    private static async Task<IResult> UploadAsync(
        string recordType,
        long recordId,
        string documentType,
        string fileName,
        string? contentType,
        byte requestedClassification,
        int requestedRetentionDays,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (context.Request.ContentLength is not { } contentLength)
        {
            return ValidationFailed(
                context,
                ["Content-Length is required for controlled document uploads."]);
        }

        var effectiveContentType = string.IsNullOrWhiteSpace(contentType)
            ? context.Request.ContentType ?? "application/octet-stream"
            : contentType;

        var result = await service.CreateAsync(
            actor,
            new CreateDocumentEvidenceCommand(
                recordType,
                recordId,
                documentType,
                fileName,
                effectiveContentType,
                contentLength,
                context.Request.Body,
                (DataClassification)requestedClassification,
                requestedRetentionDays,
                ReadExpectedHash(context.Request)),
            cancellationToken);

        return WriteResult(
            context,
            result,
            value => Results.Created(
                $"/api/v1/documents/{value.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(value)));
    }

    private static async Task<IResult> AddVersionAsync(
        long id,
        string fileName,
        string? contentType,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (context.Request.ContentLength is not { } contentLength)
        {
            return ValidationFailed(
                context,
                ["Content-Length is required for controlled document uploads."]);
        }

        var effectiveContentType = string.IsNullOrWhiteSpace(contentType)
            ? context.Request.ContentType ?? "application/octet-stream"
            : contentType;

        var result = await service.AddVersionAsync(
            actor,
            new AddDocumentEvidenceVersionCommand(
                id,
                fileName,
                effectiveContentType,
                contentLength,
                context.Request.Body,
                ReadExpectedHash(context.Request)),
            cancellationToken);

        return WriteResult(
            context,
            result,
            value => Results.Ok(ToResponse(value)));
    }

    private static Task<IResult> DownloadLatestAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        DownloadAsync(
            id,
            null,
            principal,
            context,
            service,
            timeProvider,
            cancellationToken);

    private static Task<IResult> DownloadVersionAsync(
        long id,
        int versionNumber,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        DownloadAsync(
            id,
            versionNumber,
            principal,
            context,
            service,
            timeProvider,
            cancellationToken);

    private static async Task<IResult> DownloadAsync(
        long id,
        int? versionNumber,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.DownloadAsync(
            actor,
            id,
            versionNumber,
            cancellationToken);

        if (result.Status == DocumentEvidenceOperationStatus.Success &&
            result.Value is { } value)
        {
            return Results.File(
                value.Content,
                value.ContentType,
                value.FileName,
                enableRangeProcessing: false);
        }

        return MapFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> DeleteAsync(
        long id,
        [FromBody] DeleteDocumentEvidenceRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        DocumentEvidenceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(
                context,
                ["RowVersion must be a valid base64-encoded 8-byte SQL Server rowversion token."]);
        }

        var result = await service.DeleteAsync(
            actor,
            new DeleteDocumentEvidenceCommand(
                id,
                request.Reason,
                rowVersion),
            cancellationToken);

        return result.Status == DocumentEvidenceOperationStatus.Success
            ? Results.NoContent()
            : MapFailure(context, result.Status, result.Errors);
    }

    private static IResult ReadResult<T>(
        HttpContext context,
        DocumentEvidenceResult<T> result,
        Func<T, IResult> success)
    {
        if (result.Status == DocumentEvidenceOperationStatus.Success &&
            result.Value is not null)
        {
            return success(result.Value);
        }

        return MapFailure(context, result.Status, result.Errors);
    }

    private static IResult WriteResult<T>(
        HttpContext context,
        DocumentEvidenceResult<T> result,
        Func<T, IResult> success) =>
        ReadResult(context, result, success);

    private static IResult MapFailure(
        HttpContext context,
        DocumentEvidenceOperationStatus status,
        IReadOnlyList<string> errors) =>
        status switch
        {
            DocumentEvidenceOperationStatus.Forbidden =>
                Problem(context, 403, "Permission denied", "DOCUMENT_PERMISSION_DENIED", errors),
            DocumentEvidenceOperationStatus.NotFound =>
                Problem(context, 404, "Document evidence not found", "DOCUMENT_NOT_FOUND", errors),
            DocumentEvidenceOperationStatus.ValidationFailed =>
                ValidationFailed(context, errors),
            DocumentEvidenceOperationStatus.Conflict =>
                Problem(context, 409, "Document evidence conflict", "DOCUMENT_CONFLICT", errors),
            DocumentEvidenceOperationStatus.StorageFailure =>
                Problem(context, 503, "Document storage unavailable", "DOCUMENT_STORAGE_FAILURE", errors),
            DocumentEvidenceOperationStatus.IntegrityFault =>
                Problem(context, 409, "Document integrity failure", "DOCUMENT_INTEGRITY_FAULT", errors),
            DocumentEvidenceOperationStatus.MalwareDetected =>
                Problem(context, 422, "Document rejected", "DOCUMENT_MALWARE_DETECTED", errors),
            DocumentEvidenceOperationStatus.MalwareScannerUnavailable =>
                Problem(context, 503, "Malware scanner unavailable", "DOCUMENT_MALWARE_SCAN_UNAVAILABLE", errors),
            DocumentEvidenceOperationStatus.LegalHoldBlocked =>
                Problem(context, 409, "Deletion blocked", "DOCUMENT_LEGAL_HOLD_BLOCK", errors),
            DocumentEvidenceOperationStatus.RetentionBlocked =>
                Problem(context, 409, "Deletion blocked", "DOCUMENT_RETENTION_BLOCK", errors),
            DocumentEvidenceOperationStatus.GovernanceUnavailable =>
                Problem(context, 409, "Document governance unavailable", "DOCUMENT_GOVERNANCE_POLICY_UNAVAILABLE", errors),
            _ =>
                Problem(context, 500, "Document operation failed", "DOCUMENT_OPERATION_FAILED", errors)
        };

    private static DocumentEvidenceResponse ToResponse(
        DocumentEvidenceSnapshot value) =>
        new(
            value.Id,
            value.RecordType,
            value.RecordId,
            value.DocumentType,
            (byte)value.Classification,
            value.RetentionUntil,
            value.CurrentVersionNumber,
            ToResponse(value.LatestVersion),
            Convert.ToBase64String(value.RowVersion));

    private static DocumentEvidenceVersionResponse ToResponse(
        DocumentEvidenceVersionSnapshot value) =>
        new(
            value.Id,
            value.VersionNumber,
            value.FileName,
            value.ContentType,
            value.ContentLengthBytes,
            value.ContentHashSha256,
            value.MalwareScanEngine,
            value.MalwareScanSignatureVersion,
            value.MalwareScannedAtUtc,
            value.UploadedAtUtc);

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out DocumentEvidenceActor actor)
    {
        var userIdText = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var companyIdText = principal.FindFirstValue(LedgerFlowClaimTypes.CompanyId);
        if (!long.TryParse(userIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var userId) ||
            !long.TryParse(companyIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId))
        {
            actor = null!;
            return false;
        }

        actor = new(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(context),
            timeProvider.GetUtcNow().UtcDateTime);
        return true;
    }

    private static Guid CorrelationId(HttpContext context) =>
        Guid.TryParse(context.TraceIdentifier, out var parsed)
            ? parsed
            : Guid.NewGuid();

    private static string? ReadExpectedHash(HttpRequest request)
    {
        var value = request.Headers[ExpectedHashHeader].ToString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static bool TryDecodeRowVersion(
        string? value,
        out byte[] rowVersion)
    {
        try
        {
            rowVersion = Convert.FromBase64String(value ?? string.Empty);
            return rowVersion.Length == 8;
        }
        catch (FormatException)
        {
            rowVersion = [];
            return false;
        }
    }

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(
            context,
            401,
            "Authentication required",
            "AUTHENTICATION_REQUIRED",
            []);

    private static IResult ValidationFailed(
        HttpContext context,
        IReadOnlyList<string> errors) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Validation failed",
            detail: string.Join(" ", errors),
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "VALIDATION_FAILED",
                ["traceId"] = context.TraceIdentifier,
                ["errors"] = errors
            });

    private static IResult Problem(
        HttpContext context,
        int status,
        string title,
        string code,
        IReadOnlyList<string> errors) =>
        Results.Problem(
            statusCode: status,
            title: title,
            detail: errors.Count == 0 ? null : string.Join(" ", errors),
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["traceId"] = context.TraceIdentifier
            });
}
