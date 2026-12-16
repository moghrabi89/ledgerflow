using System.IO;

namespace LedgerFlow.Application.Documents;

public sealed record DocumentBinaryWriteRequest(
    string StorageKey,
    Stream Content,
    long ExpectedLengthBytes,
    string? ExpectedHashSha256);

public sealed record DocumentBinaryWriteResult(
    string StorageKey,
    long StoredLengthBytes,
    string ContentHashSha256);

public sealed record DocumentBinaryReadResult(
    Stream Content,
    long ContentLengthBytes,
    string ContentHashSha256);

public interface IDocumentBinaryStore
{
    Task<DocumentBinaryWriteResult> WriteImmutableAsync(
        DocumentBinaryWriteRequest request,
        CancellationToken cancellationToken);

    Task<DocumentBinaryReadResult?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        string storageKey,
        CancellationToken cancellationToken);
}
