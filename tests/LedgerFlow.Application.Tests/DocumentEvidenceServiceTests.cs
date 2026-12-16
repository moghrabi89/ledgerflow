using System.Security.Cryptography;
using LedgerFlow.Application.Documents;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Tests;

public sealed class DocumentEvidenceServiceTests
{
    [Fact]
    public async Task MetadataFailureCompensatesPreviouslyWrittenBinary()
    {
        var store = new RecordingStore
        {
            CreateStatus = DocumentEvidenceStoreStatus.Conflict
        };
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary, CleanScanner());

        await using var content = Stream("evidence");
        var result = await service.CreateAsync(
            Actor(
                PermissionKeys.DocumentsManage,
                PermissionKeys.DocumentsRestricted),
            CreateCommand(content),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Conflict, result.Status);
        Assert.Single(binary.WrittenKeys);
        Assert.Single(binary.DeletedKeys);
        Assert.Equal(binary.WrittenKeys[0], binary.DeletedKeys[0]);
    }

    [Fact]
    public async Task UnauthorizedUploadDoesNotWriteBinary()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary, CleanScanner());

        await using var content = Stream("evidence");
        var result = await service.CreateAsync(
            Actor(PermissionKeys.DocumentsView),
            CreateCommand(content),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Forbidden, result.Status);
        Assert.Empty(binary.WrittenKeys);
    }

    [Fact]
    public async Task MalwareThreatFailsClosedDeletesBinaryAndDoesNotPersistMetadata()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(
            store,
            binary,
            new RecordingScanner(DocumentMalwareScanVerdict.ThreatDetected));

        await using var content = Stream("malicious");
        var result = await service.CreateAsync(
            Actor(
                PermissionKeys.DocumentsManage,
                PermissionKeys.DocumentsRestricted),
            CreateCommand(content),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.MalwareDetected, result.Status);
        Assert.Equal(0, store.CreateCalls);
        Assert.Empty(binary.WrittenKeys);
        Assert.Empty(binary.DeletedKeys);
    }

    [Fact]
    public async Task ScannerUnavailableFailsClosedDeletesBinaryAndDoesNotPersistMetadata()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(
            store,
            binary,
            new RecordingScanner(DocumentMalwareScanVerdict.Unavailable));

        await using var content = Stream("unscanned");
        var result = await service.CreateAsync(
            Actor(
                PermissionKeys.DocumentsManage,
                PermissionKeys.DocumentsRestricted),
            CreateCommand(content),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            DocumentEvidenceOperationStatus.MalwareScannerUnavailable,
            result.Status);
        Assert.Equal(0, store.CreateCalls);
        Assert.Empty(binary.WrittenKeys);
        Assert.Empty(binary.DeletedKeys);
    }

    [Fact]
    public async Task DownloadFailsClosedWhenBinaryHashDiffersFromMetadata()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary, CleanScanner());

        await using (var content = Stream("evidence"))
        {
            var created = await service.CreateAsync(
                Actor(
                    PermissionKeys.DocumentsManage,
                    PermissionKeys.DocumentsRestricted),
                CreateCommand(content),
                TestContext.Current.CancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, created.Status);
        }

        binary.CorruptReads = true;
        var result = await service.DownloadAsync(
            Actor(
                PermissionKeys.DocumentsDownload,
                PermissionKeys.DocumentsRestricted),
            1,
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.IntegrityFault, result.Status);
    }

    [Fact]
    public async Task RestrictedPolicyDiscoveryRequiresRestrictedPermission()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary, CleanScanner());

        var denied = await service.GetPolicyAsync(
            Actor(PermissionKeys.DocumentsView),
            "JournalEntry",
            42,
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Forbidden, denied.Status);

        var allowed = await service.GetPolicyAsync(
            Actor(
                PermissionKeys.DocumentsView,
                PermissionKeys.DocumentsRestricted),
            "JournalEntry",
            42,
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Success, allowed.Status);
        Assert.NotNull(allowed.Value);
        Assert.Equal(DataClassification.SensitivePersonal, allowed.Value.Classification);
    }

    [Fact]
    public async Task RestrictedEvidenceRequiresRestrictedPermissionAndAuditsAuthorizedView()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary, CleanScanner());

        await using (var content = Stream("evidence"))
        {
            var created = await service.CreateAsync(
                Actor(
                    PermissionKeys.DocumentsManage,
                    PermissionKeys.DocumentsRestricted),
                CreateCommand(content),
                TestContext.Current.CancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, created.Status);
        }

        var denied = await service.GetAsync(
            Actor(PermissionKeys.DocumentsView),
            1,
            TestContext.Current.CancellationToken);
        Assert.Equal(DocumentEvidenceOperationStatus.Forbidden, denied.Status);
        Assert.Empty(store.AccessAudits);

        var allowed = await service.GetAsync(
            Actor(
                PermissionKeys.DocumentsView,
                PermissionKeys.DocumentsRestricted),
            1,
            TestContext.Current.CancellationToken);
        Assert.Equal(DocumentEvidenceOperationStatus.Success, allowed.Status);
        Assert.Single(store.AccessAudits);
        Assert.Equal(
            DocumentEvidenceRestrictedAccessKind.MetadataView,
            store.AccessAudits[0]);
    }

    [Theory]
    [InlineData(
        DocumentEvidenceStoreStatus.BlockedByLegalHold,
        DocumentEvidenceOperationStatus.LegalHoldBlocked)]
    [InlineData(
        DocumentEvidenceStoreStatus.BlockedByRetention,
        DocumentEvidenceOperationStatus.RetentionBlocked)]
    public async Task ControlledDeletionHonorsGovernanceBlocks(
        DocumentEvidenceStoreStatus storeStatus,
        DocumentEvidenceOperationStatus expectedStatus)
    {
        var store = new RecordingStore
        {
            BeginDeletionStatus = storeStatus
        };
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary, CleanScanner());

        await using (var content = Stream("evidence"))
        {
            var created = await service.CreateAsync(
                Actor(
                    PermissionKeys.DocumentsManage,
                    PermissionKeys.DocumentsRestricted),
                CreateCommand(content),
                TestContext.Current.CancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, created.Status);
        }

        var result = await service.DeleteAsync(
            Actor(
                PermissionKeys.DocumentsDelete,
                PermissionKeys.DocumentsRestricted),
            new DeleteDocumentEvidenceCommand(
                1,
                "Retention disposal review approved.",
                BitConverter.GetBytes(1L)),
            TestContext.Current.CancellationToken);

        Assert.Equal(expectedStatus, result.Status);
        Assert.Empty(binary.DeletedKeys);
        Assert.Equal(0, store.CompleteDeletionCalls);
    }

    [Fact]
    public async Task ControlledDeletionPurgesBinaryThenCompletesTombstone()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary, CleanScanner());

        await using (var content = Stream("evidence"))
        {
            var created = await service.CreateAsync(
                Actor(
                    PermissionKeys.DocumentsManage,
                    PermissionKeys.DocumentsRestricted),
                CreateCommand(content),
                TestContext.Current.CancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, created.Status);
        }

        var result = await service.DeleteAsync(
            Actor(
                PermissionKeys.DocumentsDelete,
                PermissionKeys.DocumentsRestricted),
            new DeleteDocumentEvidenceCommand(
                1,
                "Retention disposal review approved.",
                BitConverter.GetBytes(1L)),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Success, result.Status);
        Assert.Single(binary.DeletedKeys);
        Assert.Equal(1, store.CompleteDeletionCalls);
    }

    private static DocumentEvidenceService Service(
        RecordingStore store,
        RecordingBinaryStore binary,
        IDocumentMalwareScanner scanner) =>
        new(
            store,
            binary,
            scanner,
            new DocumentStorageOptions("unused", 1024 * 1024));

    private static RecordingScanner CleanScanner() =>
        new(DocumentMalwareScanVerdict.Clean);

    private static DocumentEvidenceActor Actor(params string[] permissions) =>
        new(
            1,
            10,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.NewGuid(),
            new DateTime(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc));

    private static CreateDocumentEvidenceCommand CreateCommand(Stream content) =>
        new(
            "JournalEntry",
            42,
            "SupportingEvidence",
            "invoice.pdf",
            "application/pdf",
            content.Length,
            content,
            DataClassification.Internal,
            365,
            null);

    [Fact]
    public async Task MismatchedMagicBytesAreRejectedBeforeStorage()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary, CleanScanner());

        await using var content = new MemoryStream("<html>not a pdf</html>"u8.ToArray());
        var result = await service.CreateAsync(
            Actor(
                PermissionKeys.DocumentsManage,
                PermissionKeys.DocumentsRestricted),
            CreateCommand(content),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.ValidationFailed, result.Status);
        Assert.Empty(binary.WrittenKeys);
        Assert.Equal(0, store.CreateCalls);
    }

    [Fact]
    public async Task StorageIoExceptionDoesNotLeakInternalExceptionMessage()
    {
        var store = new RecordingStore();
        var binary = new FailingBinaryStore();
        var service = new DocumentEvidenceService(
            store,
            binary,
            CleanScanner(),
            new DocumentStorageOptions("unused", 1024 * 1024));

        await using var content = Stream("evidence");
        var result = await service.CreateAsync(
            Actor(
                PermissionKeys.DocumentsManage,
                PermissionKeys.DocumentsRestricted),
            CreateCommand(content),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.StorageFailure, result.Status);
        Assert.Single(result.Errors);
        Assert.Equal("Document storage operation failed.", result.Errors[0]);
        Assert.DoesNotContain("C:\\secret-path", result.Errors[0], StringComparison.OrdinalIgnoreCase);
    }

    private static MemoryStream Stream(string value) =>
        new(System.Text.Encoding.UTF8.GetBytes("%PDF-1.4\n" + value));

    private sealed class FailingBinaryStore : IDocumentBinaryStore
    {
        public Task<DocumentBinaryWriteResult> WriteImmutableAsync(
            DocumentBinaryWriteRequest request,
            CancellationToken cancellationToken) =>
            throw new IOException("Access to C:\\secret-path\\vault denied.");

        public Task<DocumentBinaryReadResult?> OpenReadAsync(
            string storageKey,
            CancellationToken cancellationToken) =>
            throw new IOException("Access to C:\\secret-path\\vault denied.");

        public Task DeleteAsync(
            string storageKey,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class RecordingScanner(DocumentMalwareScanVerdict verdict)
        : IDocumentMalwareScanner
    {
        public Task<DocumentMalwareScanResult> ScanAsync(
            DocumentMalwareScanRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                new DocumentMalwareScanResult(
                    verdict,
                    "test-scanner",
                    "test-signatures",
                    verdict == DocumentMalwareScanVerdict.ThreatDetected
                        ? "EICAR-Test-Signature"
                        : null,
                    null));
        }
    }

    private sealed class RecordingStore : IDocumentEvidenceStore
    {
        private DocumentEvidenceSnapshot? _evidence;
        private readonly List<(DocumentEvidenceVersionSnapshot Version, string StorageKey)> _versions = [];

        public DocumentEvidenceStoreStatus CreateStatus { get; init; } =
            DocumentEvidenceStoreStatus.Success;
        public DocumentEvidenceStoreStatus BeginDeletionStatus { get; init; } =
            DocumentEvidenceStoreStatus.Success;
        public int CreateCalls { get; private set; }
        public int CompleteDeletionCalls { get; private set; }
        public List<DocumentEvidenceRestrictedAccessKind> AccessAudits { get; } = [];

        public Task<LinkedRecordEvidencePolicy?> ResolveLinkedRecordPolicyAsync(
            long companyId,
            string recordType,
            long recordId,
            CancellationToken cancellationToken) =>
            Task.FromResult<LinkedRecordEvidencePolicy?>(
                new(
                    100,
                    recordType,
                    recordId,
                    DataClassification.SensitivePersonal,
                    2555,
                    new DateOnly(2026, 12, 9),
                    new DateOnly(2033, 12, 8),
                    BitConverter.GetBytes(1L)));

        public Task<IReadOnlyList<DocumentEvidenceSnapshot>> ListAsync(
            long companyId,
            string recordType,
            long recordId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentEvidenceSnapshot>>(
                _evidence is null ? [] : [_evidence]);

        public Task<DocumentEvidenceSnapshot?> GetAsync(
            long companyId,
            long documentEvidenceId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_evidence);

        public Task<IReadOnlyList<DocumentEvidenceVersionSnapshot>> ListVersionsAsync(
            long companyId,
            long documentEvidenceId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentEvidenceVersionSnapshot>>(
                _versions.Select(item => item.Version).ToArray());

        public Task<DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>> CreateAsync(
            DocumentEvidenceActor actor,
            CreateDocumentEvidencePersistenceCommand command,
            CancellationToken cancellationToken)
        {
            CreateCalls++;
            if (CreateStatus != DocumentEvidenceStoreStatus.Success)
            {
                return Task.FromResult(
                    new DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>(
                        CreateStatus,
                        null));
            }

            var version = new DocumentEvidenceVersionSnapshot(
                1,
                1,
                command.FileName,
                command.ContentType,
                command.ContentLengthBytes,
                command.ContentHashSha256,
                command.MalwareScanEngine,
                command.MalwareScanSignatureVersion,
                command.MalwareScannedAtUtc,
                actor.OccurredAtUtc);
            _versions.Add((version, command.StorageKey));
            _evidence = new(
                1,
                command.PrivacyGovernedRecordId,
                command.RecordType,
                command.RecordId,
                command.DocumentType,
                command.Classification,
                command.RetentionUntil,
                1,
                version,
                BitConverter.GetBytes(1L));
            return Task.FromResult(
                new DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>(
                    DocumentEvidenceStoreStatus.Success,
                    _evidence));
        }

        public Task<DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>> AddVersionAsync(
            DocumentEvidenceActor actor,
            long documentEvidenceId,
            AddDocumentEvidenceVersionPersistenceCommand command,
            CancellationToken cancellationToken)
        {
            if (_evidence is null)
            {
                return Task.FromResult(
                    new DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>(
                        DocumentEvidenceStoreStatus.NotFound,
                        null));
            }

            var next = _evidence.CurrentVersionNumber + 1;
            var version = new DocumentEvidenceVersionSnapshot(
                next,
                next,
                command.FileName,
                command.ContentType,
                command.ContentLengthBytes,
                command.ContentHashSha256,
                command.MalwareScanEngine,
                command.MalwareScanSignatureVersion,
                command.MalwareScannedAtUtc,
                actor.OccurredAtUtc);
            _versions.Add((version, command.StorageKey));
            _evidence = _evidence with
            {
                CurrentVersionNumber = next,
                LatestVersion = version,
                RowVersion = BitConverter.GetBytes((long)next)
            };
            return Task.FromResult(
                new DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>(
                    DocumentEvidenceStoreStatus.Success,
                    _evidence));
        }

        public Task<DocumentEvidenceBinaryDescriptor?> GetBinaryDescriptorAsync(
            long companyId,
            long documentEvidenceId,
            int? versionNumber,
            CancellationToken cancellationToken)
        {
            if (_evidence is null || _versions.Count == 0)
            {
                return Task.FromResult<DocumentEvidenceBinaryDescriptor?>(null);
            }

            var selected = versionNumber is null
                ? _versions[^1]
                : _versions.Single(item => item.Version.VersionNumber == versionNumber);

            return Task.FromResult<DocumentEvidenceBinaryDescriptor?>(
                new(
                    _evidence.Id,
                    selected.Version.VersionNumber,
                    _evidence.Classification,
                    selected.Version.FileName,
                    selected.Version.ContentType,
                    selected.Version.ContentLengthBytes,
                    selected.Version.ContentHashSha256,
                    selected.StorageKey,
                    selected.Version.MalwareScanEngine,
                    selected.Version.MalwareScanSignatureVersion,
                    selected.Version.MalwareScannedAtUtc));
        }

        public Task<DocumentEvidenceDeletionCandidate?> GetDeletionCandidateAsync(
            long companyId,
            long documentEvidenceId,
            CancellationToken cancellationToken) =>
            Task.FromResult(
                _evidence is null
                    ? null
                    : new DocumentEvidenceDeletionCandidate(
                        _evidence.Id,
                        _evidence.Classification,
                        false,
                        _evidence.RowVersion.ToArray()));

        public Task<DocumentEvidenceStoreResult<DocumentEvidenceDeletionPlan>> BeginDeletionAsync(
            DocumentEvidenceActor actor,
            long documentEvidenceId,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            if (BeginDeletionStatus != DocumentEvidenceStoreStatus.Success)
            {
                return Task.FromResult(
                    new DocumentEvidenceStoreResult<DocumentEvidenceDeletionPlan>(
                        BeginDeletionStatus,
                        null));
            }

            return Task.FromResult(
                new DocumentEvidenceStoreResult<DocumentEvidenceDeletionPlan>(
                    DocumentEvidenceStoreStatus.Success,
                    new(
                        documentEvidenceId,
                        _versions.Select(item => item.StorageKey).ToArray())));
        }

        public Task<DocumentEvidenceStoreStatus> CompleteDeletionAsync(
            DocumentEvidenceActor actor,
            long documentEvidenceId,
            CancellationToken cancellationToken)
        {
            CompleteDeletionCalls++;
            return Task.FromResult(DocumentEvidenceStoreStatus.Success);
        }

        public Task RecordRestrictedAccessAsync(
            DocumentEvidenceActor actor,
            long documentEvidenceId,
            DocumentEvidenceRestrictedAccessKind kind,
            int? versionNumber,
            string? contentHashSha256,
            CancellationToken cancellationToken)
        {
            AccessAudits.Add(kind);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingBinaryStore : IDocumentBinaryStore
    {
        private readonly Dictionary<string, byte[]> _payloads = [];

        public List<string> WrittenKeys { get; } = [];
        public List<string> DeletedKeys { get; } = [];
        public bool CorruptReads { get; set; }

        public async Task<DocumentBinaryWriteResult> WriteImmutableAsync(
            DocumentBinaryWriteRequest request,
            CancellationToken cancellationToken)
        {
            using var memory = new MemoryStream();
            await request.Content.CopyToAsync(memory, cancellationToken);
            var payload = memory.ToArray();
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            _payloads[request.StorageKey] = payload;
            WrittenKeys.Add(request.StorageKey);
            return new(request.StorageKey, payload.LongLength, hash);
        }

        public Task<DocumentBinaryReadResult?> OpenReadAsync(
            string storageKey,
            CancellationToken cancellationToken)
        {
            if (!_payloads.TryGetValue(storageKey, out var payload))
            {
                return Task.FromResult<DocumentBinaryReadResult?>(null);
            }

            var content = CorruptReads
                ? payload.Concat([(byte)'!']).ToArray()
                : payload.ToArray();
            var hash = Convert.ToHexString(SHA256.HashData(content));
            return Task.FromResult<DocumentBinaryReadResult?>(
                new(
                    new MemoryStream(content, writable: false),
                    content.LongLength,
                    hash));
        }

        public Task DeleteAsync(
            string storageKey,
            CancellationToken cancellationToken)
        {
            _payloads.Remove(storageKey);
            DeletedKeys.Add(storageKey);
            return Task.CompletedTask;
        }
    }
}
