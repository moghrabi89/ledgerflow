using System.IO;
using System.Security.Cryptography;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Documents;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Documents;

public sealed record DocumentStorageOptions(
    string RootPath,
    long MaximumFileBytes);

public sealed record DocumentEvidenceActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record LinkedRecordEvidencePolicy(
    long PrivacyGovernedRecordId,
    string RecordType,
    long RecordId,
    DataClassification Classification,
    int RetentionDays,
    DateOnly RecordDate,
    DateOnly RetentionUntil,
    byte[] RecordRowVersion);

public sealed record DocumentEvidenceRecordPolicySnapshot(
    string RecordType,
    long RecordId,
    DataClassification Classification,
    DateOnly RetentionUntil);

public sealed record DocumentEvidenceVersionSnapshot(
    long Id,
    int VersionNumber,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
    string? MalwareScanEngine,
    string? MalwareScanSignatureVersion,
    DateTime? MalwareScannedAtUtc,
    DateTime UploadedAtUtc);

public sealed record DocumentEvidenceSnapshot(
    long Id,
    long PrivacyGovernedRecordId,
    string RecordType,
    long RecordId,
    string DocumentType,
    DataClassification Classification,
    DateOnly RetentionUntil,
    int CurrentVersionNumber,
    DocumentEvidenceVersionSnapshot LatestVersion,
    byte[] RowVersion);

public sealed record DocumentEvidenceBinaryDescriptor(
    long DocumentEvidenceId,
    int VersionNumber,
    DataClassification Classification,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
    string StorageKey,
    string? MalwareScanEngine,
    string? MalwareScanSignatureVersion,
    DateTime? MalwareScannedAtUtc);

public sealed record DocumentEvidenceDeletionCandidate(
    long DocumentEvidenceId,
    DataClassification Classification,
    bool DeletionPending,
    byte[] RowVersion);

public sealed record DocumentEvidenceDeletionPlan(
    long DocumentEvidenceId,
    IReadOnlyList<string> StorageKeys);

public sealed record CreateDocumentEvidencePersistenceCommand(
    long PrivacyGovernedRecordId,
    byte[] ExpectedRecordRowVersion,
    string RecordType,
    long RecordId,
    string DocumentType,
    DataClassification Classification,
    DateOnly RetentionUntil,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
    string StorageKey,
    string MalwareScanEngine,
    string? MalwareScanSignatureVersion,
    DateTime MalwareScannedAtUtc);

public sealed record AddDocumentEvidenceVersionPersistenceCommand(
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
    string StorageKey,
    string MalwareScanEngine,
    string? MalwareScanSignatureVersion,
    DateTime MalwareScannedAtUtc);

public enum DocumentEvidenceStoreStatus
{
    Success = 0,
    NotFound = 1,
    InvalidReference = 2,
    Conflict = 3,
    ConcurrencyConflict = 4,
    BlockedByLegalHold = 5,
    BlockedByRetention = 6
}

public enum DocumentEvidenceRestrictedAccessKind : byte
{
    MetadataView = 0,
    Download = 1
}

public sealed record DocumentEvidenceStoreResult<T>(
    DocumentEvidenceStoreStatus Status,
    T? Value);

public interface IDocumentEvidenceStore
{
    Task<LinkedRecordEvidencePolicy?> ResolveLinkedRecordPolicyAsync(
        long companyId,
        string recordType,
        long recordId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentEvidenceSnapshot>> ListAsync(
        long companyId,
        string recordType,
        long recordId,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceSnapshot?> GetAsync(
        long companyId,
        long documentEvidenceId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentEvidenceVersionSnapshot>> ListVersionsAsync(
        long companyId,
        long documentEvidenceId,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>> CreateAsync(
        DocumentEvidenceActor actor,
        CreateDocumentEvidencePersistenceCommand command,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>> AddVersionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        AddDocumentEvidenceVersionPersistenceCommand command,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceBinaryDescriptor?> GetBinaryDescriptorAsync(
        long companyId,
        long documentEvidenceId,
        int? versionNumber,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceDeletionCandidate?> GetDeletionCandidateAsync(
        long companyId,
        long documentEvidenceId,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceStoreResult<DocumentEvidenceDeletionPlan>> BeginDeletionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceStoreStatus> CompleteDeletionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        CancellationToken cancellationToken);

    Task RecordRestrictedAccessAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        DocumentEvidenceRestrictedAccessKind kind,
        int? versionNumber,
        string? contentHashSha256,
        CancellationToken cancellationToken);
}

public sealed record CreateDocumentEvidenceCommand(
    string RecordType,
    long RecordId,
    string DocumentType,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    Stream Content,
    DataClassification RequestedClassification,
    int RequestedRetentionDays,
    string? ExpectedHashSha256);

public sealed record AddDocumentEvidenceVersionCommand(
    long DocumentEvidenceId,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    Stream Content,
    string? ExpectedHashSha256);

public sealed record DeleteDocumentEvidenceCommand(
    long DocumentEvidenceId,
    string Reason,
    byte[] ExpectedRowVersion);

public sealed record DocumentEvidenceDownloadSnapshot(
    Stream Content,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
    int VersionNumber);

public enum DocumentEvidenceOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    StorageFailure = 5,
    IntegrityFault = 6,
    MalwareDetected = 7,
    MalwareScannerUnavailable = 8,
    LegalHoldBlocked = 9,
    RetentionBlocked = 10,
    GovernanceUnavailable = 11
}

public sealed record DocumentEvidenceResult<T>(
    DocumentEvidenceOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed class DocumentEvidenceService(
    IDocumentEvidenceStore store,
    IDocumentBinaryStore binaryStore,
    IDocumentMalwareScanner malwareScanner,
    DocumentStorageOptions storageOptions,
    IDocumentEvidenceGovernanceProvisioner? governanceProvisioner = null)
{
    private static readonly string PlaceholderHash = new('0', 64);

    public async Task<DocumentEvidenceResult<DocumentEvidenceRecordPolicySnapshot>> GetPolicyAsync(
        DocumentEvidenceActor actor,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!Has(actor, PermissionKeys.DocumentsView))
        {
            return Forbidden<DocumentEvidenceRecordPolicySnapshot>();
        }

        var validation = DocumentEvidenceRules.ValidateLinkedRecord(recordType, recordId);
        if (validation.Count > 0)
        {
            return Invalid<DocumentEvidenceRecordPolicySnapshot>(validation);
        }

        var linkedResult = await ResolveLinkedPolicyAsync(
            actor,
            recordType.Trim(),
            recordId,
            cancellationToken);
        if (linkedResult.Status != DocumentEvidenceOperationStatus.Success ||
            linkedResult.Value is null)
        {
            return new(
                linkedResult.Status,
                null,
                linkedResult.Errors);
        }

        var linked = linkedResult.Value;
        if (IsRestricted(linked.Classification) &&
            !Has(actor, PermissionKeys.DocumentsRestricted))
        {
            return Forbidden<DocumentEvidenceRecordPolicySnapshot>();
        }

        return Success(new DocumentEvidenceRecordPolicySnapshot(
            linked.RecordType,
            linked.RecordId,
            linked.Classification,
            linked.RetentionUntil));
    }

    public async Task<DocumentEvidenceResult<IReadOnlyList<DocumentEvidenceSnapshot>>> ListAsync(
        DocumentEvidenceActor actor,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!Has(actor, PermissionKeys.DocumentsView))
        {
            return Forbidden<IReadOnlyList<DocumentEvidenceSnapshot>>();
        }

        var validation = DocumentEvidenceRules.ValidateLinkedRecord(recordType, recordId);
        if (validation.Count > 0)
        {
            return Invalid<IReadOnlyList<DocumentEvidenceSnapshot>>(validation);
        }

        var rows = await store.ListAsync(
            actor.CompanyId,
            recordType.Trim(),
            recordId,
            cancellationToken);

        if (!Has(actor, PermissionKeys.DocumentsRestricted))
        {
            rows = rows
                .Where(row => !IsRestricted(row.Classification))
                .ToArray();
        }
        else
        {
            foreach (var row in rows.Where(row => IsRestricted(row.Classification)))
            {
                await store.RecordRestrictedAccessAsync(
                    actor,
                    row.Id,
                    DocumentEvidenceRestrictedAccessKind.MetadataView,
                    null,
                    null,
                    cancellationToken);
            }
        }

        return Success<IReadOnlyList<DocumentEvidenceSnapshot>>(rows);
    }

    public async Task<DocumentEvidenceResult<DocumentEvidenceSnapshot>> GetAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!Has(actor, PermissionKeys.DocumentsView))
        {
            return Forbidden<DocumentEvidenceSnapshot>();
        }

        if (documentEvidenceId <= 0)
        {
            return Invalid<DocumentEvidenceSnapshot>(["DocumentEvidenceId must be positive."]);
        }

        var row = await store.GetAsync(
            actor.CompanyId,
            documentEvidenceId,
            cancellationToken);

        if (row is null)
        {
            return NotFound<DocumentEvidenceSnapshot>();
        }

        if (IsRestricted(row.Classification) &&
            !Has(actor, PermissionKeys.DocumentsRestricted))
        {
            return Forbidden<DocumentEvidenceSnapshot>();
        }

        if (IsRestricted(row.Classification))
        {
            await store.RecordRestrictedAccessAsync(
                actor,
                row.Id,
                DocumentEvidenceRestrictedAccessKind.MetadataView,
                null,
                null,
                cancellationToken);
        }

        return Success(row);
    }

    public async Task<DocumentEvidenceResult<IReadOnlyList<DocumentEvidenceVersionSnapshot>>> ListVersionsAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        var evidence = await GetAsync(actor, documentEvidenceId, cancellationToken);
        if (evidence.Status != DocumentEvidenceOperationStatus.Success)
        {
            return new(
                evidence.Status,
                null,
                evidence.Errors);
        }

        var versions = await store.ListVersionsAsync(
            actor.CompanyId,
            documentEvidenceId,
            cancellationToken);
        return Success<IReadOnlyList<DocumentEvidenceVersionSnapshot>>(versions);
    }

    public async Task<DocumentEvidenceResult<DocumentEvidenceSnapshot>> CreateAsync(
        DocumentEvidenceActor actor,
        CreateDocumentEvidenceCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Content);

        if (!Has(actor, PermissionKeys.DocumentsManage))
        {
            return Forbidden<DocumentEvidenceSnapshot>();
        }

        var linkedErrors = DocumentEvidenceRules.ValidateLinkedRecord(
            command.RecordType,
            command.RecordId);
        if (linkedErrors.Count > 0)
        {
            return Invalid<DocumentEvidenceSnapshot>(linkedErrors);
        }

        var expectedHash = NormalizeHash(command.ExpectedHashSha256);
        var preflight = DocumentEvidenceRules.ValidateVersion(
            new DocumentEvidenceVersionDefinition(
                1,
                command.DocumentType,
                command.FileName,
                command.ContentType,
                command.ContentLengthBytes,
                expectedHash ?? PlaceholderHash,
                command.RequestedClassification,
                command.RequestedRetentionDays),
            storageOptions.MaximumFileBytes);

        if (preflight.Count > 0)
        {
            return Invalid<DocumentEvidenceSnapshot>(preflight);
        }

        var linkedResult = await ResolveLinkedPolicyAsync(
            actor,
            command.RecordType.Trim(),
            command.RecordId,
            cancellationToken);
        if (linkedResult.Status != DocumentEvidenceOperationStatus.Success ||
            linkedResult.Value is null)
        {
            return new(
                linkedResult.Status,
                null,
                linkedResult.Errors);
        }

        var linked = linkedResult.Value;
        var inherited = DocumentEvidenceRules.ResolveInheritedPolicy(
            linked.Classification,
            command.RequestedClassification,
            linked.RetentionDays,
            command.RequestedRetentionDays);
        var requestedRetentionUntil = linked.RecordDate.AddDays(inherited.RetentionDays);
        var retentionUntil = requestedRetentionUntil > linked.RetentionUntil
            ? requestedRetentionUntil
            : linked.RetentionUntil;

        if (IsRestricted(inherited.Classification) &&
            !Has(actor, PermissionKeys.DocumentsRestricted))
        {
            return Forbidden<DocumentEvidenceSnapshot>();
        }

        var storageKey = BuildStorageKey(actor.CompanyId);
        var binaryResult = await WriteAndScanAsync(
            storageKey,
            command.FileName,
            command.ContentType,
            command.ContentLengthBytes,
            command.Content,
            expectedHash,
            cancellationToken);
        if (binaryResult.Status != DocumentEvidenceOperationStatus.Success ||
            binaryResult.Value is null)
        {
            return new(
                binaryResult.Status,
                null,
                binaryResult.Errors);
        }

        var binary = binaryResult.Value.Binary;
        var scan = binaryResult.Value.Scan;
        var persistedValidation = DocumentEvidenceRules.ValidateStoredVersion(
            1,
            command.DocumentType,
            command.FileName,
            command.ContentType,
            binary.StoredLengthBytes,
            binary.ContentHashSha256,
            storageOptions.MaximumFileBytes);
        if (persistedValidation.Count > 0)
        {
            await SafeDeleteAsync(storageKey, cancellationToken);
            return IntegrityFault<DocumentEvidenceSnapshot>(persistedValidation);
        }

        var persisted = await store.CreateAsync(
            actor,
            new CreateDocumentEvidencePersistenceCommand(
                linked.PrivacyGovernedRecordId,
                linked.RecordRowVersion.ToArray(),
                linked.RecordType,
                linked.RecordId,
                command.DocumentType.Trim(),
                inherited.Classification,
                retentionUntil,
                command.FileName.Trim(),
                command.ContentType.Trim(),
                binary.StoredLengthBytes,
                binary.ContentHashSha256,
                binary.StorageKey,
                scan.Engine,
                scan.SignatureVersion,
                actor.OccurredAtUtc),
            cancellationToken);

        if (persisted.Status != DocumentEvidenceStoreStatus.Success)
        {
            await SafeDeleteAsync(storageKey, cancellationToken);
        }

        return MapStoreResult(persisted);
    }

    public async Task<DocumentEvidenceResult<DocumentEvidenceSnapshot>> AddVersionAsync(
        DocumentEvidenceActor actor,
        AddDocumentEvidenceVersionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Content);

        if (!Has(actor, PermissionKeys.DocumentsManage))
        {
            return Forbidden<DocumentEvidenceSnapshot>();
        }

        if (command.DocumentEvidenceId <= 0)
        {
            return Invalid<DocumentEvidenceSnapshot>(["DocumentEvidenceId must be positive."]);
        }

        var evidence = await store.GetAsync(
            actor.CompanyId,
            command.DocumentEvidenceId,
            cancellationToken);
        if (evidence is null)
        {
            return NotFound<DocumentEvidenceSnapshot>();
        }

        if (IsRestricted(evidence.Classification) &&
            !Has(actor, PermissionKeys.DocumentsRestricted))
        {
            return Forbidden<DocumentEvidenceSnapshot>();
        }

        var expectedHash = NormalizeHash(command.ExpectedHashSha256);
        var nextVersionNumber = checked(evidence.CurrentVersionNumber + 1);
        var preflight = DocumentEvidenceRules.ValidateStoredVersion(
            nextVersionNumber,
            evidence.DocumentType,
            command.FileName,
            command.ContentType,
            command.ContentLengthBytes,
            expectedHash ?? PlaceholderHash,
            storageOptions.MaximumFileBytes);
        if (preflight.Count > 0)
        {
            return Invalid<DocumentEvidenceSnapshot>(preflight);
        }

        var storageKey = BuildStorageKey(actor.CompanyId);
        var binaryResult = await WriteAndScanAsync(
            storageKey,
            command.FileName,
            command.ContentType,
            command.ContentLengthBytes,
            command.Content,
            expectedHash,
            cancellationToken);
        if (binaryResult.Status != DocumentEvidenceOperationStatus.Success ||
            binaryResult.Value is null)
        {
            return new(
                binaryResult.Status,
                null,
                binaryResult.Errors);
        }

        var binary = binaryResult.Value.Binary;
        var scan = binaryResult.Value.Scan;
        var persisted = await store.AddVersionAsync(
            actor,
            command.DocumentEvidenceId,
            new AddDocumentEvidenceVersionPersistenceCommand(
                command.FileName.Trim(),
                command.ContentType.Trim(),
                binary.StoredLengthBytes,
                binary.ContentHashSha256,
                binary.StorageKey,
                scan.Engine,
                scan.SignatureVersion,
                actor.OccurredAtUtc),
            cancellationToken);

        if (persisted.Status != DocumentEvidenceStoreStatus.Success)
        {
            await SafeDeleteAsync(storageKey, cancellationToken);
        }

        return MapStoreResult(persisted);
    }

    public async Task<DocumentEvidenceResult<DocumentEvidenceDownloadSnapshot>> DownloadAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        int? versionNumber,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!Has(actor, PermissionKeys.DocumentsDownload))
        {
            return Forbidden<DocumentEvidenceDownloadSnapshot>();
        }

        if (documentEvidenceId <= 0 || versionNumber is <= 0)
        {
            return Invalid<DocumentEvidenceDownloadSnapshot>(
                ["DocumentEvidenceId and VersionNumber, when supplied, must be positive."]);
        }

        var descriptor = await store.GetBinaryDescriptorAsync(
            actor.CompanyId,
            documentEvidenceId,
            versionNumber,
            cancellationToken);
        if (descriptor is null)
        {
            return NotFound<DocumentEvidenceDownloadSnapshot>();
        }

        if (IsRestricted(descriptor.Classification) &&
            !Has(actor, PermissionKeys.DocumentsRestricted))
        {
            return Forbidden<DocumentEvidenceDownloadSnapshot>();
        }

        if (string.IsNullOrWhiteSpace(descriptor.MalwareScanEngine) ||
            descriptor.MalwareScannedAtUtc is null)
        {
            return IntegrityFault<DocumentEvidenceDownloadSnapshot>(
                ["Document content has no verified clean malware-scan evidence."]);
        }

        DocumentBinaryReadResult? binary;
        try
        {
            binary = await binaryStore.OpenReadAsync(
                descriptor.StorageKey,
                cancellationToken);
        }
        catch (IOException)
        {
            return StorageFailure<DocumentEvidenceDownloadSnapshot>();
        }
        catch (UnauthorizedAccessException)
        {
            return StorageFailure<DocumentEvidenceDownloadSnapshot>();
        }

        if (binary is null)
        {
            return IntegrityFault<DocumentEvidenceDownloadSnapshot>(
                ["Document metadata exists but the binary payload is missing."]);
        }

        if (binary.ContentLengthBytes != descriptor.ContentLengthBytes ||
            !string.Equals(
                binary.ContentHashSha256,
                descriptor.ContentHashSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            await binary.Content.DisposeAsync();
            return IntegrityFault<DocumentEvidenceDownloadSnapshot>(
                ["Stored document content failed the persisted length/SHA-256 integrity check."]);
        }

        if (IsRestricted(descriptor.Classification))
        {
            await store.RecordRestrictedAccessAsync(
                actor,
                documentEvidenceId,
                DocumentEvidenceRestrictedAccessKind.Download,
                descriptor.VersionNumber,
                descriptor.ContentHashSha256,
                cancellationToken);
        }

        return Success(new DocumentEvidenceDownloadSnapshot(
            binary.Content,
            descriptor.FileName,
            descriptor.ContentType,
            descriptor.ContentLengthBytes,
            descriptor.ContentHashSha256,
            descriptor.VersionNumber));
    }

    public async Task<DocumentEvidenceResult<bool>> DeleteAsync(
        DocumentEvidenceActor actor,
        DeleteDocumentEvidenceCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.ExpectedRowVersion);

        if (!Has(actor, PermissionKeys.DocumentsDelete))
        {
            return Forbidden<bool>();
        }

        var errors = new List<string>();
        if (command.DocumentEvidenceId <= 0)
        {
            errors.Add("DocumentEvidenceId must be positive.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            errors.Add("Deletion reason is required.");
        }
        else if (command.Reason.Trim().Length > 1000)
        {
            errors.Add("Deletion reason must not exceed 1000 characters.");
        }

        if (command.ExpectedRowVersion.Length != 8)
        {
            errors.Add("ExpectedRowVersion must be an 8-byte SQL Server rowversion token.");
        }

        if (errors.Count > 0)
        {
            return Invalid<bool>(errors);
        }

        var candidate = await store.GetDeletionCandidateAsync(
            actor.CompanyId,
            command.DocumentEvidenceId,
            cancellationToken);
        if (candidate is null)
        {
            return NotFound<bool>();
        }

        if (IsRestricted(candidate.Classification) &&
            !Has(actor, PermissionKeys.DocumentsRestricted))
        {
            return Forbidden<bool>();
        }

        var begin = await store.BeginDeletionAsync(
            actor,
            command.DocumentEvidenceId,
            command.Reason.Trim(),
            command.ExpectedRowVersion,
            cancellationToken);

        if (begin.Status == DocumentEvidenceStoreStatus.BlockedByLegalHold)
        {
            return LegalHoldBlocked<bool>();
        }

        if (begin.Status == DocumentEvidenceStoreStatus.BlockedByRetention)
        {
            return RetentionBlocked<bool>();
        }

        if (begin.Status != DocumentEvidenceStoreStatus.Success ||
            begin.Value is null)
        {
            return MapStoreResult<bool>(
                new DocumentEvidenceStoreResult<bool>(
                    begin.Status,
                    default));
        }

        foreach (var storageKey in begin.Value.StorageKeys)
        {
            try
            {
                await binaryStore.DeleteAsync(storageKey, cancellationToken);
            }
            catch (IOException)
            {
                return StorageFailure<bool>();
            }
            catch (UnauthorizedAccessException)
            {
                return StorageFailure<bool>();
            }
        }

        var completion = await store.CompleteDeletionAsync(
            actor,
            command.DocumentEvidenceId,
            cancellationToken);
        return completion == DocumentEvidenceStoreStatus.Success
            ? Success(true)
            : MapStoreResult<bool>(
                new DocumentEvidenceStoreResult<bool>(
                    completion,
                    default));
    }

    private async Task<DocumentEvidenceResult<StoredScannedBinary>> WriteAndScanAsync(
        string storageKey,
        string fileName,
        string contentType,
        long contentLengthBytes,
        Stream content,
        string? expectedHash,
        CancellationToken cancellationToken)
    {
        const int bufferSize = 81920;
        const int headerSampleLength = 32;

        var quarantineDirectory = Path.Combine(
            Path.GetTempPath(),
            "ledgerflow-document-quarantine");
        var quarantinePath = Path.Combine(
            quarantineDirectory,
            Guid.NewGuid().ToString("N") + ".quarantine");

        try
        {
            Directory.CreateDirectory(quarantineDirectory);

            var headerBuffer = new byte[headerSampleLength];
            var headerCaptured = 0;
            long totalBytes = 0;
            string computedHash;

            using (var incremental = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using var quarantineOutput = new FileStream(
                    quarantinePath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                var buffer = new byte[bufferSize];
                int read;
                while ((read = await content.ReadAsync(
                           buffer.AsMemory(0, buffer.Length),
                           cancellationToken)) > 0)
                {
                    totalBytes += read;
                    if (totalBytes > contentLengthBytes ||
                        totalBytes > storageOptions.MaximumFileBytes)
                    {
                        return Invalid<StoredScannedBinary>(
                            ["Document payload exceeds the declared content length."]);
                    }

                    if (headerCaptured < headerSampleLength)
                    {
                        var toCopy = Math.Min(read, headerSampleLength - headerCaptured);
                        Buffer.BlockCopy(buffer, 0, headerBuffer, headerCaptured, toCopy);
                        headerCaptured += toCopy;
                    }

                    incremental.AppendData(buffer, 0, read);
                    await quarantineOutput.WriteAsync(
                        buffer.AsMemory(0, read),
                        cancellationToken);
                }

                await quarantineOutput.FlushAsync(cancellationToken);
                computedHash = Convert.ToHexString(incremental.GetHashAndReset());
            }

            if (totalBytes != contentLengthBytes)
            {
                return Invalid<StoredScannedBinary>(
                    ["Document payload length does not match the declared content length."]);
            }

            if (!string.IsNullOrWhiteSpace(expectedHash) &&
                !string.Equals(
                    computedHash,
                    expectedHash,
                    StringComparison.OrdinalIgnoreCase))
            {
                return Invalid<StoredScannedBinary>(
                    ["Document payload SHA-256 does not match the expected hash."]);
            }

            var signatureErrors = DocumentEvidenceRules.ValidateContentSignature(
                fileName,
                contentType,
                headerBuffer.AsSpan(0, headerCaptured));
            if (signatureErrors.Count > 0)
            {
                return Invalid<StoredScannedBinary>(signatureErrors);
            }

            DocumentMalwareScanResult scan;
            await using (var quarantineScanStream = new FileStream(
                quarantinePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                scan = await malwareScanner.ScanAsync(
                    new DocumentMalwareScanRequest(
                        quarantineScanStream,
                        fileName,
                        contentType,
                        totalBytes,
                        computedHash),
                    cancellationToken);
            }

            if (scan.Verdict != DocumentMalwareScanVerdict.Clean ||
                string.IsNullOrWhiteSpace(scan.Engine))
            {
                return scan.Verdict == DocumentMalwareScanVerdict.ThreatDetected
                    ? MalwareDetected<StoredScannedBinary>()
                    : MalwareScannerUnavailable<StoredScannedBinary>();
            }

            DocumentBinaryWriteResult binary;
            await using (var quarantinePersistStream = new FileStream(
                quarantinePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                binary = await binaryStore.WriteImmutableAsync(
                    new DocumentBinaryWriteRequest(
                        storageKey,
                        quarantinePersistStream,
                        totalBytes,
                        computedHash),
                    cancellationToken);
            }

            if (binary.StoredLengthBytes != totalBytes ||
                !string.Equals(
                    binary.ContentHashSha256,
                    computedHash,
                    StringComparison.OrdinalIgnoreCase))
            {
                await SafeDeleteAsync(storageKey, cancellationToken);
                return IntegrityFault<StoredScannedBinary>(
                    ["Stored document failed post-quarantine persistence integrity verification."]);
            }

            return Success(new StoredScannedBinary(binary, scan));
        }
        catch (InvalidDataException exception)
        {
            return Invalid<StoredScannedBinary>([exception.Message]);
        }
        catch (IOException)
        {
            await SafeDeleteAsync(storageKey, cancellationToken);
            return StorageFailure<StoredScannedBinary>();
        }
        catch (UnauthorizedAccessException)
        {
            await SafeDeleteAsync(storageKey, cancellationToken);
            return StorageFailure<StoredScannedBinary>();
        }
        finally
        {
            TryDeleteQuarantineFile(quarantinePath);
        }
    }

    private static void TryDeleteQuarantineFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private async Task SafeDeleteAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        try
        {
            await binaryStore.DeleteAsync(storageKey, cancellationToken);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static DocumentEvidenceResult<T> MapStoreResult<T>(
        DocumentEvidenceStoreResult<T> result) =>
        result.Status switch
        {
            DocumentEvidenceStoreStatus.Success when result.Value is not null =>
                Success(result.Value),
            DocumentEvidenceStoreStatus.NotFound or DocumentEvidenceStoreStatus.InvalidReference =>
                NotFound<T>(),
            DocumentEvidenceStoreStatus.BlockedByLegalHold =>
                LegalHoldBlocked<T>(),
            DocumentEvidenceStoreStatus.BlockedByRetention =>
                RetentionBlocked<T>(),
            DocumentEvidenceStoreStatus.Conflict or DocumentEvidenceStoreStatus.ConcurrencyConflict =>
                Conflict<T>("The document evidence state changed concurrently or conflicts with persisted state."),
            _ => Conflict<T>("The document evidence operation could not be persisted.")
        };

    private async Task<DocumentEvidenceResult<LinkedRecordEvidencePolicy>> ResolveLinkedPolicyAsync(
        DocumentEvidenceActor actor,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        if (governanceProvisioner is not null)
        {
            var provisioned = await governanceProvisioner.EnsureAsync(
                actor,
                recordType,
                recordId,
                cancellationToken);

            switch (provisioned.Status)
            {
                case DocumentEvidenceGovernanceProvisionStatus.Success
                    when provisioned.Policy is not null:
                    return Success(provisioned.Policy);
                case DocumentEvidenceGovernanceProvisionStatus.UnsupportedRecordType:
                    break;
                case DocumentEvidenceGovernanceProvisionStatus.SourceNotFound:
                    return NotFound<LinkedRecordEvidencePolicy>(
                        provisioned.Errors.Count == 0
                            ? null
                            : provisioned.Errors[0]);
                case DocumentEvidenceGovernanceProvisionStatus.SourceNotEligible:
                case DocumentEvidenceGovernanceProvisionStatus.PolicyUnavailable:
                    return GovernanceUnavailable<LinkedRecordEvidencePolicy>(
                        provisioned.Errors);
                case DocumentEvidenceGovernanceProvisionStatus.Conflict:
                    return Conflict<LinkedRecordEvidencePolicy>(
                        (provisioned.Errors.Count == 0
                            ? null
                            : provisioned.Errors[0]) ??
                        "Document evidence governance conflicts with persisted state.");
                default:
                    return GovernanceUnavailable<LinkedRecordEvidencePolicy>(
                        provisioned.Errors);
            }
        }

        var linked = await store.ResolveLinkedRecordPolicyAsync(
            actor.CompanyId,
            recordType,
            recordId,
            cancellationToken);
        return linked is null
            ? NotFound<LinkedRecordEvidencePolicy>(
                "The linked business record is not registered in privacy governance.")
            : Success(linked);
    }

    private static bool Has(
        DocumentEvidenceActor actor,
        string permission) =>
        actor.Permissions.Contains(permission);

    private static bool IsRestricted(
        DataClassification classification) =>
        classification >= DataClassification.SensitivePersonal;

    private static string BuildStorageKey(long companyId) =>
        $"{companyId}/{Guid.NewGuid():N}";

    private static string? NormalizeHash(string? hash) =>
        string.IsNullOrWhiteSpace(hash)
            ? null
            : hash.Trim().ToUpperInvariant();

    private static DocumentEvidenceResult<T> Success<T>(T value) =>
        new(DocumentEvidenceOperationStatus.Success, value, []);

    private static DocumentEvidenceResult<T> Forbidden<T>() =>
        new(DocumentEvidenceOperationStatus.Forbidden, default, []);

    private static DocumentEvidenceResult<T> NotFound<T>(string? error = null) =>
        new(
            DocumentEvidenceOperationStatus.NotFound,
            default,
            error is null ? [] : [error]);

    private static DocumentEvidenceResult<T> Invalid<T>(IReadOnlyList<string> errors) =>
        new(DocumentEvidenceOperationStatus.ValidationFailed, default, errors);

    private static DocumentEvidenceResult<T> Conflict<T>(string error) =>
        new(DocumentEvidenceOperationStatus.Conflict, default, [error]);

    private static DocumentEvidenceResult<T> StorageFailure<T>() =>
        new(
            DocumentEvidenceOperationStatus.StorageFailure,
            default,
            ["Document storage operation failed."]);

    private static DocumentEvidenceResult<T> IntegrityFault<T>(IReadOnlyList<string> errors) =>
        new(DocumentEvidenceOperationStatus.IntegrityFault, default, errors);

    private static DocumentEvidenceResult<T> MalwareDetected<T>() =>
        new(
            DocumentEvidenceOperationStatus.MalwareDetected,
            default,
            ["Document content was rejected by malware scanning."]);

    private static DocumentEvidenceResult<T> MalwareScannerUnavailable<T>() =>
        new(
            DocumentEvidenceOperationStatus.MalwareScannerUnavailable,
            default,
            ["Document content could not be accepted because malware scanning did not produce a clean verdict."]);

    private static DocumentEvidenceResult<T> GovernanceUnavailable<T>(
        IReadOnlyList<string> errors) =>
        new(
            DocumentEvidenceOperationStatus.GovernanceUnavailable,
            default,
            errors);

    private static DocumentEvidenceResult<T> LegalHoldBlocked<T>() =>
        new(
            DocumentEvidenceOperationStatus.LegalHoldBlocked,
            default,
            ["Document deletion is blocked by an active legal hold."]);

    private static DocumentEvidenceResult<T> RetentionBlocked<T>() =>
        new(
            DocumentEvidenceOperationStatus.RetentionBlocked,
            default,
            ["Document deletion is blocked until the effective retention period has expired."]);

    private sealed record StoredScannedBinary(
        DocumentBinaryWriteResult Binary,
        DocumentMalwareScanResult Scan);
}
