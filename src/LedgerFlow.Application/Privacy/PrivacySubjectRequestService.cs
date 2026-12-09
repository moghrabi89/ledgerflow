using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Privacy;

public sealed record PrivacySubjectRequestActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record PrivacySubjectRequestSnapshot(
    long Id,
    long CompanyId,
    string RequestKey,
    PrivacySubjectRequestKind RequestKind,
    string SubjectType,
    long SubjectId,
    string RequestScope,
    DateTime ReceivedAtUtc,
    DateTime DueAtUtc,
    PrivacySubjectRequestStatus Status,
    string? DecisionReason,
    string? CompletionReference,
    DateTime? ReviewedAtUtc,
    DateTime? CompletedAtUtc,
    IReadOnlyList<long> TargetGovernedRecordIds,
    byte[] RowVersion)
{
    public string? CompletionArtifactHashSha256 { get; init; }
}

public sealed record PrivacySubjectRequestSearchCriteria(
    PrivacySubjectRequestStatus? Status,
    int Page,
    int PageSize);

public sealed record PrivacySubjectRequestPage(
    IReadOnlyList<PrivacySubjectRequestSnapshot> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record CreatePrivacySubjectRequestCommand(
    string RequestKey,
    PrivacySubjectRequestKind RequestKind,
    string SubjectType,
    long SubjectId,
    string RequestScope,
    DateTime DueAtUtc,
    IReadOnlyList<long> TargetGovernedRecordIds);

public enum PrivacySubjectRequestStoreStatus
{
    Success = 0,
    NotFound = 1,
    DuplicateKey = 2,
    InvalidReference = 3,
    ConcurrencyConflict = 4,
    InvalidState = 5
}

public sealed record PrivacySubjectRequestStoreResult(
    PrivacySubjectRequestStoreStatus Status,
    PrivacySubjectRequestSnapshot? Request);

public interface IPrivacySubjectRequestStore
{
    Task<PrivacySubjectRequestPage> SearchAsync(
        long companyId,
        PrivacySubjectRequestSearchCriteria criteria,
        CancellationToken cancellationToken);

    Task<PrivacySubjectRequestSnapshot?> GetAsync(
        long companyId,
        long requestId,
        CancellationToken cancellationToken);

    Task<PrivacySubjectRequestStoreResult> CreateAsync(
        PrivacySubjectRequestActor actor,
        PrivacySubjectRequestDefinition definition,
        CancellationToken cancellationToken);

    Task<PrivacySubjectRequestStoreResult> StartReviewAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<PrivacySubjectRequestStoreResult> DecideAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        bool approve,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<PrivacySubjectRequestStoreResult> CompleteAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        string completionReference,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<PrivacySubjectRequestStoreResult> CompleteWithEvidenceAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        string completionReference,
        string? completionArtifactHashSha256,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        CompleteAsync(
            actor,
            requestId,
            completionReference,
            expectedRowVersion,
            cancellationToken);
}

public enum PrivacySubjectRequestOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5
}

public sealed record PrivacySubjectRequestReadResult<T>(
    PrivacySubjectRequestOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed record PrivacySubjectRequestWriteResult(
    PrivacySubjectRequestOperationStatus Status,
    PrivacySubjectRequestSnapshot? Request,
    IReadOnlyList<string> Errors);

public sealed class PrivacySubjectRequestService(IPrivacySubjectRequestStore store)
{
    public async Task<PrivacySubjectRequestReadResult<PrivacySubjectRequestPage>> SearchAsync(
        PrivacySubjectRequestActor actor,
        PrivacySubjectRequestSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(criteria);

        if (!HasPermission(actor, PermissionKeys.PrivacyRequestsView))
        {
            return new(PrivacySubjectRequestOperationStatus.Forbidden, null, []);
        }

        var errors = new List<string>();
        if (criteria.Page is < 1 or > 100000)
        {
            errors.Add("Page must be positive.");
        }

        if (criteria.PageSize is < 1 or > 200)
        {
            errors.Add("PageSize must be between 1 and 200.");
        }

        if (criteria.Status is { } status && !Enum.IsDefined(status))
        {
            errors.Add("Status is invalid.");
        }

        if (errors.Count > 0)
        {
            return new(PrivacySubjectRequestOperationStatus.ValidationFailed, null, errors);
        }

        return new(
            PrivacySubjectRequestOperationStatus.Success,
            await store.SearchAsync(actor.CompanyId, criteria, cancellationToken),
            []);
    }

    public async Task<PrivacySubjectRequestReadResult<PrivacySubjectRequestSnapshot>> GetAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.PrivacyRequestsView))
        {
            return new(PrivacySubjectRequestOperationStatus.Forbidden, null, []);
        }

        if (requestId <= 0)
        {
            return new(
                PrivacySubjectRequestOperationStatus.ValidationFailed,
                null,
                ["Request identifier must be positive."]);
        }

        var request = await store.GetAsync(actor.CompanyId, requestId, cancellationToken);
        return request is null
            ? new(PrivacySubjectRequestOperationStatus.NotFound, null, [])
            : new(PrivacySubjectRequestOperationStatus.Success, request, []);
    }

    public async Task<PrivacySubjectRequestWriteResult> CreateAsync(
        PrivacySubjectRequestActor actor,
        CreatePrivacySubjectRequestCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.TargetGovernedRecordIds);

        if (!HasPermission(actor, PermissionKeys.PrivacyRequestsManage))
        {
            return ForbiddenWrite();
        }

        var definition = new PrivacySubjectRequestDefinition(
            Normalize(command.RequestKey) ?? string.Empty,
            command.RequestKind,
            Normalize(command.SubjectType) ?? string.Empty,
            command.SubjectId,
            Normalize(command.RequestScope) ?? string.Empty,
            actor.OccurredAtUtc,
            command.DueAtUtc,
            command.TargetGovernedRecordIds.ToArray());

        var errors = PrivacySubjectRequestRules.Validate(definition);
        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        return Map(await store.CreateAsync(actor, definition, cancellationToken));
    }

    public async Task<PrivacySubjectRequestWriteResult> StartReviewAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.PrivacyRequestsManage))
        {
            return ForbiddenWrite();
        }

        var errors = ValidateMutation(requestId, expectedRowVersion);
        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        return Map(await store.StartReviewAsync(actor, requestId, expectedRowVersion, cancellationToken));
    }

    public async Task<PrivacySubjectRequestWriteResult> DecideAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        bool approve,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.PrivacyRequestsManage))
        {
            return ForbiddenWrite();
        }

        var errors = ValidateMutation(requestId, expectedRowVersion);
        var normalizedReason = Normalize(reason);
        if (normalizedReason is null)
        {
            errors.Add("Decision reason is required.");
        }
        else if (normalizedReason.Length > 1000)
        {
            errors.Add("Decision reason must not exceed 1000 characters.");
        }

        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        return Map(await store.DecideAsync(
            actor, requestId, approve, normalizedReason!, expectedRowVersion, cancellationToken));
    }

    public Task<PrivacySubjectRequestWriteResult> CompleteAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        string completionReference,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        CompleteAsync(
            actor,
            requestId,
            completionReference,
            null,
            expectedRowVersion,
            cancellationToken);

    public async Task<PrivacySubjectRequestWriteResult> CompleteAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        string completionReference,
        string? completionArtifactHashSha256,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.PrivacyRequestsManage))
        {
            return ForbiddenWrite();
        }

        var errors = ValidateMutation(requestId, expectedRowVersion);
        var normalizedReference = Normalize(completionReference);
        var normalizedHash = Normalize(completionArtifactHashSha256)?.ToUpperInvariant();

        if (normalizedReference is null)
        {
            errors.Add("CompletionReference is required.");
        }
        else if (normalizedReference.Length > 500)
        {
            errors.Add("CompletionReference must not exceed 500 characters.");
        }

        if (normalizedHash is { Length: > 64 })
        {
            errors.Add("CompletionArtifactHashSha256 must not exceed 64 characters.");
        }

        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        var current = await store.GetAsync(actor.CompanyId, requestId, cancellationToken);
        if (current is null)
        {
            return new(
                PrivacySubjectRequestOperationStatus.NotFound,
                null,
                []);
        }

        errors.AddRange(PrivacySubjectRequestRules.ValidateCompletionEvidence(
            current.RequestKind,
            normalizedReference,
            normalizedHash));

        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        return Map(await store.CompleteWithEvidenceAsync(
            actor,
            requestId,
            normalizedReference!,
            normalizedHash,
            expectedRowVersion,
            cancellationToken));
    }

    private static List<string> ValidateMutation(long requestId, byte[] rowVersion)
    {
        var errors = new List<string>();
        if (requestId <= 0)
        {
            errors.Add("Request identifier must be positive.");
        }

        if (rowVersion.Length != 8)
        {
            errors.Add("RowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return errors;
    }

    private static PrivacySubjectRequestWriteResult Map(PrivacySubjectRequestStoreResult result) =>
        result.Status switch
        {
            PrivacySubjectRequestStoreStatus.Success =>
                new(PrivacySubjectRequestOperationStatus.Success, result.Request, []),
            PrivacySubjectRequestStoreStatus.NotFound =>
                new(PrivacySubjectRequestOperationStatus.NotFound, null, []),
            PrivacySubjectRequestStoreStatus.ConcurrencyConflict =>
                new(PrivacySubjectRequestOperationStatus.ConcurrencyConflict, null, []),
            PrivacySubjectRequestStoreStatus.DuplicateKey =>
                new(PrivacySubjectRequestOperationStatus.Conflict, result.Request,
                    ["RequestKey already exists in the authenticated company."]),
            PrivacySubjectRequestStoreStatus.InvalidReference =>
                new(PrivacySubjectRequestOperationStatus.Conflict, result.Request,
                    ["One or more governed record targets are not available in the authenticated company."]),
            PrivacySubjectRequestStoreStatus.InvalidState =>
                new(PrivacySubjectRequestOperationStatus.Conflict, result.Request,
                    ["The subject request is not in a state that permits this operation."]),
            _ => throw new InvalidOperationException("Unknown privacy subject request store result.")
        };

    private static bool HasPermission(PrivacySubjectRequestActor actor, string permission) =>
        actor.Permissions.Contains(permission);

    private static string? Normalize(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static PrivacySubjectRequestWriteResult ForbiddenWrite() =>
        new(PrivacySubjectRequestOperationStatus.Forbidden, null, []);

    private static PrivacySubjectRequestWriteResult InvalidWrite(IReadOnlyList<string> errors) =>
        new(PrivacySubjectRequestOperationStatus.ValidationFailed, null, errors);
}
