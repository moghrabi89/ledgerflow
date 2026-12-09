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
        var service = Service(store, binary);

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
        var service = Service(store, binary);

        await using var content = Stream("evidence");
        var result = await service.CreateAsync(
            Actor(PermissionKeys.DocumentsView),
            CreateCommand(content),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Forbidden, result.Status);
        Assert.Empty(binary.WrittenKeys);
    }

    [Fact]
    public async Task DownloadFailsClosedWhenBinaryHashDiffersFromMetadata()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary);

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
    public async Task RestrictedEvidenceRequiresRestrictedPermissionEvenForMetadataRead()
    {
        var store = new RecordingStore();
        var binary = new RecordingBinaryStore();
        var service = Service(store, binary);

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

        var result = await service.GetAsync(
            Actor(PermissionKeys.DocumentsView),
            1,
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Forbidden, result.Status);
    }

    private static DocumentEvidenceService Service(
        RecordingStore store,
        RecordingBinaryStore binary) =>
        new(
            store,
            binary,
            new DocumentStorageOptions("unused", 1024 * 1024));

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

    private static MemoryStream Stream(string value) =>
        new(System.Text.Encoding.UTF8.GetBytes(value));

    private sealed class RecordingStore : IDocumentEvidenceStore
    {
        private DocumentEvidenceSnapshot? _evidence;
        private readonly List<(DocumentEvidenceVersionSnapshot Version, string StorageKey)> _versions = [];

        public DocumentEvidenceStoreStatus CreateStatus { get; init; } =
            DocumentEvidenceStoreStatus.Success;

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
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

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
                    selected.StorageKey));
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
