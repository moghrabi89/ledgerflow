using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Contracts.Documents;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed record VerifiedDocumentEvidenceContent(
    byte[] Content,
    string ContentType,
    string FileName,
    string ContentHashSha256);

public sealed class DocumentEvidencePanelViewModel : ObservableObject
{
    private readonly IDocumentEvidenceApiClient? _apiClient;

    private string? _recordType;
    private long? _recordId;
    private string _recordDisplay = "No business record selected";
    private DocumentEvidencePolicyResponse? _policy;
    private DocumentEvidenceResponse? _selectedEvidence;
    private DocumentEvidenceVersionResponse? _selectedVersion;
    private string _documentType = "SupportingEvidence";
    private string _statusMessage = "Save or load a business record to inspect supporting evidence.";
    private string? _lastVerifiedHashSha256;
    private bool _isBusy;

    public DocumentEvidencePanelViewModel(
        IDocumentEvidenceApiClient? apiClient = null)
    {
        _apiClient = apiClient;
    }

    public ObservableCollection<DocumentEvidenceResponse> Evidence { get; } = [];

    public ObservableCollection<DocumentEvidenceVersionResponse> Versions { get; } = [];

    public string? RecordType
    {
        get => _recordType;
        private set => SetProperty(ref _recordType, value);
    }

    public long? RecordId
    {
        get => _recordId;
        private set => SetProperty(ref _recordId, value);
    }

    public string RecordDisplay
    {
        get => _recordDisplay;
        private set => SetProperty(ref _recordDisplay, value);
    }

    public DocumentEvidencePolicyResponse? Policy
    {
        get => _policy;
        private set
        {
            if (SetProperty(ref _policy, value))
            {
                OnPropertyChanged(nameof(PolicyDisplay));
                OnPropertyChanged(nameof(CanAttach));
            }
        }
    }

    public DocumentEvidenceResponse? SelectedEvidence
    {
        get => _selectedEvidence;
        set
        {
            if (SetProperty(ref _selectedEvidence, value))
            {
                SelectedVersion = null;
                Versions.Clear();
                OnPropertyChanged(nameof(CanAddVersion));
                OnPropertyChanged(nameof(CanDownload));
            }
        }
    }

    public DocumentEvidenceVersionResponse? SelectedVersion
    {
        get => _selectedVersion;
        set
        {
            if (SetProperty(ref _selectedVersion, value))
            {
                OnPropertyChanged(nameof(CanDownload));
            }
        }
    }

    public string DocumentType
    {
        get => _documentType;
        set
        {
            if (SetProperty(ref _documentType, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanAttach));
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string? LastVerifiedHashSha256
    {
        get => _lastVerifiedHashSha256;
        private set => SetProperty(ref _lastVerifiedHashSha256, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanRefresh));
                OnPropertyChanged(nameof(CanAttach));
                OnPropertyChanged(nameof(CanAddVersion));
                OnPropertyChanged(nameof(CanDownload));
            }
        }
    }

    public bool HasRecord =>
        _apiClient is not null &&
        !string.IsNullOrWhiteSpace(RecordType) &&
        RecordId is > 0;

    public bool CanRefresh => HasRecord && !IsBusy;

    public bool CanAttach =>
        HasRecord &&
        Policy is not null &&
        !IsBusy &&
        !string.IsNullOrWhiteSpace(DocumentType);

    public bool CanAddVersion =>
        CanAttach &&
        SelectedEvidence is not null;

    public bool CanDownload =>
        HasRecord &&
        !IsBusy &&
        SelectedEvidence is not null;

    public string PolicyDisplay =>
        Policy is null
            ? "Evidence governance: not registered"
            : $"Evidence governance: {ClassificationName(Policy.Classification)}; retain until {Policy.RetentionUntil:yyyy-MM-dd}";

    public void BindRecord(
        string recordType,
        long? recordId,
        string recordDisplay)
    {
        var normalizedType = string.IsNullOrWhiteSpace(recordType)
            ? null
            : recordType.Trim();
        var validId = recordId is > 0 ? recordId : null;
        var identityChanged =
            !string.Equals(RecordType, normalizedType, StringComparison.Ordinal) ||
            RecordId != validId;

        RecordType = normalizedType;
        RecordId = validId;
        RecordDisplay = validId is null
            ? "No business record selected"
            : recordDisplay;

        if (identityChanged)
        {
            ClearLoadedEvidence();
        }

        StatusMessage = validId is null
            ? "Save or load a business record to inspect supporting evidence."
            : _apiClient is null
                ? "Evidence navigation is unavailable in this host."
                : "Evidence context ready. Refreshing verifies the linked governance policy and supporting evidence.";
        NotifyCapabilities();
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (!HasRecord || IsBusy)
        {
            return;
        }

        IsBusy = true;
        LastVerifiedHashSha256 = null;

        try
        {
            var policy = await _apiClient!.GetPolicyAsync(
                RecordType!,
                RecordId!.Value,
                cancellationToken);
            Policy = policy;

            var rows = await _apiClient.ListAsync(
                RecordType!,
                RecordId.Value,
                cancellationToken);

            Evidence.Clear();
            foreach (var row in rows.OrderByDescending(item => item.Id))
            {
                Evidence.Add(row);
            }

            SelectedEvidence = Evidence.FirstOrDefault();
            if (SelectedEvidence is not null)
            {
                await LoadVersionsCoreAsync(cancellationToken);
            }

            StatusMessage = Evidence.Count == 0
                ? "Governance verified. No supporting evidence is attached to this business record."
                : $"{Evidence.Count} supporting evidence item(s) loaded from the linked business record.";
        }
        catch (DocumentEvidenceApiException exception)
        {
            ClearLoadedEvidence();

            if (string.Equals(
                    exception.ProblemCode,
                    "DOCUMENT_GOVERNANCE_POLICY_UNAVAILABLE",
                    StringComparison.Ordinal))
            {
                StatusMessage =
                    exception.ProblemDetail ??
                    "Evidence governance is unavailable. Finalize the accounting record and configure an applicable P21 retention policy before attaching evidence.";
            }
            else if (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                StatusMessage =
                    "The linked accounting record is unavailable for evidence governance.";
            }
            else
            {
                StatusMessage =
                    $"Evidence service rejected the request ({(int)exception.StatusCode}{ProblemSuffix(exception.ProblemCode)}).";
            }
        }
        catch (HttpRequestException)
        {
            StatusMessage =
                "Evidence service is unavailable. The accounting transaction remains unchanged.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage =
                "Evidence refresh was interrupted. The accounting transaction remains unchanged.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StatusMessage = $"Evidence refresh failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadVersionsAsync(CancellationToken cancellationToken = default)
    {
        if (!HasRecord || SelectedEvidence is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await LoadVersionsCoreAsync(cancellationToken);
            StatusMessage =
                $"{Versions.Count} immutable version(s) loaded for {SelectedEvidence.LatestVersion.FileName}.";
        }
        catch (DocumentEvidenceApiException exception)
        {
            StatusMessage =
                $"Evidence versions could not be loaded ({(int)exception.StatusCode}{ProblemSuffix(exception.ProblemCode)}).";
        }
        catch (HttpRequestException)
        {
            StatusMessage = "Evidence service is unavailable while loading versions.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StatusMessage = $"Evidence version lookup failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task AttachAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (!CanAttach)
        {
            StatusMessage = Policy is null && HasRecord
                ? "Attachment is blocked until the business record has an authorized evidence-governance policy."
                : "Select a persisted business record and document type before attaching evidence.";
            return;
        }

        await UploadAsync(filePath, addVersion: false, cancellationToken);
    }

    public async Task AddVersionAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (!CanAddVersion)
        {
            StatusMessage = "Select an existing evidence item before adding an immutable version.";
            return;
        }

        await UploadAsync(filePath, addVersion: true, cancellationToken);
    }

    public async Task<bool> VerifySelectedAsync(
        CancellationToken cancellationToken = default) =>
        await LoadVerifiedContentAsync(cancellationToken) is not null;

    public async Task<VerifiedDocumentEvidenceContent?> LoadVerifiedContentAsync(
        CancellationToken cancellationToken = default)
    {
        if (!CanDownload)
        {
            StatusMessage = "Select an evidence item or version before verification.";
            return null;
        }

        IsBusy = true;
        try
        {
            var target = ResolveSelectedVersion();
            var downloaded = await _apiClient!.DownloadAsync(
                SelectedEvidence!.Id,
                target.VersionNumber,
                cancellationToken);

            var actualHash = Convert.ToHexString(SHA256.HashData(downloaded.Content));
            if (!string.Equals(
                    actualHash,
                    target.ContentHashSha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                LastVerifiedHashSha256 = actualHash;
                StatusMessage =
                    "Integrity verification FAILED. Downloaded content does not match the persisted SHA-256 and was not accepted.";
                return null;
            }

            LastVerifiedHashSha256 = actualHash;
            StatusMessage =
                $"Integrity verified for version {target.VersionNumber}: SHA-256 {actualHash}.";

            return new VerifiedDocumentEvidenceContent(
                downloaded.Content,
                downloaded.ContentType ?? target.ContentType,
                string.IsNullOrWhiteSpace(downloaded.FileName)
                    ? target.FileName
                    : downloaded.FileName,
                actualHash);
        }
        catch (DocumentEvidenceApiException exception)
        {
            StatusMessage =
                $"Evidence content could not be verified ({(int)exception.StatusCode}{ProblemSuffix(exception.ProblemCode)}).";
            return null;
        }
        catch (HttpRequestException)
        {
            StatusMessage = "Evidence service is unavailable during integrity verification.";
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StatusMessage = $"Evidence verification failed: {exception.Message}";
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> SaveVerifiedCopyAsync(
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var verified = await LoadVerifiedContentAsync(cancellationToken);
        if (verified is null)
        {
            return false;
        }

        try
        {
            await File.WriteAllBytesAsync(
                destinationPath,
                verified.Content,
                cancellationToken);
            StatusMessage =
                $"Verified copy saved. SHA-256 {verified.ContentHashSha256}.";
            return true;
        }
        catch (IOException exception)
        {
            StatusMessage = $"Verified content could not be saved: {exception.Message}";
            return false;
        }
        catch (UnauthorizedAccessException exception)
        {
            StatusMessage = $"Verified content could not be saved: {exception.Message}";
            return false;
        }
    }

    private async Task UploadAsync(
        string filePath,
        bool addVersion,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        IsBusy = true;
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length <= 0)
            {
                StatusMessage = "Select a non-empty file for document evidence.";
                return;
            }

            await using var stream = new FileStream(
                info.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var hashBytes = await SHA256.HashDataAsync(stream, cancellationToken);
            var hash = Convert.ToHexString(hashBytes);
            stream.Position = 0;

            if (addVersion)
            {
                await _apiClient!.AddVersionAsync(
                    new DocumentEvidenceVersionUploadRequest(
                        SelectedEvidence!.Id,
                        info.Name,
                        ContentType(info.Extension),
                        info.Length,
                        stream,
                        hash),
                    cancellationToken);
            }
            else
            {
                await _apiClient!.UploadAsync(
                    new DocumentEvidenceUploadRequest(
                        RecordType!,
                        RecordId!.Value,
                        DocumentType.Trim(),
                        info.Name,
                        ContentType(info.Extension),
                        info.Length,
                        stream,
                        hash),
                    cancellationToken);
            }

            await RefreshCoreAfterMutationAsync(cancellationToken);
            StatusMessage = addVersion
                ? $"Immutable document version added with SHA-256 {hash}."
                : $"Supporting evidence attached with SHA-256 {hash}.";
        }
        catch (DocumentEvidenceApiException exception)
        {
            if (string.Equals(
                    exception.ProblemCode,
                    "DOCUMENT_GOVERNANCE_POLICY_UNAVAILABLE",
                    StringComparison.Ordinal))
            {
                Policy = null;
                StatusMessage =
                    exception.ProblemDetail ??
                    "Attachment is blocked until the record is finalized and an applicable P21 evidence-retention policy is configured.";
            }
            else if (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                Policy = null;
                StatusMessage =
                    "Attachment is blocked because the linked accounting record is unavailable.";
            }
            else
            {
                StatusMessage =
                    $"Evidence upload was rejected ({(int)exception.StatusCode}{ProblemSuffix(exception.ProblemCode)}).";
            }
        }
        catch (HttpRequestException)
        {
            StatusMessage =
                "Evidence service is unavailable. No accounting state was changed.";
        }
        catch (IOException exception)
        {
            StatusMessage = $"Evidence file could not be read: {exception.Message}";
        }
        catch (UnauthorizedAccessException exception)
        {
            StatusMessage = $"Evidence file could not be read: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshCoreAfterMutationAsync(
        CancellationToken cancellationToken)
    {
        var rows = await _apiClient!.ListAsync(
            RecordType!,
            RecordId!.Value,
            cancellationToken);

        Evidence.Clear();
        foreach (var row in rows.OrderByDescending(item => item.Id))
        {
            Evidence.Add(row);
        }

        SelectedEvidence = Evidence.FirstOrDefault();
        if (SelectedEvidence is not null)
        {
            await LoadVersionsCoreAsync(cancellationToken);
        }
    }

    private async Task LoadVersionsCoreAsync(CancellationToken cancellationToken)
    {
        Versions.Clear();
        if (SelectedEvidence is null)
        {
            SelectedVersion = null;
            return;
        }

        var rows = await _apiClient!.ListVersionsAsync(
            SelectedEvidence.Id,
            cancellationToken);
        foreach (var row in rows.OrderByDescending(item => item.VersionNumber))
        {
            Versions.Add(row);
        }

        SelectedVersion = Versions.FirstOrDefault(
            version => version.VersionNumber == SelectedEvidence.CurrentVersionNumber)
            ?? Versions.FirstOrDefault();
    }

    private DocumentEvidenceVersionResponse ResolveSelectedVersion() =>
        SelectedVersion ?? SelectedEvidence!.LatestVersion;

    private void ClearLoadedEvidence()
    {
        Policy = null;
        Evidence.Clear();
        Versions.Clear();
        SelectedEvidence = null;
        SelectedVersion = null;
        LastVerifiedHashSha256 = null;
    }

    private void NotifyCapabilities()
    {
        OnPropertyChanged(nameof(HasRecord));
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanAttach));
        OnPropertyChanged(nameof(CanAddVersion));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(PolicyDisplay));
    }

    private static string ClassificationName(byte classification) =>
        classification switch
        {
            0 => "Public",
            1 => "Internal",
            2 => "Confidential",
            3 => "Sensitive Personal",
            4 => "Restricted",
            _ => $"Unknown ({classification})"
        };

    private static string ContentType(string extension) =>
        extension.ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".txt" => "text/plain",
            ".csv" => "text/csv",
            ".xml" => "application/xml",
            ".json" => "application/json",
            _ => "application/octet-stream"
        };

    private static string ProblemSuffix(string? code) =>
        string.IsNullOrWhiteSpace(code)
            ? string.Empty
            : $", {code}";
}
