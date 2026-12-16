using System.Globalization;

namespace LedgerFlow.Domain.Privacy;

public enum PrivacyProcessingRiskLevel : byte
{
    Standard = 1,
    Elevated = 2,
    High = 3
}

public enum PrivacyDpiaStatus : byte
{
    NotRequired = 0,
    Required = 1,
    InProgress = 2,
    Completed = 3
}

public sealed record PrivacyNoticeVersionDefinition(
    string NoticeKey,
    string Version,
    string ContentHashSha256,
    DateTime PublishedAtUtc,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public sealed record PrivacyProcessingActivityDefinition(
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

public sealed record PrivacyConsentGrantDefinition(
    long ProcessingActivityId,
    long PrivacyNoticeVersionId,
    string SubjectType,
    long SubjectId,
    string EvidenceReference,
    DateTime GrantedAtUtc);

public static class PrivacyProcessingGovernanceRules
{
    public static IReadOnlyList<string> ValidateNotice(
        PrivacyNoticeVersionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();

        ValidateCode(definition.NoticeKey, "NoticeKey", 100, errors);
        ValidateCode(definition.Version, "Version", 50, errors);

        if (!IsSha256Hex(definition.ContentHashSha256))
        {
            errors.Add("ContentHashSha256 must be exactly 64 hexadecimal characters.");
        }

        if (definition.PublishedAtUtc.Kind != DateTimeKind.Utc)
        {
            errors.Add("PublishedAtUtc must be expressed in UTC.");
        }

        ValidateEffectiveDates(definition.EffectiveFrom, definition.EffectiveTo, errors);
        return errors;
    }

    public static IReadOnlyList<string> ValidateProcessingActivity(
        PrivacyProcessingActivityDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();

        ValidateCode(definition.ActivityKey, "ActivityKey", 100, errors);
        ValidateText(definition.ActivityName, "ActivityName", 200, errors);
        ValidateText(definition.Purpose, "Purpose", 2000, errors);
        ValidateCode(definition.LegalBasisKey, "LegalBasisKey", 100, errors);
        ValidateText(definition.DataCategorySummary, "DataCategorySummary", 2000, errors);
        ValidateText(definition.DataSubjectCategorySummary, "DataSubjectCategorySummary", 1000, errors);
        ValidateOptionalText(definition.RecipientSummary, "RecipientSummary", 1000, errors);
        ValidateText(definition.SecurityMeasureSummary, "SecurityMeasureSummary", 2000, errors);
        ValidateText(definition.ControllerName, "ControllerName", 200, errors);
        ValidateText(definition.ControllerContactReference, "ControllerContactReference", 500, errors);
        ValidatePairedOptional(
            definition.ProcessorName,
            definition.ProcessorContactReference,
            "ProcessorName",
            "ProcessorContactReference",
            200,
            500,
            errors);
        ValidatePairedOptional(
            definition.DpoName,
            definition.DpoContactReference,
            "DpoName",
            "DpoContactReference",
            200,
            500,
            errors);

        if (!Enum.IsDefined(definition.Classification))
        {
            errors.Add("Classification is invalid.");
        }

        if (definition.RetentionPolicyId <= 0)
        {
            errors.Add("RetentionPolicyId must be positive.");
        }

        if (definition.PrivacyNoticeVersionId <= 0)
        {
            errors.Add("PrivacyNoticeVersionId must be positive.");
        }

        if (!Enum.IsDefined(definition.RiskLevel))
        {
            errors.Add("RiskLevel is invalid.");
        }

        if (!Enum.IsDefined(definition.DpiaStatus))
        {
            errors.Add("DpiaStatus is invalid.");
        }

        if (definition.CrossBorderTransfer &&
            string.IsNullOrWhiteSpace(definition.TransferDestinationSummary))
        {
            errors.Add("TransferDestinationSummary is required for cross-border processing.");
        }

        ValidateOptionalText(
            definition.TransferDestinationSummary,
            "TransferDestinationSummary",
            1000,
            errors);

        if (RequiresDpia(
                definition.RiskLevel,
                definition.Classification,
                definition.CrossBorderTransfer) &&
            definition.DpiaStatus == PrivacyDpiaStatus.NotRequired)
        {
            errors.Add(
                definition.RiskLevel == PrivacyProcessingRiskLevel.High
                    ? "High-risk processing must trigger DPIA governance."
                    : "Sensitive-personal, restricted, or cross-border processing must trigger DPIA governance.");
        }

        if (definition.DpiaStatus == PrivacyDpiaStatus.Completed &&
            string.IsNullOrWhiteSpace(definition.DpiaReference))
        {
            errors.Add("DpiaReference is required when DPIA status is Completed.");
        }

        ValidateOptionalText(definition.DpiaReference, "DpiaReference", 500, errors);
        ValidateEffectiveDates(definition.EffectiveFrom, definition.EffectiveTo, errors);
        return errors;
    }

    public static IReadOnlyList<string> ValidateConsentGrant(
        PrivacyConsentGrantDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();

        if (definition.ProcessingActivityId <= 0)
        {
            errors.Add("ProcessingActivityId must be positive.");
        }

        if (definition.PrivacyNoticeVersionId <= 0)
        {
            errors.Add("PrivacyNoticeVersionId must be positive.");
        }

        ValidateCode(definition.SubjectType, "SubjectType", 100, errors);

        if (definition.SubjectId <= 0)
        {
            errors.Add("SubjectId must be positive.");
        }

        ValidateText(definition.EvidenceReference, "EvidenceReference", 500, errors);

        if (definition.GrantedAtUtc.Kind != DateTimeKind.Utc)
        {
            errors.Add("GrantedAtUtc must be expressed in UTC.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateWithdrawal(
        string? reason,
        DateTime withdrawnAtUtc)
    {
        var errors = new List<string>();
        ValidateText(reason, "WithdrawalReason", 1000, errors);

        if (withdrawnAtUtc.Kind != DateTimeKind.Utc)
        {
            errors.Add("WithdrawnAtUtc must be expressed in UTC.");
        }

        return errors;
    }

    public static bool RequiresDpia(PrivacyProcessingRiskLevel riskLevel) =>
        RequiresDpia(
            riskLevel,
            DataClassification.Internal,
            false);

    public static bool RequiresDpia(
        PrivacyProcessingRiskLevel riskLevel,
        DataClassification classification,
        bool crossBorderTransfer)
    {
        if (!Enum.IsDefined(riskLevel))
        {
            throw new ArgumentOutOfRangeException(nameof(riskLevel));
        }

        if (!Enum.IsDefined(classification))
        {
            throw new ArgumentOutOfRangeException(nameof(classification));
        }

        return riskLevel == PrivacyProcessingRiskLevel.High ||
            classification is DataClassification.SensitivePersonal or DataClassification.Restricted ||
            crossBorderTransfer;
    }

    private static bool IsSha256Hex(string? value) =>
        value is { Length: 64 } &&
        value.All(character => Uri.IsHexDigit(character));

    private static void ValidateEffectiveDates(
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        List<string> errors)
    {
        if (effectiveFrom == default)
        {
            errors.Add("EffectiveFrom is required.");
        }

        if (effectiveTo is { } to && to < effectiveFrom)
        {
            errors.Add("EffectiveTo must be on or after EffectiveFrom.");
        }
    }

    private static void ValidateCode(
        string? value,
        string field,
        int maxLength,
        ICollection<string> errors)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            errors.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{field} is required."));
        }
        else if (normalized.Length > maxLength)
        {
            errors.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{field} must not exceed {maxLength} characters."));
        }
    }

    private static void ValidateText(
        string? value,
        string field,
        int maxLength,
        ICollection<string> errors) =>
        ValidateCode(value, field, maxLength, errors);

    private static void ValidateOptionalText(
        string? value,
        string field,
        int maxLength,
        List<string> errors)
    {
        if (value?.Trim() is { Length: > 0 } normalized &&
            normalized.Length > maxLength)
        {
            errors.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{field} must not exceed {maxLength} characters."));
        }
    }

    private static void ValidatePairedOptional(
        string? name,
        string? contact,
        string nameField,
        string contactField,
        int nameMax,
        int contactMax,
        List<string> errors)
    {
        var hasName = !string.IsNullOrWhiteSpace(name);
        var hasContact = !string.IsNullOrWhiteSpace(contact);

        if (hasName != hasContact)
        {
            errors.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{nameField} and {contactField} must be supplied together."));
            return;
        }

        if (hasName)
        {
            ValidateText(name, nameField, nameMax, errors);
            ValidateText(contact, contactField, contactMax, errors);
        }
    }
}
