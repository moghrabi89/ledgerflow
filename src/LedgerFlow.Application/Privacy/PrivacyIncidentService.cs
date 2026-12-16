using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Privacy;

public sealed record PrivacyIncidentSnapshot(
    long Id,
    string IncidentKey,
    string Summary,
    DateTime DiscoveredAtUtc,
    PrivacyIncidentStatus Status,
    PrivacyIncidentSeverity? Severity,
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
    byte[] RowVersion);

public sealed record PrivacyIncidentPage(
    IReadOnlyList<PrivacyIncidentSnapshot> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record CreatePrivacyIncidentCommand(
    string IncidentKey,
    string Summary,
    DateTime DiscoveredAtUtc);

public sealed record AssessPrivacyIncidentCommand(
    PrivacyIncidentSeverity Severity,
    bool SeriousHarmLikely,
    int? AffectedSubjectCount,
    string AffectedDataSummary,
    string MitigationSummary);

public sealed record RecordPrivacyIncidentNotificationsCommand(
    DateTime? SubjectsNotifiedAtUtc,
    string? SubjectNotificationReference,
    DateTime? AuthorityNotifiedAtUtc,
    string? AuthorityNotificationReference);

public interface IPrivacyIncidentStore
{
    Task<PrivacyIncidentPage> SearchAsync(
        long companyId,
        PrivacyIncidentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<PrivacyIncidentSnapshot?> GetAsync(
        long companyId,
        long incidentId,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> CreateAsync(
        PrivacyGovernanceActor actor,
        PrivacyIncidentDefinition definition,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> AssessAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        PrivacyIncidentAssessmentDefinition definition,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> RecordNotificationsAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        PrivacyIncidentNotificationEvidence evidence,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> CloseAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        string closureReference,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public sealed class PrivacyIncidentService(IPrivacyIncidentStore store)
{
    public async Task<PrivacyGovernanceResult<PrivacyIncidentPage>> SearchAsync(
        PrivacyGovernanceActor actor,
        PrivacyIncidentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<PrivacyIncidentPage>();
        }

        var errors = new List<string>();
        if (status is { } value && !Enum.IsDefined(value))
        {
            errors.Add("Status is invalid.");
        }

        if (page is < 1 or > 100000)
        {
            errors.Add("Page must be positive.");
        }

        if (pageSize is < 1 or > 200)
        {
            errors.Add("PageSize must be between 1 and 200.");
        }

        if (errors.Count > 0)
        {
            return Invalid<PrivacyIncidentPage>(errors);
        }

        return Success(await store.SearchAsync(
            actor.CompanyId,
            status,
            page,
            pageSize,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyIncidentSnapshot>> GetAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<PrivacyIncidentSnapshot>();
        }

        if (incidentId <= 0)
        {
            return Invalid<PrivacyIncidentSnapshot>(
                ["Incident identifier must be positive."]);
        }

        var value = await store.GetAsync(actor.CompanyId, incidentId, cancellationToken);
        return value is null
            ? NotFound<PrivacyIncidentSnapshot>()
            : Success(value);
    }

    public async Task<PrivacyGovernanceResult<PrivacyIncidentSnapshot>> CreateAsync(
        PrivacyGovernanceActor actor,
        CreatePrivacyIncidentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyIncidentSnapshot>();
        }

        var definition = new PrivacyIncidentDefinition(
            Normalize(command.IncidentKey) ?? string.Empty,
            Normalize(command.Summary) ?? string.Empty,
            command.DiscoveredAtUtc);
        var errors = PrivacyIncidentRules.ValidateCreate(definition, actor.OccurredAtUtc);
        if (errors.Count > 0)
        {
            return Invalid<PrivacyIncidentSnapshot>(errors);
        }

        return Map(await store.CreateAsync(actor, definition, cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyIncidentSnapshot>> AssessAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        AssessPrivacyIncidentCommand command,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyIncidentSnapshot>();
        }

        var errors = ValidateMutation(incidentId, expectedRowVersion);
        var definition = new PrivacyIncidentAssessmentDefinition(
            command.Severity,
            command.SeriousHarmLikely,
            command.AffectedSubjectCount,
            Normalize(command.AffectedDataSummary) ?? string.Empty,
            Normalize(command.MitigationSummary) ?? string.Empty);
        errors.AddRange(PrivacyIncidentRules.ValidateAssessment(definition));
        if (errors.Count > 0)
        {
            return Invalid<PrivacyIncidentSnapshot>(errors);
        }

        return Map(await store.AssessAsync(
            actor,
            incidentId,
            definition,
            expectedRowVersion,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyIncidentSnapshot>> RecordNotificationsAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        RecordPrivacyIncidentNotificationsCommand command,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyIncidentSnapshot>();
        }

        var errors = ValidateMutation(incidentId, expectedRowVersion);
        if (errors.Count > 0)
        {
            return Invalid<PrivacyIncidentSnapshot>(errors);
        }

        var current = await store.GetAsync(actor.CompanyId, incidentId, cancellationToken);
        if (current is null)
        {
            return NotFound<PrivacyIncidentSnapshot>();
        }

        if (current.Status is PrivacyIncidentStatus.Open or PrivacyIncidentStatus.Closed)
        {
            return Conflict<PrivacyIncidentSnapshot>(
                "The incident must be assessed and open before notification evidence is recorded.");
        }

        var evidence = new PrivacyIncidentNotificationEvidence(
            command.SubjectsNotifiedAtUtc,
            Normalize(command.SubjectNotificationReference),
            command.AuthorityNotifiedAtUtc,
            Normalize(command.AuthorityNotificationReference));
        errors.AddRange(PrivacyIncidentRules.ValidateNotifications(
            current.DiscoveredAtUtc,
            evidence));
        if (errors.Count > 0)
        {
            return Invalid<PrivacyIncidentSnapshot>(errors);
        }

        return Map(await store.RecordNotificationsAsync(
            actor,
            incidentId,
            evidence,
            expectedRowVersion,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyIncidentSnapshot>> CloseAsync(
        PrivacyGovernanceActor actor,
        long incidentId,
        string closureReference,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyIncidentSnapshot>();
        }

        var errors = ValidateMutation(incidentId, expectedRowVersion);
        var normalizedReference = Normalize(closureReference);
        if (normalizedReference is null)
        {
            errors.Add("ClosureReference is required.");
        }
        else if (normalizedReference.Length > 500)
        {
            errors.Add("ClosureReference must not exceed 500 characters.");
        }

        if (errors.Count > 0)
        {
            return Invalid<PrivacyIncidentSnapshot>(errors);
        }

        var current = await store.GetAsync(actor.CompanyId, incidentId, cancellationToken);
        if (current is null)
        {
            return NotFound<PrivacyIncidentSnapshot>();
        }

        if (!current.SeriousHarmLikely.HasValue ||
            !PrivacyIncidentRules.CanClose(
                current.Status,
                current.SeriousHarmLikely.Value,
                current.SubjectsNotifiedAtUtc,
                current.AuthorityNotifiedAtUtc))
        {
            return Conflict<PrivacyIncidentSnapshot>(
                "The incident cannot close until assessment and required notification evidence are complete.");
        }

        return Map(await store.CloseAsync(
            actor,
            incidentId,
            normalizedReference!,
            expectedRowVersion,
            cancellationToken));
    }

    private static bool CanView(PrivacyGovernanceActor actor) =>
        actor.Permissions.Contains(PermissionKeys.PrivacyGovernanceView) ||
        actor.Permissions.Contains(PermissionKeys.PrivacyGovernanceManage);

    private static bool CanManage(PrivacyGovernanceActor actor) =>
        actor.Permissions.Contains(PermissionKeys.PrivacyGovernanceManage);

    private static List<string> ValidateMutation(long id, byte[] rowVersion)
    {
        var errors = new List<string>();
        if (id <= 0)
        {
            errors.Add("Incident identifier must be positive.");
        }

        if (rowVersion.Length != 8)
        {
            errors.Add("RowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return errors;
    }

    private static PrivacyGovernanceResult<T> Map<T>(
        PrivacyGovernanceStoreResult<T> result) =>
        result.Status switch
        {
            PrivacyGovernanceStoreStatus.Success when result.Value is not null =>
                Success(result.Value),
            PrivacyGovernanceStoreStatus.NotFound => NotFound<T>(),
            PrivacyGovernanceStoreStatus.ConcurrencyConflict =>
                new(PrivacyGovernanceOperationStatus.ConcurrencyConflict, default, []),
            PrivacyGovernanceStoreStatus.Duplicate =>
                Conflict<T>("IncidentKey already exists in the authenticated company."),
            PrivacyGovernanceStoreStatus.InvalidState =>
                Conflict<T>("The privacy incident is not in a state that permits this operation."),
            PrivacyGovernanceStoreStatus.InvalidReference =>
                Conflict<T>("A privacy incident reference is invalid for the authenticated company."),
            _ => throw new InvalidOperationException("Unknown privacy incident store result.")
        };

    private static PrivacyGovernanceResult<T> Success<T>(T value) =>
        new(PrivacyGovernanceOperationStatus.Success, value, []);

    private static PrivacyGovernanceResult<T> Forbidden<T>() =>
        new(PrivacyGovernanceOperationStatus.Forbidden, default, []);

    private static PrivacyGovernanceResult<T> NotFound<T>() =>
        new(PrivacyGovernanceOperationStatus.NotFound, default, []);

    private static PrivacyGovernanceResult<T> Invalid<T>(IReadOnlyList<string> errors) =>
        new(PrivacyGovernanceOperationStatus.ValidationFailed, default, errors);

    private static PrivacyGovernanceResult<T> Conflict<T>(string message) =>
        new(PrivacyGovernanceOperationStatus.Conflict, default, [message]);

    private static string? Normalize(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
