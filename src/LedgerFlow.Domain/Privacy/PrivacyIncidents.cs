namespace LedgerFlow.Domain.Privacy;

public enum PrivacyIncidentStatus : byte
{
    Open = 1,
    Assessed = 2,
    NotificationsRecorded = 3,
    Closed = 4
}

public enum PrivacyIncidentSeverity : byte
{
    Low = 1,
    Moderate = 2,
    High = 3,
    Critical = 4
}

public sealed record PrivacyIncidentDefinition(
    string IncidentKey,
    string Summary,
    DateTime DiscoveredAtUtc);

public sealed record PrivacyIncidentAssessmentDefinition(
    PrivacyIncidentSeverity Severity,
    bool SeriousHarmLikely,
    int? AffectedSubjectCount,
    string AffectedDataSummary,
    string MitigationSummary);

public sealed record PrivacyIncidentNotificationEvidence(
    DateTime? SubjectsNotifiedAtUtc,
    string? SubjectNotificationReference,
    DateTime? AuthorityNotifiedAtUtc,
    string? AuthorityNotificationReference);

public static class PrivacyIncidentRules
{
    public static IReadOnlyList<string> ValidateCreate(
        PrivacyIncidentDefinition definition,
        DateTime observedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();

        ValidateRequired(definition.IncidentKey, "IncidentKey", 100, errors);
        ValidateRequired(definition.Summary, "Summary", 2000, errors);

        if (definition.DiscoveredAtUtc.Kind != DateTimeKind.Utc)
        {
            errors.Add("DiscoveredAtUtc must be expressed in UTC.");
        }

        if (observedAtUtc.Kind != DateTimeKind.Utc)
        {
            errors.Add("ObservedAtUtc must be expressed in UTC.");
        }
        else if (definition.DiscoveredAtUtc > observedAtUtc)
        {
            errors.Add("DiscoveredAtUtc cannot be later than the recorded operation time.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateAssessment(
        PrivacyIncidentAssessmentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();

        if (!Enum.IsDefined(definition.Severity))
        {
            errors.Add("Severity is invalid.");
        }

        if (definition.AffectedSubjectCount is < 0)
        {
            errors.Add("AffectedSubjectCount cannot be negative.");
        }

        ValidateRequired(
            definition.AffectedDataSummary,
            "AffectedDataSummary",
            2000,
            errors);
        ValidateRequired(
            definition.MitigationSummary,
            "MitigationSummary",
            2000,
            errors);

        return errors;
    }

    public static IReadOnlyList<string> ValidateNotifications(
        DateTime discoveredAtUtc,
        PrivacyIncidentNotificationEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var errors = new List<string>();

        ValidatePair(
            evidence.SubjectsNotifiedAtUtc,
            evidence.SubjectNotificationReference,
            "SubjectsNotifiedAtUtc",
            "SubjectNotificationReference",
            errors);
        ValidatePair(
            evidence.AuthorityNotifiedAtUtc,
            evidence.AuthorityNotificationReference,
            "AuthorityNotifiedAtUtc",
            "AuthorityNotificationReference",
            errors);

        ValidateNotificationTime(
            discoveredAtUtc,
            evidence.SubjectsNotifiedAtUtc,
            "SubjectsNotifiedAtUtc",
            errors);
        ValidateNotificationTime(
            discoveredAtUtc,
            evidence.AuthorityNotifiedAtUtc,
            "AuthorityNotifiedAtUtc",
            errors);

        if (evidence.SubjectNotificationReference is { } subjectReference &&
            subjectReference.Trim().Length > 500)
        {
            errors.Add("SubjectNotificationReference must not exceed 500 characters.");
        }

        if (evidence.AuthorityNotificationReference is { } authorityReference &&
            authorityReference.Trim().Length > 500)
        {
            errors.Add("AuthorityNotificationReference must not exceed 500 characters.");
        }

        return errors;
    }

    public static DateTime? SubjectNotificationDueAtUtc(
        DateTime discoveredAtUtc,
        bool seriousHarmLikely) =>
        seriousHarmLikely ? discoveredAtUtc.AddHours(24) : null;

    public static DateTime? AuthorityNotificationDueAtUtc(
        DateTime discoveredAtUtc,
        bool seriousHarmLikely) =>
        seriousHarmLikely ? discoveredAtUtc.AddHours(72) : null;

    public static bool CanClose(
        PrivacyIncidentStatus status,
        bool seriousHarmLikely,
        DateTime? subjectsNotifiedAtUtc,
        DateTime? authorityNotifiedAtUtc) =>
        status is PrivacyIncidentStatus.Assessed or PrivacyIncidentStatus.NotificationsRecorded &&
        (!seriousHarmLikely ||
            (subjectsNotifiedAtUtc.HasValue && authorityNotifiedAtUtc.HasValue));

    private static void ValidateRequired(
        string? value,
        string field,
        int maxLength,
        List<string> errors)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            errors.Add($"{field} is required.");
        }
        else if (normalized.Length > maxLength)
        {
            errors.Add($"{field} must not exceed {maxLength} characters.");
        }
    }

    private static void ValidatePair(
        DateTime? timestamp,
        string? reference,
        string timestampField,
        string referenceField,
        List<string> errors)
    {
        var hasTimestamp = timestamp.HasValue;
        var hasReference = !string.IsNullOrWhiteSpace(reference);
        if (hasTimestamp != hasReference)
        {
            errors.Add($"{timestampField} and {referenceField} must be supplied together.");
        }
    }

    private static void ValidateNotificationTime(
        DateTime discoveredAtUtc,
        DateTime? timestamp,
        string field,
        List<string> errors)
    {
        if (timestamp is not { } value)
        {
            return;
        }

        if (value.Kind != DateTimeKind.Utc)
        {
            errors.Add($"{field} must be expressed in UTC.");
        }
        else if (value < discoveredAtUtc)
        {
            errors.Add($"{field} cannot be earlier than DiscoveredAtUtc.");
        }
    }
}
