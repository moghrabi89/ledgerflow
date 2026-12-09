namespace LedgerFlow.Contracts.Privacy;

public sealed record CreatePrivacySubjectRequestRequest(
    string RequestKey,
    byte RequestKind,
    string SubjectType,
    long SubjectId,
    string RequestScope,
    DateTime DueAtUtc,
    IReadOnlyList<long> TargetGovernedRecordIds);

public sealed record ReviewPrivacySubjectRequestRequest(string RowVersion);

public sealed record DecidePrivacySubjectRequestRequest(
    bool Approve,
    string Reason,
    string RowVersion);

public sealed record CompletePrivacySubjectRequestRequest(
    string CompletionReference,
    string RowVersion)
{
    public string? CompletionArtifactHashSha256 { get; init; }
}

public sealed record PrivacySubjectRequestResponse(
    long Id,
    string RequestKey,
    byte RequestKind,
    string SubjectType,
    long SubjectId,
    string RequestScope,
    DateTime ReceivedAtUtc,
    DateTime DueAtUtc,
    byte Status,
    string? DecisionReason,
    string? CompletionReference,
    DateTime? ReviewedAtUtc,
    DateTime? CompletedAtUtc,
    IReadOnlyList<long> TargetGovernedRecordIds,
    string RowVersion)
{
    public string? CompletionArtifactHashSha256 { get; init; }
}

public sealed record PrivacySubjectRequestPageResponse(
    IReadOnlyList<PrivacySubjectRequestResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
