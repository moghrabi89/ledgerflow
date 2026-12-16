using System.Net;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Contracts.Documents;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class DocumentEvidencePanelViewModelTests
{
    [Fact]
    public async Task RefreshBindsAuditorToExactBusinessRecordAndVersionLineage()
    {
        var client = new RecordingDocumentEvidenceApiClient();
        var viewModel = new DocumentEvidencePanelViewModel(client);
        viewModel.BindRecord("JournalEntry", 42, "Journal JV-2026-000042");

        await viewModel.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal("JournalEntry", viewModel.RecordType);
        Assert.Equal(42, viewModel.RecordId);
        Assert.NotNull(viewModel.Policy);
        Assert.True(viewModel.CanAttach);
        var evidence = Assert.Single(viewModel.Evidence);
        Assert.Equal("JournalEntry", evidence.RecordType);
        Assert.Equal(42, evidence.RecordId);
        Assert.Equal(2, viewModel.Versions.Count);
        Assert.Equal(2, viewModel.SelectedVersion?.VersionNumber);
        Assert.Equal(("JournalEntry", 42L), client.LastPolicyIdentity);
        Assert.Equal(("JournalEntry", 42L), client.LastListIdentity);
    }

    [Fact]
    public async Task ContextSwitchClearsStaleEvidenceBeforeNewRecordIsRead()
    {
        var client = new RecordingDocumentEvidenceApiClient();
        var viewModel = new DocumentEvidencePanelViewModel(client);
        viewModel.BindRecord("JournalEntry", 42, "Journal 42");
        await viewModel.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(viewModel.Evidence);

        viewModel.BindRecord("JournalEntry", 43, "Journal 43");

        Assert.Empty(viewModel.Evidence);
        Assert.Empty(viewModel.Versions);
        Assert.Null(viewModel.Policy);
        Assert.Null(viewModel.SelectedEvidence);
        Assert.Equal(43, viewModel.RecordId);
    }

    [Fact]
    public async Task UnavailableGovernanceFailsClosedWithoutInventingPolicy()
    {
        var client = new RecordingDocumentEvidenceApiClient
        {
            GovernanceUnavailable = true
        };
        var viewModel = new DocumentEvidencePanelViewModel(client);
        viewModel.BindRecord("Voucher", 77, "Receipt Draft #77");

        await viewModel.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Null(viewModel.Policy);
        Assert.False(viewModel.CanAttach);
        Assert.Empty(viewModel.Evidence);
        Assert.Contains(
            "unavailable",
            viewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "no retention or classification value was guessed",
            viewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AttachmentUsesExactRecordIdentityAndCallerShaThenRefreshes()
    {
        var client = new RecordingDocumentEvidenceApiClient();
        var viewModel = new DocumentEvidencePanelViewModel(client);
        viewModel.BindRecord("Voucher", 91, "Payment Draft #91");
        await viewModel.RefreshAsync(TestContext.Current.CancellationToken);

        var path = Path.Combine(
            Path.GetTempPath(),
            $"ledgerflow-evidence-{Guid.NewGuid():N}.pdf");
        var bytes = Encoding.UTF8.GetBytes("supporting-evidence");
        await File.WriteAllBytesAsync(
            path,
            bytes,
            TestContext.Current.CancellationToken);

        try
        {
            await viewModel.AttachAsync(
                path,
                TestContext.Current.CancellationToken);

            Assert.NotNull(client.LastUpload);
            Assert.Equal("Voucher", client.LastUpload.RecordType);
            Assert.Equal(91, client.LastUpload.RecordId);
            Assert.Equal("SupportingEvidence", client.LastUpload.DocumentType);
            Assert.Equal(
                Convert.ToHexString(SHA256.HashData(bytes)),
                client.LastUpload.ContentHashSha256);
            Assert.Contains(
                "attached",
                viewModel.StatusMessage,
                StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task CorruptedDownloadFailsVerificationAndIsNeverWritten()
    {
        var client = new RecordingDocumentEvidenceApiClient
        {
            CorruptDownload = true
        };
        var viewModel = new DocumentEvidencePanelViewModel(client);
        viewModel.BindRecord("JournalEntry", 42, "Journal 42");
        await viewModel.RefreshAsync(TestContext.Current.CancellationToken);

        var destination = Path.Combine(
            Path.GetTempPath(),
            $"ledgerflow-corrupt-{Guid.NewGuid():N}.pdf");

        try
        {
            var saved = await viewModel.SaveVerifiedCopyAsync(
                destination,
                TestContext.Current.CancellationToken);

            Assert.False(saved);
            Assert.False(File.Exists(destination));
            Assert.Contains(
                "FAILED",
                viewModel.StatusMessage,
                StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task VerifiedDownloadWritesOnlyContentMatchingPersistedSha()
    {
        var client = new RecordingDocumentEvidenceApiClient();
        var viewModel = new DocumentEvidencePanelViewModel(client);
        viewModel.BindRecord("JournalEntry", 42, "Journal 42");
        await viewModel.RefreshAsync(TestContext.Current.CancellationToken);

        var destination = Path.Combine(
            Path.GetTempPath(),
            $"ledgerflow-verified-{Guid.NewGuid():N}.pdf");

        try
        {
            var saved = await viewModel.SaveVerifiedCopyAsync(
                destination,
                TestContext.Current.CancellationToken);

            Assert.True(saved);
            Assert.Equal(client.CleanContent, await File.ReadAllBytesAsync(
                destination,
                TestContext.Current.CancellationToken));
            Assert.Equal(
                Convert.ToHexString(SHA256.HashData(client.CleanContent)),
                viewModel.LastVerifiedHashSha256);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    public sealed class RecordingDocumentEvidenceApiClient
        : IDocumentEvidenceApiClient
    {
        public byte[] CleanContent { get; } =
            Encoding.UTF8.GetBytes("verified-document-content");

        public bool GovernanceUnavailable { get; init; }

        public bool CorruptDownload { get; init; }

        public (string RecordType, long RecordId)? LastPolicyIdentity { get; private set; }

        public (string RecordType, long RecordId)? LastListIdentity { get; private set; }

        public DocumentEvidenceUploadRequest? LastUpload { get; private set; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<DocumentEvidencePolicyResponse> GetPolicyAsync(
            string recordType,
            long recordId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastPolicyIdentity = (recordType, recordId);

            if (GovernanceUnavailable)
            {
                throw new DocumentEvidenceApiException(
                    HttpStatusCode.Conflict,
                    "DOCUMENT_GOVERNANCE_POLICY_UNAVAILABLE",
                    "Evidence governance is unavailable; no retention or classification value was guessed.",
                    "{}");
            }

            return Task.FromResult(new DocumentEvidencePolicyResponse(
                recordType,
                recordId,
                3,
                new DateOnly(2033, 12, 8)));
        }

        public Task<IReadOnlyList<DocumentEvidenceResponse>> ListAsync(
            string recordType,
            long recordId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastListIdentity = (recordType, recordId);
            return Task.FromResult<IReadOnlyList<DocumentEvidenceResponse>>(
                [Evidence(recordType, recordId)]);
        }

        public Task<IReadOnlyList<DocumentEvidenceVersionResponse>> ListVersionsAsync(
            long documentEvidenceId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hash = Convert.ToHexString(SHA256.HashData(CleanContent));
            return Task.FromResult<IReadOnlyList<DocumentEvidenceVersionResponse>>(
                [
                    Version(1, "evidence-v1.pdf", hash),
                    Version(2, "evidence-v2.pdf", hash)
                ]);
        }

        public async Task<DocumentEvidenceResponse> UploadAsync(
            DocumentEvidenceUploadRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastUpload = request;
            using var memory = new MemoryStream();
            await request.Content.CopyToAsync(memory, cancellationToken);
            Assert.Equal(request.ContentLengthBytes, memory.Length);
            Assert.Equal(
                request.ContentHashSha256,
                Convert.ToHexString(SHA256.HashData(memory.ToArray())));
            return Evidence(request.RecordType, request.RecordId);
        }

        public Task<DocumentEvidenceResponse> AddVersionAsync(
            DocumentEvidenceVersionUploadRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Evidence("JournalEntry", 42));
        }

        public Task<DocumentEvidenceDownloadedContent> DownloadAsync(
            long documentEvidenceId,
            int? versionNumber,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = CorruptDownload
                ? Encoding.UTF8.GetBytes("tampered-content")
                : CleanContent.ToArray();
            return Task.FromResult(new DocumentEvidenceDownloadedContent(
                bytes,
                "application/pdf",
                "evidence-v2.pdf"));
        }

        private DocumentEvidenceResponse Evidence(
            string recordType,
            long recordId)
        {
            var hash = Convert.ToHexString(SHA256.HashData(CleanContent));
            return new(
                501,
                recordType,
                recordId,
                "SupportingEvidence",
                3,
                new DateOnly(2033, 12, 8),
                2,
                Version(2, "evidence-v2.pdf", hash),
                Convert.ToBase64String(BitConverter.GetBytes(12L)));
        }

        private static DocumentEvidenceVersionResponse Version(
            int versionNumber,
            string fileName,
            string hash) =>
            new(
                600 + versionNumber,
                versionNumber,
                fileName,
                "application/pdf",
                25,
                hash,
                "test-scanner",
                "test-signatures",
                new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 10, 0, versionNumber, 0, DateTimeKind.Utc));
    }
}
