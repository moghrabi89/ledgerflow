using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Domain.Documents;

public enum DocumentDeletionDecision : byte
{
    BlockedByLegalHold = 0,
    BlockedByRetention = 1,
    EligibleForControlledDeletion = 2
}

public sealed record DocumentEvidenceVersionDefinition(
    int VersionNumber,
    string DocumentType,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
    DataClassification RequestedClassification,
    int RequestedRetentionDays);

public sealed record DocumentEvidencePolicy(
    DataClassification Classification,
    int RetentionDays);

public static class DocumentEvidenceRules
{
    private const int MaximumRetentionDays = 36_500;
    private const int MaximumDocumentTypeLength = 100;
    private const int MaximumFileNameLength = 255;
    private const int MaximumContentTypeLength = 200;
    private const int MaximumRecordTypeLength = 100;

    public static IReadOnlyList<string> ValidateLinkedRecord(
        string recordType,
        long recordId)
    {
        var errors = new List<string>();

        ValidateRequired(
            recordType,
            "RecordType",
            MaximumRecordTypeLength,
            errors);

        if (recordId <= 0)
        {
            errors.Add("RecordId must be positive.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateVersion(
        DocumentEvidenceVersionDefinition definition,
        long maximumContentLengthBytes)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (maximumContentLengthBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumContentLengthBytes),
                "Maximum content length must be positive.");
        }

        var errors = new List<string>();

        if (definition.VersionNumber <= 0)
        {
            errors.Add("VersionNumber must be positive.");
        }

        ValidateRequired(
            definition.DocumentType,
            "DocumentType",
            MaximumDocumentTypeLength,
            errors);
        ValidateRequired(
            definition.FileName,
            "FileName",
            MaximumFileNameLength,
            errors);
        ValidateRequired(
            definition.ContentType,
            "ContentType",
            MaximumContentTypeLength,
            errors);

        if (definition.ContentLengthBytes <= 0)
        {
            errors.Add("ContentLengthBytes must be positive.");
        }
        else if (definition.ContentLengthBytes > maximumContentLengthBytes)
        {
            errors.Add(
                $"ContentLengthBytes must not exceed {maximumContentLengthBytes} bytes.");
        }

        if (!IsSha256Hex(definition.ContentHashSha256))
        {
            errors.Add(
                "ContentHashSha256 must be a 64-character hexadecimal SHA-256 value.");
        }

        if (!Enum.IsDefined(definition.RequestedClassification))
        {
            errors.Add("RequestedClassification is invalid.");
        }

        if (definition.RequestedRetentionDays is < 1 or > MaximumRetentionDays)
        {
            errors.Add(
                $"RequestedRetentionDays must be between 1 and {MaximumRetentionDays}.");
        }

        return errors;
    }

    public static DocumentEvidencePolicy ResolveInheritedPolicy(
        DataClassification parentClassification,
        DataClassification requestedClassification,
        int parentRetentionDays,
        int requestedRetentionDays) =>
        new(
            DataGovernanceRules.InheritClassification(
                parentClassification,
                requestedClassification),
            DataGovernanceRules.InheritRetentionDays(
                parentRetentionDays,
                requestedRetentionDays));

    public static bool IsValidNextVersion(
        int currentVersionNumber,
        int candidateVersionNumber) =>
        currentVersionNumber > 0 &&
        candidateVersionNumber == currentVersionNumber + 1;

    public static DocumentDeletionDecision ResolveDeletion(
        DateOnly retentionUntil,
        bool legalHoldActive,
        DateOnly asOfDate)
    {
        if (legalHoldActive)
        {
            return DocumentDeletionDecision.BlockedByLegalHold;
        }

        return asOfDate < retentionUntil
            ? DocumentDeletionDecision.BlockedByRetention
            : DocumentDeletionDecision.EligibleForControlledDeletion;
    }

    private static bool IsSha256Hex(string? value)
    {
        if (value is null || value.Length != 64)
        {
            return false;
        }

        foreach (var character in value)
        {
            var isDigit = character is >= '0' and <= '9';
            var isUpperHex = character is >= 'A' and <= 'F';
            var isLowerHex = character is >= 'a' and <= 'f';

            if (!isDigit && !isUpperHex && !isLowerHex)
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateRequired(
        string? value,
        string field,
        int maximumLength,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{field} is required.");
            return;
        }

        if (value.Trim().Length > maximumLength)
        {
            errors.Add($"{field} must not exceed {maximumLength} characters.");
        }
    }
}
