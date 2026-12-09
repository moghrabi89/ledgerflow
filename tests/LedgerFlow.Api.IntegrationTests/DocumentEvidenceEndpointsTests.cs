using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.Documents;
using LedgerFlow.Contracts;
using LedgerFlow.Contracts.Documents;
using LedgerFlow.Domain.Privacy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class DocumentEvidenceEndpointsTests
    : IClassFixture<DocumentEvidenceTestWebApplicationFactory>
{
    private readonly DocumentEvidenceTestWebApplicationFactory _factory;

    public DocumentEvidenceEndpointsTests(
        DocumentEvidenceTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task DocumentEndpointsRequireAuthenticationAndPermission()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var anonymous = _factory.CreateClient();
        using var unauthenticated = await anonymous.GetAsync(
            "/api/v1/documents?recordType=JournalEntry&recordId=42",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);

        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);
        using var forbidden = await limited.GetAsync(
            "/api/v1/documents?recordType=JournalEntry&recordId=42",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task AuthorizedUploadCanBeReadAndDownloadedWithVerifiedHash()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);

        var bytes = Encoding.UTF8.GetBytes("api-document-evidence");
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");

        using var upload = await client.PostAsync(
            "/api/v1/documents?recordType=JournalEntry&recordId=42&documentType=SupportingEvidence&fileName=invoice.pdf&contentType=application%2Fpdf&requestedClassification=1&requestedRetentionDays=365",
            content,
            cancellationToken);
        upload.EnsureSuccessStatusCode();

        var evidence = await upload.Content.ReadFromJsonAsync<DocumentEvidenceResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(evidence);
        Assert.Equal((byte)DataClassification.SensitivePersonal, evidence.Classification);
        Assert.Equal(64, evidence.LatestVersion.ContentHashSha256.Length);

        var listed = await client.GetFromJsonAsync<DocumentEvidenceResponse[]>(
            "/api/v1/documents?recordType=JournalEntry&recordId=42",
            cancellationToken);
        Assert.NotNull(listed);
        Assert.Contains(listed, item => item.Id == evidence.Id);

        var downloaded = await client.GetByteArrayAsync(
            $"/api/v1/documents/{evidence.Id}/content",
            cancellationToken);
        Assert.Equal(bytes, downloaded);
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "DOCUMENT-EVIDENCE-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}

public sealed class DocumentEvidenceTestWebApplicationFactory
    : SecurityTestWebApplicationFactory
{
    public TestDocumentEvidenceStore EvidenceStore { get; } = new();
    public TestDocumentBinaryStore BinaryStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDocumentEvidenceStore>();
            services.AddSingleton<IDocumentEvidenceStore>(EvidenceStore);
            services.RemoveAll<IDocumentBinaryStore>();
            services.AddSingleton<IDocumentBinaryStore>(BinaryStore);
            services.RemoveAll<DocumentStorageOptions>();
            services.AddSingleton(new DocumentStorageOptions("unused", 1024 * 1024));
        });
    }
}

public sealed class TestDocumentEvidenceStore : IDocumentEvidenceStore
{
    private readonly object _gate = new();
    private long _nextEvidenceId = 1;
    private long _nextVersionId = 1;
    private readonly Dictionary<long, TestEvidence> _evidence = [];

    public Task<LinkedRecordEvidencePolicy?> ResolveLinkedRecordPolicyAsync(
        long companyId,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId != 1 ||
            !string.Equals(recordType, "JournalEntry", StringComparison.Ordinal) ||
            recordId != 42)
        {
            return Task.FromResult<LinkedRecordEvidencePolicy?>(null);
        }

        return Task.FromResult<LinkedRecordEvidencePolicy?>(
            new(
                900,
                recordType,
                recordId,
                DataClassification.SensitivePersonal,
                2555,
                new DateOnly(2026, 12, 9),
                new DateOnly(2033, 12, 8),
                BitConverter.GetBytes(1L)));
    }

    public Task<IReadOnlyList<DocumentEvidenceSnapshot>> ListAsync(
        long companyId,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<DocumentEvidenceSnapshot>>(
                _evidence.Values
                    .Where(item =>
                        item.CompanyId == companyId &&
                        item.Snapshot.RecordType == recordType &&
                        item.Snapshot.RecordId == recordId)
                    .Select(item => item.Snapshot)
                    .ToArray());
        }
    }

    public Task<DocumentEvidenceSnapshot?> GetAsync(
        long companyId,
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(
                _evidence.TryGetValue(documentEvidenceId, out var item) &&
                item.CompanyId == companyId
                    ? item.Snapshot
                    : null);
        }
    }

    public Task<IReadOnlyList<DocumentEvidenceVersionSnapshot>> ListVersionsAsync(
        long companyId,
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_evidence.TryGetValue(documentEvidenceId, out var item) ||
                item.CompanyId != companyId)
            {
                return Task.FromResult<IReadOnlyList<DocumentEvidenceVersionSnapshot>>([]);
            }

            return Task.FromResult<IReadOnlyList<DocumentEvidenceVersionSnapshot>>(
                item.Versions.Select(version => version.Snapshot).ToArray());
        }
    }

    public Task<DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>> CreateAsync(
        DocumentEvidenceActor actor,
        CreateDocumentEvidencePersistenceCommand command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var evidenceId = _nextEvidenceId++;
            var version = new DocumentEvidenceVersionSnapshot(
                _nextVersionId++,
                1,
                command.FileName,
                command.ContentType,
                command.ContentLengthBytes,
                command.ContentHashSha256,
                actor.OccurredAtUtc);
            var snapshot = new DocumentEvidenceSnapshot(
                evidenceId,
                command.PrivacyGovernedRecordId,
                command.RecordType,
                command.RecordId,
                command.DocumentType,
                command.Classification,
                command.RetentionUntil,
                1,
                version,
                BitConverter.GetBytes(1L));
            _evidence[evidenceId] = new(
                actor.CompanyId,
                snapshot,
                [new(version, command.StorageKey)]);
            return Task.FromResult(
                new DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>(
                    DocumentEvidenceStoreStatus.Success,
                    snapshot));
        }
    }

    public Task<DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>> AddVersionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        AddDocumentEvidenceVersionPersistenceCommand command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_evidence.TryGetValue(documentEvidenceId, out var item) ||
                item.CompanyId != actor.CompanyId)
            {
                return Task.FromResult(
                    new DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>(
                        DocumentEvidenceStoreStatus.NotFound,
                        null));
            }

            var next = item.Snapshot.CurrentVersionNumber + 1;
            var version = new DocumentEvidenceVersionSnapshot(
                _nextVersionId++,
                next,
                command.FileName,
                command.ContentType,
                command.ContentLengthBytes,
                command.ContentHashSha256,
                actor.OccurredAtUtc);
            item.Versions.Add(new(version, command.StorageKey));
            item.Snapshot = item.Snapshot with
            {
                CurrentVersionNumber = next,
                LatestVersion = version,
                RowVersion = BitConverter.GetBytes((long)next)
            };
            return Task.FromResult(
                new DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>(
                    DocumentEvidenceStoreStatus.Success,
                    item.Snapshot));
        }
    }

    public Task<DocumentEvidenceBinaryDescriptor?> GetBinaryDescriptorAsync(
        long companyId,
        long documentEvidenceId,
        int? versionNumber,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_evidence.TryGetValue(documentEvidenceId, out var item) ||
                item.CompanyId != companyId)
            {
                return Task.FromResult<DocumentEvidenceBinaryDescriptor?>(null);
            }

            var selected = versionNumber is null
                ? item.Versions[^1]
                : item.Versions.SingleOrDefault(
                    version => version.Snapshot.VersionNumber == versionNumber);
            if (selected is null)
            {
                return Task.FromResult<DocumentEvidenceBinaryDescriptor?>(null);
            }

            return Task.FromResult<DocumentEvidenceBinaryDescriptor?>(
                new(
                    item.Snapshot.Id,
                    selected.Snapshot.VersionNumber,
                    item.Snapshot.Classification,
                    selected.Snapshot.FileName,
                    selected.Snapshot.ContentType,
                    selected.Snapshot.ContentLengthBytes,
                    selected.Snapshot.ContentHashSha256,
                    selected.StorageKey));
        }
    }

    private sealed class TestEvidence(
        long companyId,
        DocumentEvidenceSnapshot snapshot,
        List<TestVersion> versions)
    {
        public long CompanyId { get; } = companyId;
        public DocumentEvidenceSnapshot Snapshot { get; set; } = snapshot;
        public List<TestVersion> Versions { get; } = versions;
    }

    private sealed record TestVersion(
        DocumentEvidenceVersionSnapshot Snapshot,
        string StorageKey);
}

public sealed class TestDocumentBinaryStore : IDocumentBinaryStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, byte[]> _payloads = [];

    public async Task<DocumentBinaryWriteResult> WriteImmutableAsync(
        DocumentBinaryWriteRequest request,
        CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        await request.Content.CopyToAsync(memory, cancellationToken);
        var bytes = memory.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        lock (_gate)
        {
            _payloads.Add(request.StorageKey, bytes);
        }

        return new(request.StorageKey, bytes.LongLength, hash);
    }

    public Task<DocumentBinaryReadResult?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_payloads.TryGetValue(storageKey, out var bytes))
            {
                return Task.FromResult<DocumentBinaryReadResult?>(null);
            }

            var clone = bytes.ToArray();
            return Task.FromResult<DocumentBinaryReadResult?>(
                new(
                    new MemoryStream(clone, writable: false),
                    clone.LongLength,
                    Convert.ToHexString(SHA256.HashData(clone))));
        }
    }

    public Task DeleteAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _payloads.Remove(storageKey);
        }

        return Task.CompletedTask;
    }
}
