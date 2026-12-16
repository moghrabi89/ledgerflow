namespace LedgerFlow.Domain.Privacy;

public enum PrivacySubjectRequestKind : byte
{
    Access = 1,
    Correction = 2,
    Portability = 3,
    ErasureOrConcealment = 4,
    RestrictProcessing = 5,
    ObjectProcessing = 6,
    WithdrawConsent = 7
}

public enum PrivacySubjectRequestStatus : byte
{
    Open = 1,
    InReview = 2,
    BlockedRetentionConflict = 3,
    Approved = 4,
    Rejected = 5,
    Completed = 6
}

public sealed record PrivacySubjectRequestDefinition(
    string RequestKey,
    PrivacySubjectRequestKind RequestKind,
    string SubjectType,
    long SubjectId,
    string RequestScope,
    DateTime ReceivedAtUtc,
    DateTime DueAtUtc,
    IReadOnlyList<long> TargetGovernedRecordIds);

public static class PrivacySubjectRequestRules
{
    public static IReadOnlyList<string> Validate(PrivacySubjectRequestDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.TargetGovernedRecordIds);

        var errors = new List<string>();

        var requestKey = definition.RequestKey?.Trim();
        if (string.IsNullOrEmpty(requestKey))
        {
            errors.Add("RequestKey is required.");
        }
        else if (requestKey.Length > 64)
        {
            errors.Add("RequestKey must not exceed 64 characters.");
        }

        if (!Enum.IsDefined(definition.RequestKind))
        {
            errors.Add("RequestKind is invalid.");
        }

        var subjectType = definition.SubjectType?.Trim();
        if (string.IsNullOrEmpty(subjectType))
        {
            errors.Add("SubjectType is required.");
        }
        else if (subjectType.Length > 100)
        {
            errors.Add("SubjectType must not exceed 100 characters.");
        }

        if (definition.SubjectId <= 0)
        {
            errors.Add("SubjectId must be positive.");
        }

        var scope = definition.RequestScope?.Trim();
        if (string.IsNullOrEmpty(scope))
        {
            errors.Add("RequestScope is required.");
        }
        else if (scope.Length > 2000)
        {
            errors.Add("RequestScope must not exceed 2000 characters.");
        }

        if (definition.ReceivedAtUtc.Kind != DateTimeKind.Utc)
        {
            errors.Add("ReceivedAtUtc must be expressed in UTC.");
        }

        if (definition.DueAtUtc.Kind != DateTimeKind.Utc)
        {
            errors.Add("DueAtUtc must be expressed in UTC.");
        }

        if (definition.DueAtUtc <= definition.ReceivedAtUtc)
        {
            errors.Add("DueAtUtc must be later than ReceivedAtUtc.");
        }

        if (definition.TargetGovernedRecordIds.Count is < 1 or > 100)
        {
            errors.Add("Between 1 and 100 governed record targets are required.");
        }

        if (definition.TargetGovernedRecordIds.Any(id => id <= 0))
        {
            errors.Add("Governed record target identifiers must be positive.");
        }

        if (definition.TargetGovernedRecordIds.Distinct().Count() != definition.TargetGovernedRecordIds.Count)
        {
            errors.Add("Governed record targets must not contain duplicates.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateCompletionEvidence(
        PrivacySubjectRequestKind requestKind,
        string? completionReference,
        string? completionArtifactHashSha256)
    {
        var errors = new List<string>();

        if (!Enum.IsDefined(requestKind))
        {
            errors.Add("RequestKind is invalid.");
            return errors;
        }

        var reference = completionReference?.Trim();
        if (string.IsNullOrEmpty(reference))
        {
            errors.Add("CompletionReference is required.");
        }
        else if (reference.Length > 500)
        {
            errors.Add("CompletionReference must not exceed 500 characters.");
        }

        var hash = completionArtifactHashSha256?.Trim();
        var requiresArtifact = requestKind is
            PrivacySubjectRequestKind.Access or PrivacySubjectRequestKind.Portability;

        if (requiresArtifact && string.IsNullOrEmpty(hash))
        {
            errors.Add("Access and portability completion require a SHA-256 artifact hash.");
        }
        else if (!string.IsNullOrEmpty(hash) &&
            (hash.Length != 64 || hash.Any(character => !Uri.IsHexDigit(character))))
        {
            errors.Add("CompletionArtifactHashSha256 must be exactly 64 hexadecimal characters.");
        }

        return errors;
    }

    public static bool RequiresDispositionConflictCheck(PrivacySubjectRequestKind requestKind)
    {
        if (!Enum.IsDefined(requestKind))
        {
            throw new ArgumentOutOfRangeException(nameof(requestKind));
        }

        return requestKind == PrivacySubjectRequestKind.ErasureOrConcealment;
    }

    public static bool CanStartReview(PrivacySubjectRequestStatus status) =>
        status is PrivacySubjectRequestStatus.Open or
            PrivacySubjectRequestStatus.BlockedRetentionConflict;

    public static bool CanDecide(PrivacySubjectRequestStatus status) =>
        status == PrivacySubjectRequestStatus.InReview;

    public static bool CanComplete(PrivacySubjectRequestStatus status) =>
        status == PrivacySubjectRequestStatus.Approved;
}
