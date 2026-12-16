using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LedgerFlow.Application.Integrations;

public static class IntegrationImportFailureCodes
{
    public const string UnsupportedFormat = "UNSUPPORTED_IMPORT_FORMAT";
    public const string EmptyDocument = "IMPORT_DOCUMENT_EMPTY";
    public const string DocumentTooLarge = "IMPORT_DOCUMENT_TOO_LARGE";
    public const string ArchiveTooLarge = "IMPORT_ARCHIVE_TOO_LARGE";
    public const string ArchiveInvalid = "IMPORT_ARCHIVE_INVALID";
    public const string WorksheetMissing = "IMPORT_WORKSHEET_MISSING";
    public const string WorksheetAmbiguous = "IMPORT_WORKSHEET_AMBIGUOUS";
    public const string FormulaNotAllowed = "IMPORT_FORMULA_NOT_ALLOWED";
    public const string InvalidEncoding = "IMPORT_ENCODING_INVALID";
    public const string MalformedCsv = "IMPORT_CSV_MALFORMED";
    public const string TooManyRows = "IMPORT_TOO_MANY_ROWS";
    public const string TooManyColumns = "IMPORT_TOO_MANY_COLUMNS";
    public const string CellTooLarge = "IMPORT_CELL_TOO_LARGE";
    public const string HeaderMissing = "IMPORT_HEADER_MISSING";
    public const string HeaderDuplicate = "IMPORT_HEADER_DUPLICATE";
    public const string RequiredHeaderMissing = "IMPORT_REQUIRED_HEADER_MISSING";
    public const string IdentityHeaderMissing = "IMPORT_IDENTITY_HEADER_MISSING";
    public const string UnmappedHeader = "IMPORT_UNMAPPED_HEADER";
    public const string ColumnCountMismatch = "IMPORT_COLUMN_COUNT_MISMATCH";
    public const string RequiredValueMissing = "IMPORT_REQUIRED_VALUE_MISSING";
    public const string IdentityValueMissing = "IMPORT_IDENTITY_VALUE_MISSING";
}

public sealed class IntegrationImportReadLimits
{
    public static IntegrationImportReadLimits SafeDefault { get; } = new(
        maxDocumentBytes: 10 * 1024 * 1024,
        maxExpandedBytes: 40 * 1024 * 1024,
        maxArchiveEntries: 512,
        maxRows: 50_000,
        maxColumns: 256,
        maxCellCharacters: 32_768);

    public IntegrationImportReadLimits(
        int maxDocumentBytes,
        int maxExpandedBytes,
        int maxArchiveEntries,
        int maxRows,
        int maxColumns,
        int maxCellCharacters)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDocumentBytes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxDocumentBytes, 25 * 1024 * 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxExpandedBytes, maxDocumentBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxExpandedBytes, 100 * 1024 * 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxArchiveEntries, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxArchiveEntries, 4_096);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRows, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxRows, 250_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColumns, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxColumns, 1_024);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCellCharacters, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxCellCharacters, 131_072);

        MaxDocumentBytes = maxDocumentBytes;
        MaxExpandedBytes = maxExpandedBytes;
        MaxArchiveEntries = maxArchiveEntries;
        MaxRows = maxRows;
        MaxColumns = maxColumns;
        MaxCellCharacters = maxCellCharacters;
    }

    public int MaxDocumentBytes { get; }

    public int MaxExpandedBytes { get; }

    public int MaxArchiveEntries { get; }

    public int MaxRows { get; }

    public int MaxColumns { get; }

    public int MaxCellCharacters { get; }
}

public sealed record IntegrationTabularReadRequest(
    string FileName,
    string? ContentType,
    string? WorksheetName);

public sealed record IntegrationTabularRow(
    int SourceRowNumber,
    IReadOnlyList<string> Values);

public sealed class IntegrationTabularDocument
{
    public IntegrationTabularDocument(
        IReadOnlyList<string> headers,
        IReadOnlyList<IntegrationTabularRow> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);

        Headers = Array.AsReadOnly(headers.ToArray());
        Rows = Array.AsReadOnly(rows.ToArray());
    }

    public IReadOnlyList<string> Headers { get; }

    public IReadOnlyList<IntegrationTabularRow> Rows { get; }
}

public sealed record IntegrationTabularReadResult(
    IntegrationTabularDocument? Document,
    string? FailureCode)
{
    public bool Succeeded => Document is not null && FailureCode is null;

    public static IntegrationTabularReadResult Success(
        IntegrationTabularDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new IntegrationTabularReadResult(document, null);
    }

    public static IntegrationTabularReadResult Failure(string failureCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureCode);
        return new IntegrationTabularReadResult(null, failureCode);
    }
}

public interface IIntegrationTabularReader
{
    bool CanRead(IntegrationTabularReadRequest request);

    IntegrationTabularReadResult Read(
        ReadOnlyMemory<byte> content,
        IntegrationTabularReadRequest request,
        IntegrationImportReadLimits limits,
        CancellationToken cancellationToken);
}

public interface IIntegrationTabularReaderResolver
{
    IIntegrationTabularReader? Resolve(IntegrationTabularReadRequest request);
}

public sealed class IntegrationTabularReaderRegistry : IIntegrationTabularReaderResolver
{
    private readonly IReadOnlyList<IIntegrationTabularReader> readers;

    public IntegrationTabularReaderRegistry(
        IEnumerable<IIntegrationTabularReader> readers)
    {
        ArgumentNullException.ThrowIfNull(readers);
        this.readers = Array.AsReadOnly(readers.ToArray());
    }

    public IIntegrationTabularReader? Resolve(
        IntegrationTabularReadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        IIntegrationTabularReader? match = null;
        foreach (var reader in readers)
        {
            if (!reader.CanRead(request))
            {
                continue;
            }

            if (match is not null)
            {
                throw new InvalidOperationException(
                    "More than one integration tabular reader matches the import request.");
            }

            match = reader;
        }

        return match;
    }
}

public sealed class IntegrationImportColumnMapping
{
    public IntegrationImportColumnMapping(
        string sourceColumn,
        string targetField,
        bool required)
    {
        SourceColumn = IntegrationImportText.NormalizeHeader(
            sourceColumn,
            nameof(sourceColumn));
        TargetField = IntegrationIdentifiers.NormalizeToken(
            targetField,
            nameof(targetField),
            64);

        if (IntegrationSecretRedactor.IsSensitiveKey(TargetField))
        {
            throw new ArgumentException(
                "Credential-like or secret target fields are not permitted in integration import staging.",
                nameof(targetField));
        }

        Required = required;
    }

    public string SourceColumn { get; }

    public string TargetField { get; }

    public bool Required { get; }
}

public sealed class IntegrationImportMappingProfile
{
    public IntegrationImportMappingProfile(
        string profileKey,
        IntegrationContractVersion version,
        IEnumerable<IntegrationImportColumnMapping> mappings,
        IEnumerable<string> identitySourceColumns,
        bool rejectUnmappedColumns = false,
        string? worksheetName = null)
    {
        ProfileKey = IntegrationIdentifiers.NormalizeToken(
            profileKey,
            nameof(profileKey),
            64);
        Version = version;

        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(identitySourceColumns);

        var mappingList = mappings.ToArray();
        if (mappingList.Length == 0)
        {
            throw new ArgumentException(
                "At least one integration import column mapping is required.",
                nameof(mappings));
        }

        var sourceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targetNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mapping in mappingList)
        {
            ArgumentNullException.ThrowIfNull(mapping);
            if (!sourceNames.Add(mapping.SourceColumn))
            {
                throw new ArgumentException(
                    "Integration import mapping source columns must be unique.",
                    nameof(mappings));
            }

            if (!targetNames.Add(mapping.TargetField))
            {
                throw new ArgumentException(
                    "Integration import mapping target fields must be unique.",
                    nameof(mappings));
            }
        }

        var identityColumns = identitySourceColumns
            .Select(value => IntegrationImportText.NormalizeHeader(
                value,
                nameof(identitySourceColumns)))
            .ToArray();

        if (identityColumns.Length == 0)
        {
            throw new ArgumentException(
                "At least one stable identity source column is required.",
                nameof(identitySourceColumns));
        }

        if (identityColumns.Length > 16)
        {
            throw new ArgumentOutOfRangeException(
                nameof(identitySourceColumns),
                "No more than sixteen identity source columns are permitted.");
        }

        var identitySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in identityColumns)
        {
            if (!identitySet.Add(column))
            {
                throw new ArgumentException(
                    "Integration import identity source columns must be unique.",
                    nameof(identitySourceColumns));
            }

            if (IntegrationSecretRedactor.IsSensitiveKey(column))
            {
                throw new ArgumentException(
                    "Credential-like or secret source columns cannot define import identity.",
                    nameof(identitySourceColumns));
            }
        }

        Mappings = Array.AsReadOnly(mappingList);
        IdentitySourceColumns = Array.AsReadOnly(identityColumns);
        RejectUnmappedColumns = rejectUnmappedColumns;
        WorksheetName = IntegrationImportText.NormalizeOptionalWorksheetName(
            worksheetName);
    }

    public string ProfileKey { get; }

    public IntegrationContractVersion Version { get; }

    public IReadOnlyList<IntegrationImportColumnMapping> Mappings { get; }

    public IReadOnlyList<string> IdentitySourceColumns { get; }

    public bool RejectUnmappedColumns { get; }

    public string? WorksheetName { get; }
}

public enum IntegrationImportRowStatus
{
    Staged = 0,
    Duplicate = 1,
    Rejected = 2
}

public sealed record IntegrationImportRowResult(
    int SourceRowNumber,
    IntegrationImportRowStatus Status,
    string? FailureCode,
    string? SourceRowIdentitySha256,
    long? InboxMessageId);

public enum IntegrationImportStageStatus
{
    Staged = 0,
    PartiallyStaged = 1,
    Duplicate = 2,
    Rejected = 3
}

public sealed record IntegrationImportStageResult(
    IntegrationImportStageStatus Status,
    string SourceDocumentHashSha256,
    int TotalRows,
    int StagedRows,
    int DuplicateRows,
    int RejectedRows,
    string? FailureCode,
    IReadOnlyList<IntegrationImportRowResult> Rows);

public sealed class IntegrationImportStageRequest
{
    private readonly byte[] content;

    public IntegrationImportStageRequest(
        long companyId,
        string systemKey,
        Guid correlationId,
        string fileName,
        string? contentType,
        IntegrationImportMappingProfile mappingProfile,
        ReadOnlyMemory<byte> content)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(companyId, 1);
        if (correlationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Correlation ID may not be empty.",
                nameof(correlationId));
        }

        ArgumentNullException.ThrowIfNull(mappingProfile);

        CompanyId = companyId;
        SystemKey = IntegrationIdentifiers.NormalizeSystemKey(systemKey);
        CorrelationId = correlationId;
        FileName = IntegrationImportText.NormalizeFileName(fileName);
        ContentType = IntegrationImportText.NormalizeOptionalContentType(
            contentType);
        MappingProfile = mappingProfile;
        this.content = content.ToArray();
    }

    public long CompanyId { get; }

    public string SystemKey { get; }

    public Guid CorrelationId { get; }

    public string FileName { get; }

    public string? ContentType { get; }

    public IntegrationImportMappingProfile MappingProfile { get; }

    public ReadOnlyMemory<byte> Content => content;

    public override string ToString() =>
        string.Concat(
            "IntegrationImportStageRequest { CompanyId = ",
            CompanyId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ", SystemKey = ",
            SystemKey,
            ", CorrelationId = ",
            CorrelationId.ToString(),
            ", FileName = ",
            FileName,
            ", ContentBytes = ",
            content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            " }");
}

public sealed class IntegrationImportStagingService(
    IIntegrationStateStore stateStore,
    IIntegrationTabularReaderResolver readerResolver,
    TimeProvider timeProvider,
    IntegrationImportReadLimits limits)
{
    public async Task<IntegrationImportStageResult> StageAsync(
        IntegrationImportStageRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var sourceHash = IntegrationImportHash.Compute(request.Content.Span);
        if (request.Content.Length == 0)
        {
            return await RejectDocumentAsync(
                request,
                sourceHash,
                IntegrationImportFailureCodes.EmptyDocument,
                cancellationToken);
        }

        if (request.Content.Length > limits.MaxDocumentBytes)
        {
            return await RejectDocumentAsync(
                request,
                sourceHash,
                IntegrationImportFailureCodes.DocumentTooLarge,
                cancellationToken);
        }

        var readRequest = new IntegrationTabularReadRequest(
            request.FileName,
            request.ContentType,
            request.MappingProfile.WorksheetName);

        var reader = readerResolver.Resolve(readRequest);
        if (reader is null)
        {
            return await RejectDocumentAsync(
                request,
                sourceHash,
                IntegrationImportFailureCodes.UnsupportedFormat,
                cancellationToken);
        }

        var readResult = reader.Read(
            request.Content,
            readRequest,
            limits,
            cancellationToken);

        if (!readResult.Succeeded)
        {
            return await RejectDocumentAsync(
                request,
                sourceHash,
                readResult.FailureCode ?? IntegrationImportFailureCodes.UnsupportedFormat,
                cancellationToken);
        }

        var document = readResult.Document
            ?? throw new InvalidOperationException(
                "Successful tabular import read did not include a document.");

        var headerResolution = ResolveHeaders(
            document.Headers,
            request.MappingProfile);
        if (headerResolution.FailureCode is not null)
        {
            return await RejectDocumentAsync(
                request,
                sourceHash,
                headerResolution.FailureCode,
                cancellationToken);
        }

        var headerIndexes = headerResolution.Indexes
            ?? throw new InvalidOperationException(
                "Successful import header resolution did not include indexes.");

        var rowResults = new List<IntegrationImportRowResult>(
            document.Rows.Count);
        var runIdentities = new HashSet<string>(StringComparer.Ordinal);
        var stagedRows = 0;
        var duplicateRows = 0;
        var rejectedRows = 0;

        foreach (var row in document.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (row.Values.Count > document.Headers.Count)
            {
                rowResults.Add(
                    RejectedRow(
                        row.SourceRowNumber,
                        IntegrationImportFailureCodes.ColumnCountMismatch));
                rejectedRows++;
                continue;
            }

            var mappedFields = new SortedDictionary<string, string>(
                StringComparer.Ordinal);
            var rowRejected = false;

            foreach (var mapping in request.MappingProfile.Mappings)
            {
                var value = headerIndexes.TryGetValue(
                        mapping.SourceColumn,
                        out var sourceIndex)
                    ? GetRowValue(row, sourceIndex)
                    : string.Empty;

                if (mapping.Required && string.IsNullOrWhiteSpace(value))
                {
                    rowResults.Add(
                        RejectedRow(
                            row.SourceRowNumber,
                            IntegrationImportFailureCodes.RequiredValueMissing));
                    rejectedRows++;
                    rowRejected = true;
                    break;
                }

                mappedFields.Add(
                    mapping.TargetField,
                    IntegrationImportText.NormalizeCell(value));
            }

            if (rowRejected)
            {
                continue;
            }

            var identityValues = new List<string>(
                request.MappingProfile.IdentitySourceColumns.Count);
            foreach (var identityColumn in request.MappingProfile.IdentitySourceColumns)
            {
                var sourceIndex = headerIndexes[identityColumn];
                var value = IntegrationImportText.NormalizeCell(
                    GetRowValue(row, sourceIndex));

                if (string.IsNullOrWhiteSpace(value))
                {
                    rowResults.Add(
                        RejectedRow(
                            row.SourceRowNumber,
                            IntegrationImportFailureCodes.IdentityValueMissing));
                    rejectedRows++;
                    rowRejected = true;
                    break;
                }

                identityValues.Add(value);
            }

            if (rowRejected)
            {
                continue;
            }

            var rowIdentity = ComputeRowIdentity(
                request.SystemKey,
                request.MappingProfile,
                identityValues);

            if (!runIdentities.Add(rowIdentity))
            {
                rowResults.Add(
                    new IntegrationImportRowResult(
                        row.SourceRowNumber,
                        IntegrationImportRowStatus.Duplicate,
                        null,
                        rowIdentity,
                        null));
                duplicateRows++;
                continue;
            }

            var payload = SerializeCanonicalPayload(
                request.MappingProfile,
                sourceHash,
                row.SourceRowNumber,
                rowIdentity,
                mappedFields);
            var payloadHash = IntegrationImportHash.Compute(payload);
            var externalId = string.Concat(
                "IMPORT:",
                request.MappingProfile.ProfileKey,
                ":",
                request.MappingProfile.Version.ToString(),
                ":",
                rowIdentity);
            var canonicalReference = new CanonicalExternalReference(
                request.SystemKey,
                externalId);

            var write = await stateStore.TryAddInboxAsync(
                new IntegrationInboxWrite(
                    request.CompanyId,
                    request.SystemKey,
                    canonicalReference.ExternalId,
                    canonicalReference.IdentityKeySha256,
                    request.CorrelationId,
                    request.MappingProfile.Version,
                    payload,
                    payloadHash,
                    timeProvider.GetUtcNow().UtcDateTime),
                cancellationToken);

            if (write.Status == IntegrationStateWriteStatus.Duplicate)
            {
                rowResults.Add(
                    new IntegrationImportRowResult(
                        row.SourceRowNumber,
                        IntegrationImportRowStatus.Duplicate,
                        null,
                        rowIdentity,
                        write.Id));
                duplicateRows++;
            }
            else
            {
                rowResults.Add(
                    new IntegrationImportRowResult(
                        row.SourceRowNumber,
                        IntegrationImportRowStatus.Staged,
                        null,
                        rowIdentity,
                        write.Id));
                stagedRows++;
            }
        }

        var status = DetermineStageStatus(
            stagedRows,
            duplicateRows,
            rejectedRows);
        var auditEvent = status switch
        {
            IntegrationImportStageStatus.Staged => "IMPORT_STAGED",
            IntegrationImportStageStatus.PartiallyStaged => "IMPORT_PARTIAL",
            IntegrationImportStageStatus.Duplicate => "IMPORT_DUPLICATE",
            IntegrationImportStageStatus.Rejected => "IMPORT_REJECTED",
            _ => throw new InvalidOperationException(
                "Unknown integration import stage status.")
        };

        await AppendAuditAsync(
            request,
            sourceHash,
            auditEvent,
            status,
            stagedRows,
            duplicateRows,
            rejectedRows,
            cancellationToken);

        return new IntegrationImportStageResult(
            status,
            sourceHash,
            document.Rows.Count,
            stagedRows,
            duplicateRows,
            rejectedRows,
            null,
            Array.AsReadOnly(rowResults.ToArray()));
    }

    private async Task<IntegrationImportStageResult> RejectDocumentAsync(
        IntegrationImportStageRequest request,
        string sourceHash,
        string failureCode,
        CancellationToken cancellationToken)
    {
        await AppendAuditAsync(
            request,
            sourceHash,
            "IMPORT_DOCUMENT_REJECTED",
            IntegrationImportStageStatus.Rejected,
            stagedRows: 0,
            duplicateRows: 0,
            rejectedRows: 0,
            cancellationToken);

        return new IntegrationImportStageResult(
            IntegrationImportStageStatus.Rejected,
            sourceHash,
            0,
            0,
            0,
            0,
            failureCode,
            Array.Empty<IntegrationImportRowResult>());
    }

    private async Task AppendAuditAsync(
        IntegrationImportStageRequest request,
        string sourceHash,
        string eventType,
        IntegrationImportStageStatus status,
        int stagedRows,
        int duplicateRows,
        int rejectedRows,
        CancellationToken cancellationToken)
    {
        var summary = string.Join(
            "|",
            sourceHash,
            request.MappingProfile.ProfileKey,
            request.MappingProfile.Version.ToString(),
            ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture),
            stagedRows.ToString(System.Globalization.CultureInfo.InvariantCulture),
            duplicateRows.ToString(System.Globalization.CultureInfo.InvariantCulture),
            rejectedRows.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var detailHash = IntegrationImportHash.Compute(
            Encoding.UTF8.GetBytes(summary));

        await stateStore.AppendAuditAsync(
            new IntegrationAuditWrite(
                request.CompanyId,
                request.CorrelationId,
                request.SystemKey,
                eventType,
                "ImportDocument",
                null,
                detailHash,
                null,
                timeProvider.GetUtcNow().UtcDateTime),
            cancellationToken);
    }

    private static IntegrationImportStageStatus DetermineStageStatus(
        int stagedRows,
        int duplicateRows,
        int rejectedRows)
    {
        if (stagedRows > 0 && duplicateRows == 0 && rejectedRows == 0)
        {
            return IntegrationImportStageStatus.Staged;
        }

        if (stagedRows > 0)
        {
            return IntegrationImportStageStatus.PartiallyStaged;
        }

        if (duplicateRows > 0 && rejectedRows == 0)
        {
            return IntegrationImportStageStatus.Duplicate;
        }

        return IntegrationImportStageStatus.Rejected;
    }

    private static IntegrationImportHeaderResolution ResolveHeaders(
        IReadOnlyList<string> headers,
        IntegrationImportMappingProfile profile)
    {
        if (headers.Count == 0)
        {
            return IntegrationImportHeaderResolution.Failure(
                IntegrationImportFailureCodes.HeaderMissing);
        }

        var indexes = new Dictionary<string, int>(
            StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < headers.Count; index++)
        {
            string normalized;
            try
            {
                normalized = IntegrationImportText.NormalizeHeader(
                    headers[index],
                    nameof(headers));
            }
            catch (ArgumentException)
            {
                return IntegrationImportHeaderResolution.Failure(
                    IntegrationImportFailureCodes.HeaderMissing);
            }

            if (!indexes.TryAdd(normalized, index))
            {
                return IntegrationImportHeaderResolution.Failure(
                    IntegrationImportFailureCodes.HeaderDuplicate);
            }
        }

        foreach (var mapping in profile.Mappings)
        {
            if (mapping.Required && !indexes.ContainsKey(mapping.SourceColumn))
            {
                return IntegrationImportHeaderResolution.Failure(
                    IntegrationImportFailureCodes.RequiredHeaderMissing);
            }
        }

        foreach (var identityColumn in profile.IdentitySourceColumns)
        {
            if (!indexes.ContainsKey(identityColumn))
            {
                return IntegrationImportHeaderResolution.Failure(
                    IntegrationImportFailureCodes.IdentityHeaderMissing);
            }
        }

        if (profile.RejectUnmappedColumns)
        {
            var allowed = new HashSet<string>(
                profile.Mappings.Select(mapping => mapping.SourceColumn),
                StringComparer.OrdinalIgnoreCase);
            allowed.UnionWith(profile.IdentitySourceColumns);

            if (indexes.Keys.Any(header => !allowed.Contains(header)))
            {
                return IntegrationImportHeaderResolution.Failure(
                    IntegrationImportFailureCodes.UnmappedHeader);
            }
        }

        return IntegrationImportHeaderResolution.Success(indexes);
    }

    private static IntegrationImportRowResult RejectedRow(
        int sourceRowNumber,
        string failureCode) =>
        new(
            sourceRowNumber,
            IntegrationImportRowStatus.Rejected,
            failureCode,
            null,
            null);

    private static string GetRowValue(
        IntegrationTabularRow row,
        int index) =>
        index < row.Values.Count
            ? row.Values[index]
            : string.Empty;

    private static string ComputeRowIdentity(
        string systemKey,
        IntegrationImportMappingProfile profile,
        List<string> identityValues)
    {
        var builder = new StringBuilder();
        builder.Append(systemKey);
        builder.Append('\u001F');
        builder.Append(profile.ProfileKey);
        builder.Append('\u001F');
        builder.Append(profile.Version.ToString());

        for (var index = 0; index < profile.IdentitySourceColumns.Count; index++)
        {
            builder.Append('\u001F');
            builder.Append(profile.IdentitySourceColumns[index].ToUpperInvariant());
            builder.Append('=');
            builder.Append(identityValues[index]);
        }

        return IntegrationImportHash.Compute(
            Encoding.UTF8.GetBytes(builder.ToString()));
    }

    private static byte[] SerializeCanonicalPayload(
        IntegrationImportMappingProfile profile,
        string sourceDocumentHashSha256,
        int sourceRowNumber,
        string sourceRowIdentitySha256,
        SortedDictionary<string, string> fields) =>
        JsonSerializer.SerializeToUtf8Bytes(
            new IntegrationCanonicalImportPayload(
                profile.ProfileKey,
                profile.Version.ToString(),
                sourceDocumentHashSha256,
                sourceRowNumber,
                sourceRowIdentitySha256,
                fields));

    private sealed record IntegrationCanonicalImportPayload(
        string ProfileKey,
        string ProfileVersion,
        string SourceDocumentHashSha256,
        int SourceRowNumber,
        string SourceRowIdentitySha256,
        SortedDictionary<string, string> Fields);

    private sealed record IntegrationImportHeaderResolution(
        IReadOnlyDictionary<string, int>? Indexes,
        string? FailureCode)
    {
        public static IntegrationImportHeaderResolution Success(
            Dictionary<string, int> indexes) =>
            new(
                new ReadOnlyDictionary<string, int>(indexes),
                null);

        public static IntegrationImportHeaderResolution Failure(
            string failureCode) =>
            new(null, failureCode);
    }
}

internal static class IntegrationImportHash
{
    public static string Compute(ReadOnlySpan<byte> content) =>
        Convert.ToHexString(SHA256.HashData(content));
}

internal static class IntegrationImportText
{
    public static string NormalizeHeader(
        string value,
        string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        var normalized = value
            .Normalize(NormalizationForm.FormKC)
            .Trim();

        if (normalized.Length > 128)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                "Import column names may not exceed 128 characters.");
        }

        if (normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Import column names may not contain control characters.",
                parameterName);
        }

        return normalized;
    }

    public static string NormalizeCell(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Normalize(NormalizationForm.FormKC).Trim();
    }

    public static string NormalizeFileName(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        var normalized = value.Replace('\\', '/').Trim();
        var lastSeparator = normalized.LastIndexOf('/');
        if (lastSeparator >= 0)
        {
            normalized = normalized[(lastSeparator + 1)..];
        }

        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.Length > 256 ||
            normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Import file name is invalid.",
                nameof(value));
        }

        return normalized;
    }

    public static string? NormalizeOptionalContentType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim();
        if (normalized.Length > 128 ||
            normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Import content type is invalid.",
                nameof(value));
        }

        return normalized;
    }

    public static string? NormalizeOptionalWorksheetName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Normalize(NormalizationForm.FormKC).Trim();
        if (normalized.Length > 128 ||
            normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Import worksheet name is invalid.",
                nameof(value));
        }

        return normalized;
    }
}
