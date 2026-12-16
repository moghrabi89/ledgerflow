namespace LedgerFlow.Contracts.Privacy;

public sealed record CreatePrivacyIncidentRequest(
    string IncidentKey,
    string Summary,
    DateTime DiscoveredAtUtc);

public sealed record AssessPrivacyIncidentRequest(
    byte Severity,
    bool SeriousHarmLikely,
    int? AffectedSubjectCount,
    string AffectedDataSummary,
    string MitigationSummary,
    string RowVersion);

public sealed record RecordPrivacyIncidentNotificationsRequest(
    DateTime? SubjectsNotifiedAtUtc,
    string? SubjectNotificationReference,
    DateTime? AuthorityNotifiedAtUtc,
    string? AuthorityNotificationReference,
    string RowVersion);

public sealed record ClosePrivacyIncidentRequest(
    string ClosureReference,
    string RowVersion);

public sealed record PrivacyIncidentResponse(
    long Id,
    string IncidentKey,
    string Summary,
    DateTime DiscoveredAtUtc,
    byte Status,
    byte? Severity,
    bool? SeriousHarmLikely,
    int? AffectedSubjectCount,
    string? AffectedDataSummary,
    string? MitigationSummary,
    DateTime? SubjectNotificationDueAtUtc,
    DateTime? AuthorityNotificationDueAtUtc,
    DateTime? SubjectsNotifiedAtUtc,
    string? SubjectNotificationReference,
    DateTime? AuthorityNotifiedAtUtc,
    string? AuthorityNotificationReference,
    DateTime? AssessedAtUtc,
    DateTime? ClosedAtUtc,
    string? ClosureReference,
    string RowVersion);

public sealed record PrivacyIncidentPageResponse(
    IReadOnlyList<PrivacyIncidentResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
