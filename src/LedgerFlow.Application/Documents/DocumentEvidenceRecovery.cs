using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Documents;

public enum DocumentEvidenceBinaryLifecycle : byte
{
    Active = 0,
    DeletionPending = 1,
    Deleted = 2
}

public sealed record DocumentEvidenceRecoveryReference(
    string StorageKey,
    long ExpectedLengthBytes,
    string ExpectedHashSha256,
    DocumentEvidenceBinaryLifecycle Lifecycle);

public sealed record DocumentBinaryInventorySnapshot(
    IReadOnlySet<string> StorageKeys,
    int TemporaryArtifactCount);

public sealed record DocumentEvidenceRecoveryAuditSnapshot(
    int ActiveExpectedCount,
    int VerifiedActiveCount,
    int MissingActiveCount,
    int CorruptActiveCount,
    int UnreadableActiveCount,
    int OrphanBinaryCount,
    int DeletionPendingBinaryCount,
    int DeletedBinaryStillPresentCount,
    int TemporaryArtifactCount)
{
    public bool IsHealthy =>
        ActiveExpectedCount == VerifiedActiveCount &&
        MissingActiveCount == 0 &&
        CorruptActiveCount == 0 &&
        UnreadableActiveCount == 0 &&
        OrphanBinaryCount == 0 &&
        DeletionPendingBinaryCount == 0 &&
        DeletedBinaryStillPresentCount == 0 &&
        TemporaryArtifactCount == 0;
}

public interface IDocumentEvidenceRecoveryStore
{
    Task<IReadOnlyList<DocumentEvidenceRecoveryReference>> ListReferencesAsync(
        long companyId,
        CancellationToken cancellationToken);
}

public interface IDocumentBinaryInventory
{
    Task<DocumentBinaryInventorySnapshot> InspectAsync(
        long companyId,
        CancellationToken cancellationToken);
}

public sealed class DocumentEvidenceRecoveryService(
    IDocumentEvidenceRecoveryStore recoveryStore,
    IDocumentBinaryStore binaryStore,
    IDocumentBinaryInventory inventory)
{
    public async Task<DocumentEvidenceResult<DocumentEvidenceRecoveryAuditSnapshot>> AuditAsync(
        DocumentEvidenceActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(PermissionKeys.DocumentsManage))
        {
            return new(
                DocumentEvidenceOperationStatus.Forbidden,
                null,
                []);
        }

        IReadOnlyList<DocumentEvidenceRecoveryReference> references;
        DocumentBinaryInventorySnapshot observed;
        try
        {
            references = await recoveryStore.ListReferencesAsync(
                actor.CompanyId,
                cancellationToken);
            observed = await inventory.InspectAsync(
                actor.CompanyId,
                cancellationToken);
        }
        catch (IOException exception)
        {
            return StorageFailure(exception.Message);
        }
        catch (UnauthorizedAccessException exception)
        {
            return StorageFailure(exception.Message);
        }

        var expectedKeys = references
            .Select(reference => reference.StorageKey)
            .ToHashSet(StringComparer.Ordinal);
        var orphanCount = observed.StorageKeys.Count(key => !expectedKeys.Contains(key));

        var active = 0;
        var verified = 0;
        var missing = 0;
        var corrupt = 0;
        var unreadable = 0;
        var deletionPendingBinary = 0;
        var deletedBinaryStillPresent = 0;

        foreach (var reference in references)
        {
            var present = observed.StorageKeys.Contains(reference.StorageKey);
            if (reference.Lifecycle == DocumentEvidenceBinaryLifecycle.DeletionPending)
            {
                if (present)
                {
                    deletionPendingBinary++;
                }

                continue;
            }

            if (reference.Lifecycle == DocumentEvidenceBinaryLifecycle.Deleted)
            {
                if (present)
                {
                    deletedBinaryStillPresent++;
                }

                continue;
            }

            active++;
            if (!present)
            {
                missing++;
                continue;
            }

            DocumentBinaryReadResult? read;
            try
            {
                read = await binaryStore.OpenReadAsync(
                    reference.StorageKey,
                    cancellationToken);
            }
            catch (IOException)
            {
                unreadable++;
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                unreadable++;
                continue;
            }

            if (read is null)
            {
                missing++;
                continue;
            }

            await using (read.Content)
            {
                if (read.ContentLengthBytes != reference.ExpectedLengthBytes ||
                    !string.Equals(
                        read.ContentHashSha256,
                        reference.ExpectedHashSha256,
                        StringComparison.OrdinalIgnoreCase))
                {
                    corrupt++;
                    continue;
                }
            }

            verified++;
        }

        return new(
            DocumentEvidenceOperationStatus.Success,
            new DocumentEvidenceRecoveryAuditSnapshot(
                active,
                verified,
                missing,
                corrupt,
                unreadable,
                orphanCount,
                deletionPendingBinary,
                deletedBinaryStillPresent,
                observed.TemporaryArtifactCount),
            []);
    }

    private static DocumentEvidenceResult<DocumentEvidenceRecoveryAuditSnapshot> StorageFailure(
        string error) =>
        new(
            DocumentEvidenceOperationStatus.StorageFailure,
            null,
            [error]);
}
