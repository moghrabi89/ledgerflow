using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Privacy;

public sealed record PrivacyGovernanceActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record PrivacyRetentionPolicySnapshot(
    long Id,
    string PolicyKey,
    DataClassification MinimumClassification,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    int RetentionDays,
    bool IsActive,
    byte[] RowVersion);

public sealed record PrivacyLegalHoldSnapshot(
    long Id,
    long PrivacyGovernedRecordId,
    string HoldKey,
    string Reason,
    DateTime PlacedAtUtc,
    DateTime? ReleasedAtUtc,
    string? ReleaseReason,
    byte[] RowVersion);

public sealed record PrivacyNoticeVersionSnapshot(
    long Id,
    string NoticeKey,
    string Version,
    string ContentHashSha256,
    DateTime PublishedAtUtc,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    byte[] RowVersion);

public sealed record PrivacyProcessingActivitySnapshot(
    long Id,
    string ActivityKey,
    string ActivityName,
    string Purpose,
    string LegalBasisKey,
    string DataCategorySummary,
    string DataSubjectCategorySummary,
    string? RecipientSummary,
    bool CrossBorderTransfer,
    string? TransferDestinationSummary,
    string SecurityMeasureSummary,
    DataClassification Classification,
    long RetentionPolicyId,
    long PrivacyNoticeVersionId,
    bool ConsentRequired,
    string ControllerName,
    string ControllerContactReference,
    string? ProcessorName,
    string? ProcessorContactReference,
    string? DpoName,
    string? DpoContactReference,
    PrivacyProcessingRiskLevel RiskLevel,
    PrivacyDpiaStatus DpiaStatus,
    string? DpiaReference,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    byte[] RowVersion);

public sealed record PrivacyConsentSnapshot(
    long Id,
    long ProcessingActivityId,
    long PrivacyNoticeVersionId,
    string SubjectType,
    long SubjectId,
    string EvidenceReference,
    DateTime GrantedAtUtc,
    DateTime? WithdrawnAtUtc,
    string? WithdrawalReason,
    byte[] RowVersion);

public sealed record CreatePrivacyRetentionPolicyCommand(
    string PolicyKey,
    DataClassification MinimumClassification,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    int RetentionDays);

public sealed record PlacePrivacyLegalHoldCommand(
    long PrivacyGovernedRecordId,
    string HoldKey,
    string Reason);

public sealed record CreatePrivacyNoticeVersionCommand(
    string NoticeKey,
    string Version,
    string ContentHashSha256,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public sealed record CreatePrivacyProcessingActivityCommand(
    string ActivityKey,
    string ActivityName,
    string Purpose,
    string LegalBasisKey,
    string DataCategorySummary,
    string DataSubjectCategorySummary,
    string? RecipientSummary,
    bool CrossBorderTransfer,
    string? TransferDestinationSummary,
    string SecurityMeasureSummary,
    DataClassification Classification,
    long RetentionPolicyId,
    long PrivacyNoticeVersionId,
    bool ConsentRequired,
    string ControllerName,
    string ControllerContactReference,
    string? ProcessorName,
    string? ProcessorContactReference,
    string? DpoName,
    string? DpoContactReference,
    PrivacyProcessingRiskLevel RiskLevel,
    PrivacyDpiaStatus DpiaStatus,
    string? DpiaReference,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public sealed record GrantPrivacyConsentCommand(
    long ProcessingActivityId,
    long PrivacyNoticeVersionId,
    string SubjectType,
    long SubjectId,
    string EvidenceReference);

public enum PrivacyGovernanceStoreStatus
{
    Success = 0,
    NotFound = 1,
    Duplicate = 2,
    InvalidReference = 3,
    InvalidState = 4,
    ConcurrencyConflict = 5
}

public sealed record PrivacyGovernanceStoreResult<T>(
    PrivacyGovernanceStoreStatus Status,
    T? Value);

public interface IPrivacyGovernanceAdministrationStore
{
    Task<IReadOnlyList<PrivacyRetentionPolicySnapshot>> ListRetentionPoliciesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyRetentionPolicySnapshot>> CreateRetentionPolicyAsync(
        PrivacyGovernanceActor actor,
        RetentionPolicyDefinition definition,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>> PlaceLegalHoldAsync(
        PrivacyGovernanceActor actor,
        PlacePrivacyLegalHoldCommand command,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>> ReleaseLegalHoldAsync(
        PrivacyGovernanceActor actor,
        long legalHoldId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PrivacyNoticeVersionSnapshot>> ListNoticeVersionsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyNoticeVersionSnapshot>> CreateNoticeVersionAsync(
        PrivacyGovernanceActor actor,
        PrivacyNoticeVersionDefinition definition,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PrivacyProcessingActivitySnapshot>> ListProcessingActivitiesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyProcessingActivitySnapshot>> CreateProcessingActivityAsync(
        PrivacyGovernanceActor actor,
        PrivacyProcessingActivityDefinition definition,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PrivacyConsentSnapshot>> ListConsentsAsync(
        long companyId,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>> GrantConsentAsync(
        PrivacyGovernanceActor actor,
        PrivacyConsentGrantDefinition definition,
        CancellationToken cancellationToken);

    Task<PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>> WithdrawConsentAsync(
        PrivacyGovernanceActor actor,
        long consentId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum PrivacyGovernanceOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5
}

public sealed record PrivacyGovernanceResult<T>(
    PrivacyGovernanceOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed class PrivacyGovernanceAdministrationService(
    IPrivacyGovernanceAdministrationStore store)
{
    public async Task<PrivacyGovernanceResult<IReadOnlyList<PrivacyRetentionPolicySnapshot>>> ListRetentionPoliciesAsync(
        PrivacyGovernanceActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<PrivacyRetentionPolicySnapshot>>();
        }

        return Success(await store.ListRetentionPoliciesAsync(
            actor.CompanyId,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyRetentionPolicySnapshot>> CreateRetentionPolicyAsync(
        PrivacyGovernanceActor actor,
        CreatePrivacyRetentionPolicyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyRetentionPolicySnapshot>();
        }

        var definition = new RetentionPolicyDefinition(
            Normalize(command.PolicyKey) ?? string.Empty,
            command.MinimumClassification,
            command.EffectiveFrom,
            command.EffectiveTo,
            command.RetentionDays);

        var errors = DataGovernanceRules.Validate(definition);
        if (errors.Count > 0)
        {
            return Invalid<PrivacyRetentionPolicySnapshot>(errors);
        }

        return Map(await store.CreateRetentionPolicyAsync(
            actor,
            definition,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyLegalHoldSnapshot>> PlaceLegalHoldAsync(
        PrivacyGovernanceActor actor,
        PlacePrivacyLegalHoldCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyLegalHoldSnapshot>();
        }

        var errors = new List<string>();
        if (command.PrivacyGovernedRecordId <= 0)
        {
            errors.Add("PrivacyGovernedRecordId must be positive.");
        }

        ValidateRequired(command.HoldKey, "HoldKey", 100, errors);
        ValidateRequired(command.Reason, "Reason", 1000, errors);

        if (errors.Count > 0)
        {
            return Invalid<PrivacyLegalHoldSnapshot>(errors);
        }

        return Map(await store.PlaceLegalHoldAsync(
            actor,
            command with
            {
                HoldKey = Normalize(command.HoldKey)!,
                Reason = Normalize(command.Reason)!
            },
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyLegalHoldSnapshot>> ReleaseLegalHoldAsync(
        PrivacyGovernanceActor actor,
        long legalHoldId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyLegalHoldSnapshot>();
        }

        var errors = ValidateMutation(legalHoldId, expectedRowVersion);
        ValidateRequired(reason, "Reason", 1000, errors);
        if (errors.Count > 0)
        {
            return Invalid<PrivacyLegalHoldSnapshot>(errors);
        }

        return Map(await store.ReleaseLegalHoldAsync(
            actor,
            legalHoldId,
            Normalize(reason)!,
            expectedRowVersion,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<IReadOnlyList<PrivacyNoticeVersionSnapshot>>> ListNoticeVersionsAsync(
        PrivacyGovernanceActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<PrivacyNoticeVersionSnapshot>>();
        }

        return Success(await store.ListNoticeVersionsAsync(
            actor.CompanyId,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyNoticeVersionSnapshot>> CreateNoticeVersionAsync(
        PrivacyGovernanceActor actor,
        CreatePrivacyNoticeVersionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyNoticeVersionSnapshot>();
        }

        var definition = new PrivacyNoticeVersionDefinition(
            Normalize(command.NoticeKey) ?? string.Empty,
            Normalize(command.Version) ?? string.Empty,
            Normalize(command.ContentHashSha256)?.ToUpperInvariant() ?? string.Empty,
            actor.OccurredAtUtc,
            command.EffectiveFrom,
            command.EffectiveTo);

        var errors = PrivacyProcessingGovernanceRules.ValidateNotice(definition);
        if (errors.Count > 0)
        {
            return Invalid<PrivacyNoticeVersionSnapshot>(errors);
        }

        return Map(await store.CreateNoticeVersionAsync(
            actor,
            definition,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<IReadOnlyList<PrivacyProcessingActivitySnapshot>>> ListProcessingActivitiesAsync(
        PrivacyGovernanceActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<PrivacyProcessingActivitySnapshot>>();
        }

        return Success(await store.ListProcessingActivitiesAsync(
            actor.CompanyId,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyProcessingActivitySnapshot>> CreateProcessingActivityAsync(
        PrivacyGovernanceActor actor,
        CreatePrivacyProcessingActivityCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyProcessingActivitySnapshot>();
        }

        var definition = new PrivacyProcessingActivityDefinition(
            Normalize(command.ActivityKey) ?? string.Empty,
            Normalize(command.ActivityName) ?? string.Empty,
            Normalize(command.Purpose) ?? string.Empty,
            Normalize(command.LegalBasisKey) ?? string.Empty,
            Normalize(command.DataCategorySummary) ?? string.Empty,
            Normalize(command.DataSubjectCategorySummary) ?? string.Empty,
            Normalize(command.RecipientSummary),
            command.CrossBorderTransfer,
            Normalize(command.TransferDestinationSummary),
            Normalize(command.SecurityMeasureSummary) ?? string.Empty,
            command.Classification,
            command.RetentionPolicyId,
            command.PrivacyNoticeVersionId,
            command.ConsentRequired,
            Normalize(command.ControllerName) ?? string.Empty,
            Normalize(command.ControllerContactReference) ?? string.Empty,
            Normalize(command.ProcessorName),
            Normalize(command.ProcessorContactReference),
            Normalize(command.DpoName),
            Normalize(command.DpoContactReference),
            command.RiskLevel,
            command.DpiaStatus,
            Normalize(command.DpiaReference),
            command.EffectiveFrom,
            command.EffectiveTo);

        var errors = PrivacyProcessingGovernanceRules.ValidateProcessingActivity(definition);
        if (errors.Count > 0)
        {
            return Invalid<PrivacyProcessingActivitySnapshot>(errors);
        }

        return Map(await store.CreateProcessingActivityAsync(
            actor,
            definition,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<IReadOnlyList<PrivacyConsentSnapshot>>> ListConsentsAsync(
        PrivacyGovernanceActor actor,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<PrivacyConsentSnapshot>>();
        }

        var errors = new List<string>();
        ValidateRequired(subjectType, "SubjectType", 100, errors);
        if (subjectId <= 0)
        {
            errors.Add("SubjectId must be positive.");
        }

        if (errors.Count > 0)
        {
            return Invalid<IReadOnlyList<PrivacyConsentSnapshot>>(errors);
        }

        return Success(await store.ListConsentsAsync(
            actor.CompanyId,
            Normalize(subjectType)!,
            subjectId,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyConsentSnapshot>> GrantConsentAsync(
        PrivacyGovernanceActor actor,
        GrantPrivacyConsentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyConsentSnapshot>();
        }

        var definition = new PrivacyConsentGrantDefinition(
            command.ProcessingActivityId,
            command.PrivacyNoticeVersionId,
            Normalize(command.SubjectType) ?? string.Empty,
            command.SubjectId,
            Normalize(command.EvidenceReference) ?? string.Empty,
            actor.OccurredAtUtc);

        var errors = PrivacyProcessingGovernanceRules.ValidateConsentGrant(definition);
        if (errors.Count > 0)
        {
            return Invalid<PrivacyConsentSnapshot>(errors);
        }

        return Map(await store.GrantConsentAsync(
            actor,
            definition,
            cancellationToken));
    }

    public async Task<PrivacyGovernanceResult<PrivacyConsentSnapshot>> WithdrawConsentAsync(
        PrivacyGovernanceActor actor,
        long consentId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        if (!CanManage(actor))
        {
            return Forbidden<PrivacyConsentSnapshot>();
        }

        var errors = ValidateMutation(consentId, expectedRowVersion);
        errors.AddRange(PrivacyProcessingGovernanceRules.ValidateWithdrawal(
            reason,
            actor.OccurredAtUtc));

        if (errors.Count > 0)
        {
            return Invalid<PrivacyConsentSnapshot>(errors);
        }

        return Map(await store.WithdrawConsentAsync(
            actor,
            consentId,
            Normalize(reason)!,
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
            errors.Add("Identifier must be positive.");
        }

        if (rowVersion.Length != 8)
        {
            errors.Add("RowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return errors;
    }

    private static void ValidateRequired(
        string? value,
        string field,
        int maxLength,
        ICollection<string> errors)
    {
        var normalized = Normalize(value);
        if (normalized is null)
        {
            errors.Add($"{field} is required.");
        }
        else if (normalized.Length > maxLength)
        {
            errors.Add($"{field} must not exceed {maxLength} characters.");
        }
    }

    private static string? Normalize(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static PrivacyGovernanceResult<T> Success<T>(T value) =>
        new(PrivacyGovernanceOperationStatus.Success, value, []);

    private static PrivacyGovernanceResult<T> Forbidden<T>() =>
        new(PrivacyGovernanceOperationStatus.Forbidden, default, []);

    private static PrivacyGovernanceResult<T> Invalid<T>(IReadOnlyList<string> errors) =>
        new(PrivacyGovernanceOperationStatus.ValidationFailed, default, errors);

    private static PrivacyGovernanceResult<T> Map<T>(
        PrivacyGovernanceStoreResult<T> result) =>
        result.Status switch
        {
            PrivacyGovernanceStoreStatus.Success =>
                new(PrivacyGovernanceOperationStatus.Success, result.Value, []),
            PrivacyGovernanceStoreStatus.NotFound =>
                new(PrivacyGovernanceOperationStatus.NotFound, default, []),
            PrivacyGovernanceStoreStatus.ConcurrencyConflict =>
                new(PrivacyGovernanceOperationStatus.ConcurrencyConflict, default, []),
            PrivacyGovernanceStoreStatus.Duplicate =>
                new(PrivacyGovernanceOperationStatus.Conflict, result.Value,
                    ["A conflicting active or versioned privacy-governance record already exists."]),
            PrivacyGovernanceStoreStatus.InvalidReference =>
                new(PrivacyGovernanceOperationStatus.Conflict, result.Value,
                    ["One or more privacy-governance references are not available in the authenticated company."]),
            PrivacyGovernanceStoreStatus.InvalidState =>
                new(PrivacyGovernanceOperationStatus.Conflict, result.Value,
                    ["The privacy-governance record is not in a state that permits this operation."]),
            _ => throw new InvalidOperationException("Unknown privacy governance store result.")
        };
}
