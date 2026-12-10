using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using LedgerFlow.Contracts.Documents;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed record VerifiedDocumentEvidenceContent(
    byte[] Content,
    string ContentType,
    string FileName,
    string ContentHashSha256);

public sealed class DocumentEvidencePanelViewModel : LocalizedViewModelBase
{
    private readonly IDocumentEvidenceApiClient? _apiClient;

    private string? _recordType;
    private long? _recordId;
    private string _recordDisplay;
    private DocumentEvidencePolicyResponse? _policy;
    private DocumentEvidenceResponse? _selectedEvidence;
    private DocumentEvidenceVersionResponse? _selectedVersion;
    private string _documentType = "SupportingEvidence";
        private string? _lastVerifiedHashSha256;
    private bool _isBusy;

    public DocumentEvidencePanelViewModel(
        IDocumentEvidenceApiClient? apiClient = null,
        LocalizationService? localizationService = null)
        : base(localizationService, "EvidenceInspectPrompt")
    {
        _apiClient = apiClient;
        _recordDisplay = T("EvidenceNoRecordSelected");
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
            ? T("EvidenceGovernanceNotRegistered")
            : T(
                "EvidenceGovernanceRegistered",
                ClassificationName(Policy.Classification),
                Policy.RetentionUntil.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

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
            ? T("EvidenceNoRecordSelected")
            : recordDisplay;

        if (identityChanged)
        {
            ClearLoadedEvidence();
        }

        SetStatus(
            validId is null
                ? "EvidenceInspectPrompt"
                : _apiClient is null
                    ? "EvidenceNavigationUnavailable"
                    : "EvidenceContextReady");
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

            SetStatus(
                Evidence.Count == 0
                    ? "EvidenceNoneAttached"
                    : "EvidenceItemsLoaded",
                Evidence.Count);
        }
        catch (DocumentEvidenceApiException exception)
        {
            ClearLoadedEvidence();

            if (string.Equals(
                    exception.ProblemCode,
                    "DOCUMENT_GOVERNANCE_POLICY_UNAVAILABLE",
                    StringComparison.Ordinal))
            {
                SetStatus("EvidenceGovernanceUnavailable");
            }
            else if (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                SetStatus("EvidenceLinkedRecordUnavailable");
            }
            else
            {
                SetStatus(
                    "EvidenceRequestRejected",
                    (int)exception.StatusCode,
                    ProblemSuffix(exception.ProblemCode));
            }
        }
        catch (HttpRequestException)
        {
            SetStatus("EvidenceServiceUnavailableTransactionUnchanged");
        }
        catch (OperationCanceledException)
        {
            SetStatus("EvidenceRefreshInterrupted");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EvidenceRefreshFailed");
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
            SetStatus(
                "EvidenceVersionsLoaded",
                Versions.Count,
                SelectedEvidence.LatestVersion.FileName);
        }
        catch (DocumentEvidenceApiException exception)
        {
            SetStatus(
                "EvidenceVersionsRejected",
                (int)exception.StatusCode,
                ProblemSuffix(exception.ProblemCode));
        }
        catch (HttpRequestException)
        {
            SetStatus("EvidenceVersionsServiceUnavailable");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EvidenceVersionLookupFailed");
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
            SetStatus(
                Policy is null && HasRecord
                    ? "EvidenceAttachmentPolicyRequired"
                    : "EvidenceSelectRecordAndType");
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
            SetStatus("EvidenceSelectBeforeVersion");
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
            SetStatus("EvidenceSelectBeforeVerification");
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
                SetStatus("EvidenceIntegrityFailed");
                return null;
            }

            LastVerifiedHashSha256 = actualHash;
            SetStatus("EvidenceIntegrityVerified", target.VersionNumber, actualHash);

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
            SetStatus(
                "EvidenceVerificationRejected",
                (int)exception.StatusCode,
                ProblemSuffix(exception.ProblemCode));
            return null;
        }
        catch (HttpRequestException)
        {
            SetStatus("EvidenceVerificationServiceUnavailable");
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EvidenceVerificationFailed");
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
            SetStatus("EvidenceVerifiedCopySaved", verified.ContentHashSha256);
            return true;
        }
        catch (IOException exception)
        {
            SetStatus("EvidenceVerifiedCopySaveFailed");
            return false;
        }
        catch (UnauthorizedAccessException exception)
        {
            SetStatus("EvidenceVerifiedCopySaveFailed");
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
                SetStatus("EvidenceSelectNonEmptyFile");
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
            SetStatus(
                addVersion
                    ? "EvidenceVersionAdded"
                    : "EvidenceAttached",
                hash);
        }
        catch (DocumentEvidenceApiException exception)
        {
            if (string.Equals(
                    exception.ProblemCode,
                    "DOCUMENT_GOVERNANCE_POLICY_UNAVAILABLE",
                    StringComparison.Ordinal))
            {
                Policy = null;
                SetStatus("EvidenceAttachmentGovernanceUnavailable");
            }
            else if (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                Policy = null;
                SetStatus("EvidenceAttachmentRecordUnavailable");
            }
            else
            {
                SetStatus(
                    "EvidenceUploadRejected",
                    (int)exception.StatusCode,
                    ProblemSuffix(exception.ProblemCode));
            }
        }
        catch (HttpRequestException)
        {
            SetStatus("EvidenceUploadServiceUnavailable");
        }
        catch (IOException exception)
        {
            SetStatus("EvidenceFileReadFailed");
        }
        catch (UnauthorizedAccessException exception)
        {
            SetStatus("EvidenceFileReadFailed");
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

    private string ClassificationName(byte classification) =>
        classification switch
        {
            0 => T("ClassificationPublic"),
            1 => T("ClassificationInternal"),
            2 => T("ClassificationConfidential"),
            3 => T("ClassificationSensitivePersonal"),
            4 => T("ClassificationRestricted"),
            _ => T("ClassificationUnknown", classification)
        };

    protected override void OnCultureChanged()
    {
        if (RecordId is null)
        {
            RecordDisplay = T("EvidenceNoRecordSelected");
        }

        RaiseLocalized(nameof(PolicyDisplay));
    }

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
