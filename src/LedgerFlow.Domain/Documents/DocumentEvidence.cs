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

    private static readonly byte[] PdfMagic = [0x25, 0x50, 0x44, 0x46, 0x2D]; // %PDF-
    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegMagic = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] TiffLittleEndianMagic = [0x49, 0x49, 0x2A, 0x00];
    private static readonly byte[] TiffBigEndianMagic = [0x4D, 0x4D, 0x00, 0x2A];
    private static readonly byte[] ZipMagic = [0x50, 0x4B, 0x03, 0x04];

    private static readonly Dictionary<string, string[]> AllowedMimeTypesByExtension =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = ["application/pdf"],
            [".png"] = ["image/png"],
            [".jpg"] = ["image/jpeg"],
            [".jpeg"] = ["image/jpeg"],
            [".tif"] = ["image/tiff"],
            [".tiff"] = ["image/tiff"],
            [".docx"] = ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"],
            [".xlsx"] = ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"],
            [".csv"] = ["text/csv", "application/csv"],
            [".txt"] = ["text/plain"]
        };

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

        var errors = ValidateStoredVersion(
                definition.VersionNumber,
                definition.DocumentType,
                definition.FileName,
                definition.ContentType,
                definition.ContentLengthBytes,
                definition.ContentHashSha256,
                maximumContentLengthBytes)
            .ToList();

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

    public static IReadOnlyList<string> ValidateStoredVersion(
        int versionNumber,
        string documentType,
        string fileName,
        string contentType,
        long contentLengthBytes,
        string contentHashSha256,
        long maximumContentLengthBytes)
    {
        if (maximumContentLengthBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumContentLengthBytes),
                "Maximum content length must be positive.");
        }

        var errors = new List<string>();

        if (versionNumber <= 0)
        {
            errors.Add("VersionNumber must be positive.");
        }

        ValidateRequired(
            documentType,
            "DocumentType",
            MaximumDocumentTypeLength,
            errors);
        ValidateRequired(
            fileName,
            "FileName",
            MaximumFileNameLength,
            errors);
        ValidateRequired(
            contentType,
            "ContentType",
            MaximumContentTypeLength,
            errors);

        if (!string.IsNullOrWhiteSpace(fileName) && !string.IsNullOrWhiteSpace(contentType))
        {
            ValidateAllowedType(fileName, contentType, errors);
        }

        if (contentLengthBytes <= 0)
        {
            errors.Add("ContentLengthBytes must be positive.");
        }
        else if (contentLengthBytes > maximumContentLengthBytes)
        {
            errors.Add(
                $"ContentLengthBytes must not exceed {maximumContentLengthBytes} bytes.");
        }

        if (!IsSha256Hex(contentHashSha256))
        {
            errors.Add(
                "ContentHashSha256 must be a 64-character hexadecimal SHA-256 value.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateContentSignature(
        string fileName,
        string contentType,
        ReadOnlySpan<byte> headerBytes)
    {
        var errors = new List<string>();
        ValidateAllowedType(fileName, contentType, errors);
        if (errors.Count > 0)
        {
            return errors;
        }

        var extension = Path.GetExtension(fileName.Trim());
        var matches = extension.ToLowerInvariant() switch
        {
            ".pdf" => StartsWith(headerBytes, PdfMagic),
            ".png" => StartsWith(headerBytes, PngMagic),
            ".jpg" or ".jpeg" => StartsWith(headerBytes, JpegMagic),
            ".tif" or ".tiff" => StartsWith(headerBytes, TiffLittleEndianMagic) ||
                                 StartsWith(headerBytes, TiffBigEndianMagic),
            ".docx" or ".xlsx" => StartsWith(headerBytes, ZipMagic),
            ".csv" or ".txt" => IsSafeTextHeader(headerBytes),
            _ => false
        };

        if (!matches)
        {
            errors.Add(
                $"File content signature does not match the declared file extension '{extension}'.");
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

    private static void ValidateAllowedType(
        string fileName,
        string contentType,
        List<string> errors)
    {
        var extension = Path.GetExtension(fileName.Trim());
        if (string.IsNullOrWhiteSpace(extension) ||
            !AllowedMimeTypesByExtension.TryGetValue(extension, out var allowedMimeTypes))
        {
            errors.Add(
                $"File extension '{extension}' is not permitted for document evidence.");
            return;
        }

        var mediaType = NormalizeMediaType(contentType);
        if (!allowedMimeTypes.Contains(mediaType, StringComparer.OrdinalIgnoreCase))
        {
            errors.Add(
                $"ContentType '{mediaType}' is not permitted for file extension '{extension}'.");
        }
    }

    private static string NormalizeMediaType(string contentType)
    {
        var trimmed = contentType.Trim();
        var parameterSeparator = trimmed.IndexOf(';', StringComparison.Ordinal);
        return parameterSeparator >= 0
            ? trimmed[..parameterSeparator].Trim()
            : trimmed;
    }

    private static bool StartsWith(ReadOnlySpan<byte> headerBytes, byte[] magic) =>
        headerBytes.Length >= magic.Length &&
        headerBytes[..magic.Length].SequenceEqual(magic);

    private static bool IsSafeTextHeader(ReadOnlySpan<byte> headerBytes)
    {
        if (headerBytes.IsEmpty)
        {
            return false;
        }

        foreach (var value in headerBytes)
        {
            if (value == 0x00)
            {
                return false;
            }

            if (value < 0x20 && value is not 0x09 and not 0x0A and not 0x0D)
            {
                return false;
            }
        }

        return true;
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
