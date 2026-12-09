using System.IO;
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

public sealed record DocumentEvidenceVersionSnapshot(
    long Id,
    int VersionNumber,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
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
    string StorageKey);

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
    string StorageKey);

public sealed record AddDocumentEvidenceVersionPersistenceCommand(
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
    string StorageKey);

public enum DocumentEvidenceStoreStatus
{
    Success = 0,
    NotFound = 1,
    InvalidReference = 2,
    Conflict = 3,
    ConcurrencyConflict = 4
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
    IntegrityFault = 6
}

public sealed record DocumentEvidenceResult<T>(
    DocumentEvidenceOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed class DocumentEvidenceService(
    IDocumentEvidenceStore store,
    IDocumentBinaryStore binaryStore,
    DocumentStorageOptions storageOptions)
{
    private static readonly string PlaceholderHash = new('0', 64);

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

        var linked = await store.ResolveLinkedRecordPolicyAsync(
            actor.CompanyId,
            command.RecordType.Trim(),
            command.RecordId,
            cancellationToken);
        if (linked is null)
        {
            return NotFound<DocumentEvidenceSnapshot>(
                "The linked business record is not registered in privacy governance.");
        }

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
        DocumentBinaryWriteResult binary;
        try
        {
            binary = await binaryStore.WriteImmutableAsync(
                new DocumentBinaryWriteRequest(
                    storageKey,
                    command.Content,
                    command.ContentLengthBytes,
                    expectedHash),
                cancellationToken);
        }
        catch (InvalidDataException exception)
        {
            return Invalid<DocumentEvidenceSnapshot>([exception.Message]);
        }
        catch (IOException exception)
        {
            return StorageFailure<DocumentEvidenceSnapshot>(exception.Message);
        }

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
                binary.StorageKey),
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
        DocumentBinaryWriteResult binary;
        try
        {
            binary = await binaryStore.WriteImmutableAsync(
                new DocumentBinaryWriteRequest(
                    storageKey,
                    command.Content,
                    command.ContentLengthBytes,
                    expectedHash),
                cancellationToken);
        }
        catch (InvalidDataException exception)
        {
            return Invalid<DocumentEvidenceSnapshot>([exception.Message]);
        }
        catch (IOException exception)
        {
            return StorageFailure<DocumentEvidenceSnapshot>(exception.Message);
        }

        var persisted = await store.AddVersionAsync(
            actor,
            command.DocumentEvidenceId,
            new AddDocumentEvidenceVersionPersistenceCommand(
                command.FileName.Trim(),
                command.ContentType.Trim(),
                binary.StoredLengthBytes,
                binary.ContentHashSha256,
                binary.StorageKey),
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

        DocumentBinaryReadResult? binary;
        try
        {
            binary = await binaryStore.OpenReadAsync(
                descriptor.StorageKey,
                cancellationToken);
        }
        catch (IOException exception)
        {
            return StorageFailure<DocumentEvidenceDownloadSnapshot>(exception.Message);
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

        return Success(new DocumentEvidenceDownloadSnapshot(
            binary.Content,
            descriptor.FileName,
            descriptor.ContentType,
            descriptor.ContentLengthBytes,
            descriptor.ContentHashSha256,
            descriptor.VersionNumber));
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
            // Compensation is best effort here. Batch-level reconciliation can detect residual orphans.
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
            DocumentEvidenceStoreStatus.Conflict or DocumentEvidenceStoreStatus.ConcurrencyConflict =>
                Conflict<T>("The document evidence state changed concurrently or conflicts with persisted state."),
            _ => Conflict<T>("The document evidence operation could not be persisted.")
        };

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

    private static DocumentEvidenceResult<T> StorageFailure<T>(string error) =>
        new(DocumentEvidenceOperationStatus.StorageFailure, default, [error]);

    private static DocumentEvidenceResult<T> IntegrityFault<T>(IReadOnlyList<string> errors) =>
        new(DocumentEvidenceOperationStatus.IntegrityFault, default, errors);
}
