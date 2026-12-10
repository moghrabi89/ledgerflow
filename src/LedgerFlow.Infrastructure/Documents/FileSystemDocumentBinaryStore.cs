using System.Globalization;
using System.Security.Cryptography;
using LedgerFlow.Application.Documents;

namespace LedgerFlow.Infrastructure.Documents;

public sealed class FileSystemDocumentBinaryStore : IDocumentBinaryStore, IDocumentBinaryInventory
{
    private const int BufferSize = 81920;
    private readonly string _rootPath;
    private readonly string _rootPrefix;

    public FileSystemDocumentBinaryStore(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            throw new ArgumentException("Document storage root path is required.", nameof(rootPath));
        }

        _rootPath = Path.GetFullPath(
            Path.IsPathRooted(rootPath)
                ? rootPath
                : Path.Combine(AppContext.BaseDirectory, rootPath));
        _rootPrefix = _rootPath.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    public async Task<DocumentBinaryWriteResult> WriteImmutableAsync(
        DocumentBinaryWriteRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);

        if (request.ExpectedLengthBytes <= 0)
        {
            throw new InvalidDataException("Expected document length must be positive.");
        }

        var path = ResolvePath(request.StorageKey);
        var directory = Path.GetDirectoryName(path)
            ?? throw new IOException("Document storage path has no parent directory.");
        Directory.CreateDirectory(directory);

        if (File.Exists(path))
        {
            throw new IOException("Document storage key already exists.");
        }

        var temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using var incremental = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;

            await using (var output = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await request.Content.ReadAsync(
                           buffer.AsMemory(0, buffer.Length),
                           cancellationToken)) > 0)
                {
                    total += read;
                    if (total > request.ExpectedLengthBytes)
                    {
                        throw new InvalidDataException(
                            "Document payload exceeds the declared content length.");
                    }

                    incremental.AppendData(buffer, 0, read);
                    await output.WriteAsync(
                        buffer.AsMemory(0, read),
                        cancellationToken);
                }

                await output.FlushAsync(cancellationToken);
            }

            if (total != request.ExpectedLengthBytes)
            {
                throw new InvalidDataException(
                    "Document payload length does not match the declared content length.");
            }

            var hash = Convert.ToHexString(incremental.GetHashAndReset());
            if (!string.IsNullOrWhiteSpace(request.ExpectedHashSha256) &&
                !string.Equals(
                    hash,
                    request.ExpectedHashSha256.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    "Document payload SHA-256 does not match the expected hash.");
            }

            File.Move(temporaryPath, path, overwrite: false);
            return new(
                request.StorageKey,
                total,
                hash);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    public async Task<DocumentBinaryReadResult?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        var path = ResolvePath(storageKey);
        if (!File.Exists(path))
        {
            return null;
        }

        var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        try
        {
            using var sha256 = SHA256.Create();
            var hash = await sha256.ComputeHashAsync(stream, cancellationToken);
            var length = stream.Length;
            stream.Position = 0;
            return new(
                stream,
                length,
                Convert.ToHexString(hash));
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    public Task DeleteAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolvePath(storageKey);
        File.Delete(path);
        return Task.CompletedTask;
    }

    public Task<DocumentBinaryInventorySnapshot> InspectAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(companyId),
                "CompanyId must be positive.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var temporaryArtifacts = 0;
        var companyRoot = Path.Combine(
            _rootPath,
            companyId.ToString(CultureInfo.InvariantCulture));
        if (!Directory.Exists(companyRoot))
        {
            return Task.FromResult(
                new DocumentBinaryInventorySnapshot(keys, temporaryArtifacts));
        }

        foreach (var path in Directory.EnumerateFiles(
                     companyRoot,
                     "*",
                     SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fileName = Path.GetFileName(path);
            if (fileName.Contains(".tmp-", StringComparison.Ordinal))
            {
                temporaryArtifacts++;
                continue;
            }

            var relative = Path.GetRelativePath(_rootPath, path)
                .Replace(Path.DirectorySeparatorChar, '/')
                .Replace(Path.AltDirectorySeparatorChar, '/');
            keys.Add(relative);
        }

        return Task.FromResult(
            new DocumentBinaryInventorySnapshot(keys, temporaryArtifacts));
    }

    private string ResolvePath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            throw new IOException("Document storage key is required.");
        }

        var segments = storageKey.Split(
            '/',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0 ||
            segments.Any(segment =>
                segment is "." or ".." ||
                segment.Any(character =>
                    !char.IsAsciiLetterOrDigit(character) &&
                    character is not '-' and not '_')))
        {
            throw new IOException("Document storage key is invalid.");
        }

        var relativePath = Path.Combine(segments);
        var fullPath = Path.GetFullPath(Path.Combine(_rootPath, relativePath));
        if (!fullPath.StartsWith(_rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Document storage key escapes the configured root.");
        }

        return fullPath;
    }

    private static void TryDelete(string path)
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
}
