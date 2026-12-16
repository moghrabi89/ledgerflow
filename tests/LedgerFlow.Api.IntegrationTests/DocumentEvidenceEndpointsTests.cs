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
    public async Task PolicyEndpointExposesInheritedGovernanceAndFailsClosedWhenMissing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);

        var policy = await client.GetFromJsonAsync<DocumentEvidencePolicyResponse>(
            "/api/v1/documents/policy?recordType=JournalEntry&recordId=42",
            cancellationToken);
        Assert.NotNull(policy);
        Assert.Equal("JournalEntry", policy.RecordType);
        Assert.Equal(42, policy.RecordId);
        Assert.Equal((byte)DataClassification.SensitivePersonal, policy.Classification);
        Assert.Equal(new DateOnly(2033, 12, 8), policy.RetentionUntil);

        using var missing = await client.GetAsync(
            "/api/v1/documents/policy?recordType=Voucher&recordId=777",
            cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var problem = await missing.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains(
            "DOCUMENT_POLICY_NOT_FOUND",
            problem,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecoveryAuditRequiresManagePermissionAndReturnsIntegritySummary()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);
        using var forbidden = await limited.GetAsync(
            "/api/v1/documents/recovery/audit",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var admin = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);
        var audit = await admin.GetFromJsonAsync<DocumentEvidenceRecoveryAuditResponse>(
            "/api/v1/documents/recovery/audit",
            cancellationToken);
        Assert.NotNull(audit);
        Assert.True(audit.IsHealthy);
        Assert.Equal(0, audit.ActiveExpectedCount);
        Assert.Equal(0, audit.OrphanBinaryCount);
        Assert.Equal(0, audit.TemporaryArtifactCount);
    }

    [Fact]
    public async Task AuthorizedUploadIsScannedAuditedAndDownloadable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);

        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4\napi-document-evidence");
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
        Assert.Equal("api-test-scanner", evidence.LatestVersion.MalwareScanEngine);
        Assert.NotNull(evidence.LatestVersion.MalwareScannedAtUtc);

        var listed = await client.GetFromJsonAsync<DocumentEvidenceResponse[]>(
            "/api/v1/documents?recordType=JournalEntry&recordId=42",
            cancellationToken);
        Assert.NotNull(listed);
        Assert.Contains(listed, item => item.Id == evidence.Id);

        var downloaded = await client.GetByteArrayAsync(
            $"/api/v1/documents/{evidence.Id}/content",
            cancellationToken);
        Assert.Equal(bytes, downloaded);
        Assert.Contains(
            DocumentEvidenceRestrictedAccessKind.Download,
            _factory.EvidenceStore.AccessAudits);
    }

    [Fact]
    public async Task DeleteReturnsRetentionBlockInsteadOfPurgingProtectedEvidence()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);

        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4\nretained-document-evidence");
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");

        using var upload = await client.PostAsync(
            "/api/v1/documents?recordType=JournalEntry&recordId=42&documentType=SupportingEvidence&fileName=retained.pdf&contentType=application%2Fpdf&requestedClassification=1&requestedRetentionDays=365",
            content,
            cancellationToken);
        upload.EnsureSuccessStatusCode();

        var evidence = await upload.Content.ReadFromJsonAsync<DocumentEvidenceResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(evidence);

        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"/api/v1/documents/{evidence.Id}")
        {
            Content = JsonContent.Create(
                new DeleteDocumentEvidenceRequest(
                    "Controlled disposal review.",
                    evidence.RowVersion))
        };
        using var response = await client.SendAsync(request, cancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problemText = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("DOCUMENT_RETENTION_BLOCK", problemText, StringComparison.Ordinal);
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
            services.RemoveAll<IDocumentEvidenceGovernanceProvisioner>();
            services.AddSingleton<IDocumentEvidenceGovernanceProvisioner>(
                new TestDocumentEvidenceGovernanceProvisioner(EvidenceStore));
            services.RemoveAll<IDocumentBinaryStore>();
            services.AddSingleton<IDocumentBinaryStore>(BinaryStore);
            services.RemoveAll<IDocumentEvidenceRecoveryStore>();
            services.AddSingleton<IDocumentEvidenceRecoveryStore, TestDocumentEvidenceRecoveryStore>();
            services.RemoveAll<IDocumentBinaryInventory>();
            services.AddSingleton<IDocumentBinaryInventory, TestDocumentBinaryInventory>();
            services.RemoveAll<IDocumentMalwareScanner>();
            services.AddSingleton<IDocumentMalwareScanner, TestDocumentMalwareScanner>();
            services.RemoveAll<DocumentStorageOptions>();
            services.AddSingleton(new DocumentStorageOptions("unused", 1024 * 1024));
        });
    }
}

public sealed class TestDocumentEvidenceGovernanceProvisioner(
    TestDocumentEvidenceStore store)
    : IDocumentEvidenceGovernanceProvisioner
{
    public async Task<DocumentEvidenceGovernanceProvisionResult> EnsureAsync(
        DocumentEvidenceActor actor,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        var policy = await store.ResolveLinkedRecordPolicyAsync(
            actor.CompanyId,
            recordType,
            recordId,
            cancellationToken);
        return policy is null
            ? new(
                DocumentEvidenceGovernanceProvisionStatus.SourceNotFound,
                null,
                ["The linked accounting record does not exist."])
            : new(
                DocumentEvidenceGovernanceProvisionStatus.Success,
                policy,
                []);
    }
}

public sealed class TestDocumentEvidenceRecoveryStore : IDocumentEvidenceRecoveryStore
{
    public Task<IReadOnlyList<DocumentEvidenceRecoveryReference>> ListReferencesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<DocumentEvidenceRecoveryReference>>([]);
    }
}

public sealed class TestDocumentBinaryInventory : IDocumentBinaryInventory
{
    public Task<DocumentBinaryInventorySnapshot> InspectAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            new DocumentBinaryInventorySnapshot(
                new HashSet<string>(StringComparer.Ordinal),
                0));
    }
}

public sealed class TestDocumentMalwareScanner : IDocumentMalwareScanner
{
    public Task<DocumentMalwareScanResult> ScanAsync(
        DocumentMalwareScanRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            new DocumentMalwareScanResult(
                DocumentMalwareScanVerdict.Clean,
                "api-test-scanner",
                "api-test-signatures",
                null,
                null));
    }
}

public sealed class TestDocumentEvidenceStore : IDocumentEvidenceStore
{
    private readonly object _gate = new();
    private long _nextEvidenceId = 1;
    private long _nextVersionId = 1;
    private readonly Dictionary<long, TestEvidence> _evidence = [];

    public List<DocumentEvidenceRestrictedAccessKind> AccessAudits { get; } = [];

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
                        !item.DeletionPending &&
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
                item.CompanyId == companyId &&
                !item.DeletionPending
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
                item.CompanyId != companyId ||
                item.DeletionPending)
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
                command.MalwareScanEngine,
                command.MalwareScanSignatureVersion,
                command.MalwareScannedAtUtc,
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
                BitConverter.GetBytes(evidenceId));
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
                item.CompanyId != actor.CompanyId ||
                item.DeletionPending)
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
                command.MalwareScanEngine,
                command.MalwareScanSignatureVersion,
                command.MalwareScannedAtUtc,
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
                item.CompanyId != companyId ||
                item.DeletionPending)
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
                    selected.StorageKey,
                    selected.Snapshot.MalwareScanEngine,
                    selected.Snapshot.MalwareScanSignatureVersion,
                    selected.Snapshot.MalwareScannedAtUtc));
        }
    }

    public Task<DocumentEvidenceDeletionCandidate?> GetDeletionCandidateAsync(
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
                return Task.FromResult<DocumentEvidenceDeletionCandidate?>(null);
            }

            return Task.FromResult<DocumentEvidenceDeletionCandidate?>(
                new(
                    item.Snapshot.Id,
                    item.Snapshot.Classification,
                    item.DeletionPending,
                    item.Snapshot.RowVersion.ToArray()));
        }
    }

    public Task<DocumentEvidenceStoreResult<DocumentEvidenceDeletionPlan>> BeginDeletionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_evidence.TryGetValue(documentEvidenceId, out var item) ||
                item.CompanyId != actor.CompanyId)
            {
                return Task.FromResult(
                    new DocumentEvidenceStoreResult<DocumentEvidenceDeletionPlan>(
                        DocumentEvidenceStoreStatus.NotFound,
                        null));
            }

            return Task.FromResult(
                new DocumentEvidenceStoreResult<DocumentEvidenceDeletionPlan>(
                    DocumentEvidenceStoreStatus.BlockedByRetention,
                    null));
        }
    }

    public Task<DocumentEvidenceStoreStatus> CompleteDeletionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        CancellationToken cancellationToken) =>
        Task.FromResult(DocumentEvidenceStoreStatus.Success);

    public Task RecordRestrictedAccessAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        DocumentEvidenceRestrictedAccessKind kind,
        int? versionNumber,
        string? contentHashSha256,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            AccessAudits.Add(kind);
        }

        return Task.CompletedTask;
    }

    private sealed class TestEvidence(
        long companyId,
        DocumentEvidenceSnapshot snapshot,
        List<TestVersion> versions)
    {
        public long CompanyId { get; } = companyId;
        public DocumentEvidenceSnapshot Snapshot { get; set; } = snapshot;
        public List<TestVersion> Versions { get; } = versions;
        public bool DeletionPending { get; set; }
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
