using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts.Privacy;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Api.Privacy;

public static class PrivacyGovernanceAdministrationEndpoints
{
    public static void MapPrivacyGovernanceAdministrationEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/v1/privacy/governance")
            .WithTags("Privacy");

        group.MapGet("/retention-policies", ListRetentionPoliciesAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceView)
            .WithName("ListPrivacyRetentionPolicies");
        group.MapPost("/retention-policies", CreateRetentionPolicyAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("CreatePrivacyRetentionPolicy");

        group.MapPost("/legal-holds", PlaceLegalHoldAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("PlacePrivacyLegalHold");
        group.MapPost("/legal-holds/{id:long}/release", ReleaseLegalHoldAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("ReleasePrivacyLegalHold");

        group.MapGet("/notices", ListNoticeVersionsAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceView)
            .WithName("ListPrivacyNoticeVersions");
        group.MapPost("/notices", CreateNoticeVersionAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("CreatePrivacyNoticeVersion");

        group.MapGet("/processing-activities", ListProcessingActivitiesAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceView)
            .WithName("ListPrivacyProcessingActivities");
        group.MapPost("/processing-activities", CreateProcessingActivityAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("CreatePrivacyProcessingActivity");

        group.MapGet("/consents", ListConsentsAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceView)
            .WithName("ListPrivacyConsents");
        group.MapPost("/consents", GrantConsentAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("GrantPrivacyConsent");
        group.MapPost("/consents/{id:long}/withdraw", WithdrawConsentAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("WithdrawPrivacyConsent");
    }

    private static async Task<IResult> ListRetentionPoliciesAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListRetentionPoliciesAsync(actor, cancellationToken);
        return ReadListResult(context, result, value => value.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> CreateRetentionPolicyAsync(
        CreatePrivacyRetentionPolicyRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CreateRetentionPolicyAsync(
            actor,
            new CreatePrivacyRetentionPolicyCommand(
                request.PolicyKey,
                (DataClassification)request.MinimumClassification,
                request.EffectiveFrom,
                request.EffectiveTo,
                request.RetentionDays),
            cancellationToken);

        return WriteResult(
            context,
            result,
            value => Results.Created(
                $"/api/v1/privacy/governance/retention-policies/{value.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(value)));
    }

    private static async Task<IResult> PlaceLegalHoldAsync(
        PlacePrivacyLegalHoldRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.PlaceLegalHoldAsync(
            actor,
            new PlacePrivacyLegalHoldCommand(
                request.PrivacyGovernedRecordId,
                request.HoldKey,
                request.Reason),
            cancellationToken);

        return WriteResult(
            context,
            result,
            value => Results.Created(
                $"/api/v1/privacy/governance/legal-holds/{value.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(value)));
    }

    private static async Task<IResult> ReleaseLegalHoldAsync(
        long id,
        ReleasePrivacyLegalHoldRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(context, ["RowVersion must be a valid 8-byte Base64 token."]);
        }

        var result = await service.ReleaseLegalHoldAsync(
            actor,
            id,
            request.Reason,
            rowVersion,
            cancellationToken);

        return WriteResult(context, result, value => Results.Ok(ToResponse(value)));
    }

    private static async Task<IResult> ListNoticeVersionsAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListNoticeVersionsAsync(actor, cancellationToken);
        return ReadListResult(context, result, value => value.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> CreateNoticeVersionAsync(
        CreatePrivacyNoticeVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CreateNoticeVersionAsync(
            actor,
            new CreatePrivacyNoticeVersionCommand(
                request.NoticeKey,
                request.Version,
                request.ContentHashSha256,
                request.EffectiveFrom,
                request.EffectiveTo),
            cancellationToken);

        return WriteResult(
            context,
            result,
            value => Results.Created(
                $"/api/v1/privacy/governance/notices/{value.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(value)));
    }

    private static async Task<IResult> ListProcessingActivitiesAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListProcessingActivitiesAsync(actor, cancellationToken);
        return ReadListResult(context, result, value => value.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> CreateProcessingActivityAsync(
        CreatePrivacyProcessingActivityRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CreateProcessingActivityAsync(
            actor,
            new CreatePrivacyProcessingActivityCommand(
                request.ActivityKey,
                request.ActivityName,
                request.Purpose,
                request.LegalBasisKey,
                request.DataCategorySummary,
                request.DataSubjectCategorySummary,
                request.RecipientSummary,
                request.CrossBorderTransfer,
                request.TransferDestinationSummary,
                request.SecurityMeasureSummary,
                (DataClassification)request.Classification,
                request.RetentionPolicyId,
                request.PrivacyNoticeVersionId,
                request.ConsentRequired,
                request.ControllerName,
                request.ControllerContactReference,
                request.ProcessorName,
                request.ProcessorContactReference,
                request.DpoName,
                request.DpoContactReference,
                (PrivacyProcessingRiskLevel)request.RiskLevel,
                (PrivacyDpiaStatus)request.DpiaStatus,
                request.DpiaReference,
                request.EffectiveFrom,
                request.EffectiveTo),
            cancellationToken);

        return WriteResult(
            context,
            result,
            value => Results.Created(
                $"/api/v1/privacy/governance/processing-activities/{value.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(value)));
    }

    private static async Task<IResult> ListConsentsAsync(
        string subjectType,
        long subjectId,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListConsentsAsync(
            actor,
            subjectType,
            subjectId,
            cancellationToken);

        return ReadListResult(context, result, value => value.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GrantConsentAsync(
        GrantPrivacyConsentRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GrantConsentAsync(
            actor,
            new GrantPrivacyConsentCommand(
                request.ProcessingActivityId,
                request.PrivacyNoticeVersionId,
                request.SubjectType,
                request.SubjectId,
                request.EvidenceReference),
            cancellationToken);

        return WriteResult(
            context,
            result,
            value => Results.Created(
                $"/api/v1/privacy/governance/consents/{value.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(value)));
    }

    private static async Task<IResult> WithdrawConsentAsync(
        long id,
        WithdrawPrivacyConsentRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyGovernanceAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(context, ["RowVersion must be a valid 8-byte Base64 token."]);
        }

        var result = await service.WithdrawConsentAsync(
            actor,
            id,
            request.Reason,
            rowVersion,
            cancellationToken);

        return WriteResult(context, result, value => Results.Ok(ToResponse(value)));
    }

    private static IResult ReadListResult<T, TResponse>(
        HttpContext context,
        PrivacyGovernanceResult<IReadOnlyList<T>> result,
        Func<IReadOnlyList<T>, TResponse> map) =>
        result.Status switch
        {
            PrivacyGovernanceOperationStatus.Success when result.Value is not null =>
                Results.Ok(map(result.Value)),
            PrivacyGovernanceOperationStatus.Forbidden => PermissionDenied(context),
            PrivacyGovernanceOperationStatus.ValidationFailed =>
                ValidationFailed(context, result.Errors),
            _ => throw new InvalidOperationException("Unknown privacy governance read result.")
        };

    private static IResult WriteResult<T>(
        HttpContext context,
        PrivacyGovernanceResult<T> result,
        Func<T, IResult> success) =>
        result.Status switch
        {
            PrivacyGovernanceOperationStatus.Success when result.Value is not null =>
                success(result.Value),
            PrivacyGovernanceOperationStatus.Forbidden => PermissionDenied(context),
            PrivacyGovernanceOperationStatus.NotFound => NotFound(context),
            PrivacyGovernanceOperationStatus.ValidationFailed =>
                ValidationFailed(context, result.Errors),
            PrivacyGovernanceOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "CONCURRENCY_CONFLICT",
                "Concurrency conflict",
                "The privacy-governance record changed after it was loaded. Reload it and retry."),
            PrivacyGovernanceOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "PRIVACY_GOVERNANCE_CONFLICT",
                "Privacy governance conflict",
                string.Join(" ", result.Errors)),
            _ => throw new InvalidOperationException("Unknown privacy governance write result.")
        };

    private static PrivacyRetentionPolicyResponse ToResponse(
        PrivacyRetentionPolicySnapshot value) =>
        new(
            value.Id,
            value.PolicyKey,
            (byte)value.MinimumClassification,
            value.EffectiveFrom,
            value.EffectiveTo,
            value.RetentionDays,
            value.IsActive,
            Convert.ToBase64String(value.RowVersion));

    private static PrivacyLegalHoldResponse ToResponse(PrivacyLegalHoldSnapshot value) =>
        new(
            value.Id,
            value.PrivacyGovernedRecordId,
            value.HoldKey,
            value.Reason,
            value.PlacedAtUtc,
            value.ReleasedAtUtc,
            value.ReleaseReason,
            Convert.ToBase64String(value.RowVersion));

    private static PrivacyNoticeVersionResponse ToResponse(
        PrivacyNoticeVersionSnapshot value) =>
        new(
            value.Id,
            value.NoticeKey,
            value.Version,
            value.ContentHashSha256,
            value.PublishedAtUtc,
            value.EffectiveFrom,
            value.EffectiveTo,
            Convert.ToBase64String(value.RowVersion));

    private static PrivacyProcessingActivityResponse ToResponse(
        PrivacyProcessingActivitySnapshot value) =>
        new(
            value.Id,
            value.ActivityKey,
            value.ActivityName,
            value.Purpose,
            value.LegalBasisKey,
            value.DataCategorySummary,
            value.DataSubjectCategorySummary,
            value.RecipientSummary,
            value.CrossBorderTransfer,
            value.TransferDestinationSummary,
            value.SecurityMeasureSummary,
            (byte)value.Classification,
            value.RetentionPolicyId,
            value.PrivacyNoticeVersionId,
            value.ConsentRequired,
            value.ControllerName,
            value.ControllerContactReference,
            value.ProcessorName,
            value.ProcessorContactReference,
            value.DpoName,
            value.DpoContactReference,
            (byte)value.RiskLevel,
            (byte)value.DpiaStatus,
            value.DpiaReference,
            value.EffectiveFrom,
            value.EffectiveTo,
            Convert.ToBase64String(value.RowVersion));

    private static PrivacyConsentResponse ToResponse(PrivacyConsentSnapshot value) =>
        new(
            value.Id,
            value.ProcessingActivityId,
            value.PrivacyNoticeVersionId,
            value.SubjectType,
            value.SubjectId,
            value.EvidenceReference,
            value.GrantedAtUtc,
            value.WithdrawnAtUtc,
            value.WithdrawalReason,
            Convert.ToBase64String(value.RowVersion));

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out PrivacyGovernanceActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new PrivacyGovernanceActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            Guid.TryParse(context.TraceIdentifier, out var correlationId)
                ? correlationId
                : Guid.NewGuid(),
            timeProvider.GetUtcNow().UtcDateTime);
        return true;
    }

    private static bool TryDecodeRowVersion(string? value, out byte[] rowVersion)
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
            StatusCodes.Status401Unauthorized,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");

    private static IResult PermissionDenied(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status403Forbidden,
            "PERMISSION_DENIED",
            "Permission denied",
            "The authenticated user is not permitted to administer privacy governance.");

    private static IResult NotFound(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status404NotFound,
            "RESOURCE_NOT_FOUND",
            "Privacy governance record not found",
            "The privacy-governance record is not available in the authenticated company.");

    private static IResult ValidationFailed(
        HttpContext context,
        IReadOnlyList<string> errors) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            "VALIDATION_FAILED",
            "Validation failed",
            string.Join(" ", errors),
            errors);

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<string>? errors = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier
        };

        if (errors is not null)
        {
            extensions["errors"] = errors;
        }

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }
}
