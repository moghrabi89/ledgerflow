using System.IO;
using LedgerFlow.Application.Documents;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Tests;

public sealed class DocumentEvidenceRecoveryServiceTests
{
    [Fact]
    public async Task AuditRequiresManagePermissionWithoutTouchingStorage()
    {
        var store = new RecordingRecoveryStore([]);
        var binary = new RecordingBinaryStore();
        var inventory = new RecordingInventory(
            new DocumentBinaryInventorySnapshot(
                new HashSet<string>(StringComparer.Ordinal),
                0));
        var service = new DocumentEvidenceRecoveryService(store, binary, inventory);

        var result = await service.AuditAsync(
            Actor(PermissionKeys.DocumentsView),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.Calls);
        Assert.Equal(0, inventory.Calls);
        Assert.Equal(0, binary.OpenCalls);
    }

    [Fact]
    public async Task HealthyAuditVerifiesEveryActiveBinary()
    {
        var store = new RecordingRecoveryStore(
        [
            new(
                "1/active",
                3,
                "ABC",
                DocumentEvidenceBinaryLifecycle.Active),
            new(
                "1/deletion-complete",
                0,
                string.Empty,
                DocumentEvidenceBinaryLifecycle.Deleted)
        ]);
        var binary = new RecordingBinaryStore();
        binary.Results["1/active"] = new(
            new MemoryStream([1, 2, 3], writable: false),
            3,
            "ABC");
        var inventory = new RecordingInventory(
            new DocumentBinaryInventorySnapshot(
                new HashSet<string>(["1/active"], StringComparer.Ordinal),
                0));
        var service = new DocumentEvidenceRecoveryService(store, binary, inventory);

        var result = await service.AuditAsync(
            Actor(PermissionKeys.DocumentsManage),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Success, result.Status);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.IsHealthy);
        Assert.Equal(1, result.Value.ActiveExpectedCount);
        Assert.Equal(1, result.Value.VerifiedActiveCount);
        Assert.Equal(0, result.Value.MissingActiveCount);
        Assert.Equal(1, binary.OpenCalls);
    }

    [Fact]
    public async Task AuditReportsMissingCorruptUnreadableOrphanAndDeletionResiduals()
    {
        var store = new RecordingRecoveryStore(
        [
            new("1/verified", 3, "GOOD", DocumentEvidenceBinaryLifecycle.Active),
            new("1/missing", 3, "GOOD", DocumentEvidenceBinaryLifecycle.Active),
            new("1/corrupt", 3, "GOOD", DocumentEvidenceBinaryLifecycle.Active),
            new("1/unreadable", 3, "GOOD", DocumentEvidenceBinaryLifecycle.Active),
            new("1/pending", 3, "GOOD", DocumentEvidenceBinaryLifecycle.DeletionPending),
            new("1/deleted", 3, "GOOD", DocumentEvidenceBinaryLifecycle.Deleted)
        ]);
        var binary = new RecordingBinaryStore();
        binary.Results["1/verified"] = new(
            new MemoryStream([1, 2, 3], writable: false),
            3,
            "GOOD");
        binary.Results["1/corrupt"] = new(
            new MemoryStream([1, 2, 3], writable: false),
            3,
            "BAD");
        binary.ThrowOnOpen.Add("1/unreadable");

        var inventory = new RecordingInventory(
            new DocumentBinaryInventorySnapshot(
                new HashSet<string>(
                [
                    "1/verified",
                    "1/corrupt",
                    "1/unreadable",
                    "1/pending",
                    "1/deleted",
                    "1/orphan"
                ],
                StringComparer.Ordinal),
                2));
        var service = new DocumentEvidenceRecoveryService(store, binary, inventory);

        var result = await service.AuditAsync(
            Actor(PermissionKeys.DocumentsManage),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.Success, result.Status);
        Assert.NotNull(result.Value);
        Assert.False(result.Value.IsHealthy);
        Assert.Equal(4, result.Value.ActiveExpectedCount);
        Assert.Equal(1, result.Value.VerifiedActiveCount);
        Assert.Equal(1, result.Value.MissingActiveCount);
        Assert.Equal(1, result.Value.CorruptActiveCount);
        Assert.Equal(1, result.Value.UnreadableActiveCount);
        Assert.Equal(1, result.Value.OrphanBinaryCount);
        Assert.Equal(1, result.Value.DeletionPendingBinaryCount);
        Assert.Equal(1, result.Value.DeletedBinaryStillPresentCount);
        Assert.Equal(2, result.Value.TemporaryArtifactCount);
    }

    [Fact]
    public async Task InventoryIoFailureReturnsStorageFailure()
    {
        var store = new RecordingRecoveryStore([]);
        var binary = new RecordingBinaryStore();
        var inventory = new RecordingInventory(
            new DocumentBinaryInventorySnapshot(
                new HashSet<string>(StringComparer.Ordinal),
                0))
        {
            ThrowIo = true
        };
        var service = new DocumentEvidenceRecoveryService(store, binary, inventory);

        var result = await service.AuditAsync(
            Actor(PermissionKeys.DocumentsManage),
            TestContext.Current.CancellationToken);

        Assert.Equal(DocumentEvidenceOperationStatus.StorageFailure, result.Status);
        Assert.Null(result.Value);
        Assert.Single(result.Errors);
    }

    private static DocumentEvidenceActor Actor(params string[] permissions) =>
        new(
            1,
            7,
            new HashSet<string>(permissions, StringComparer.Ordinal),
            Guid.Parse("8d516cf6-2aad-4bb4-a68a-58cd126ac551"),
            new DateTime(2026, 12, 10, 6, 0, 0, DateTimeKind.Utc));

    private sealed class RecordingRecoveryStore(
        IReadOnlyList<DocumentEvidenceRecoveryReference> references)
        : IDocumentEvidenceRecoveryStore
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<DocumentEvidenceRecoveryReference>> ListReferencesAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(references);
        }
    }

    private sealed class RecordingInventory(
        DocumentBinaryInventorySnapshot snapshot)
        : IDocumentBinaryInventory
    {
        public bool ThrowIo { get; init; }

        public int Calls { get; private set; }

        public Task<DocumentBinaryInventorySnapshot> InspectAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            if (ThrowIo)
            {
                throw new IOException("inventory unavailable");
            }

            return Task.FromResult(snapshot);
        }
    }

    private sealed class RecordingBinaryStore : IDocumentBinaryStore
    {
        public Dictionary<string, DocumentBinaryReadResult> Results { get; } =
            new(StringComparer.Ordinal);

        public HashSet<string> ThrowOnOpen { get; } =
            new(StringComparer.Ordinal);

        public int OpenCalls { get; private set; }

        public Task<DocumentBinaryWriteResult> WriteImmutableAsync(
            DocumentBinaryWriteRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DocumentBinaryReadResult?> OpenReadAsync(
            string storageKey,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenCalls++;
            if (ThrowOnOpen.Contains(storageKey))
            {
                throw new IOException("unreadable");
            }

            return Task.FromResult(
                Results.TryGetValue(storageKey, out var result)
                    ? result
                    : null);
        }

        public Task DeleteAsync(
            string storageKey,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
