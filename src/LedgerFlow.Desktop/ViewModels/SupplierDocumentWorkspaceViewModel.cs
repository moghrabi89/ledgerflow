using System.Globalization;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class SupplierDocumentWorkspaceViewModel : LocalizedViewModelBase
{
    private const string DraftStatus = "Draft";
    private const string PostedStatus = "Posted";
    private const string ReversedStatus = "Reversed";

    private readonly IPurchasingApiClient _client;
    private string _documentIdText = string.Empty;
    private SupplierDocumentResponse? _document;
    private DateTime? _actionPostingDate;
    private string _reversalReason = string.Empty;
    private bool _isBusy;

    public SupplierDocumentWorkspaceViewModel(
        IPurchasingApiClient client,
        IDocumentEvidenceApiClient? documentEvidenceApiClient = null,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        Evidence = new DocumentEvidencePanelViewModel(documentEvidenceApiClient, Localization);
    }

    public DocumentEvidencePanelViewModel Evidence { get; }

    public string DocumentIdText
    {
        get => _documentIdText;
        set => SetProperty(ref _documentIdText, value);
    }

    public SupplierDocumentResponse? Document
    {
        get => _document;
        private set
        {
            if (SetProperty(ref _document, value))
            {
                OnPropertyChanged(nameof(HasDocument));
                OnPropertyChanged(nameof(CanPost));
                OnPropertyChanged(nameof(CanReverse));
                OnPropertyChanged(nameof(DocumentStatusDisplay));
                OnPropertyChanged(nameof(DocumentKindDisplay));
            }
        }
    }

    public bool HasDocument => Document is not null;

    public bool CanPost => Document?.Status == DraftStatus;

    public bool CanReverse => Document?.Status == PostedStatus;

    public string DocumentStatusDisplay =>
        Document is null ? string.Empty : T("SupplierDocumentStatus" + Document.Status);

    public string DocumentKindDisplay =>
        Document is null ? string.Empty : T("SupplierDocumentKind" + Document.Kind);

    public DateTime? ActionPostingDate
    {
        get => _actionPostingDate;
        set => SetProperty(ref _actionPostingDate, value);
    }

    public string ReversalReason
    {
        get => _reversalReason;
        set => SetProperty(ref _reversalReason, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!long.TryParse(
                DocumentIdText.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var documentId) ||
            documentId <= 0)
        {
            SetStatus("SupplierDocumentIdRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var loaded = await _client.GetSupplierDocumentAsync(documentId, cancellationToken);
            if (loaded is null)
            {
                Document = null;
                Evidence.BindRecord("JournalEntry", null, T("SupplierDocumentEvidenceRecordLabel"));
                SetStatus("SupplierDocumentNotFound", documentId);
                return;
            }

            await ApplyAsync(loaded, cancellationToken);
            SetStatus("SupplierDocumentLoaded", loaded.SupplierInvoiceNumber, DocumentStatusDisplay);
        });
    }

    public async Task PostAsync(CancellationToken cancellationToken = default)
    {
        if (Document is null || !CanPost)
        {
            SetStatus("SupplierDocumentPostNotAllowed");
            return;
        }

        if (ActionPostingDate is null)
        {
            SetStatus("SupplierDocumentPostingDateRequired");
            return;
        }

        var current = Document;
        await ExecuteAsync(async () =>
        {
            var posted = await _client.PostSupplierDocumentAsync(
                current.Id,
                new PostSupplierDocumentRequest(
                    Guid.NewGuid(),
                    DateOnly.FromDateTime(ActionPostingDate.Value),
                    current.RowVersion),
                cancellationToken);
            await ReloadAfterActionAsync(current.Id, cancellationToken);
            SetStatus("SupplierDocumentPosted", posted.JournalNo);
        });
    }

    public async Task ReverseAsync(CancellationToken cancellationToken = default)
    {
        if (Document is null || !CanReverse)
        {
            SetStatus("SupplierDocumentReverseNotAllowed");
            return;
        }

        if (ActionPostingDate is null || string.IsNullOrWhiteSpace(ReversalReason))
        {
            SetStatus("SupplierDocumentReversalFieldsRequired");
            return;
        }

        var current = Document;
        await ExecuteAsync(async () =>
        {
            var reversal = await _client.ReverseSupplierDocumentAsync(
                current.Id,
                new ReverseSupplierDocumentRequest(
                    Guid.NewGuid(),
                    DateOnly.FromDateTime(ActionPostingDate.Value),
                    ReversalReason.Trim(),
                    current.RowVersion),
                cancellationToken);
            ReversalReason = string.Empty;
            await ReloadAfterActionAsync(current.Id, cancellationToken);
            SetStatus(
                "SupplierDocumentReversed",
                reversal.OriginalJournalNo,
                reversal.ReversalJournalNo);
        });
    }

    private async Task ReloadAfterActionAsync(
        long documentId,
        CancellationToken cancellationToken)
    {
        var reloaded = await _client.GetSupplierDocumentAsync(documentId, cancellationToken);
        if (reloaded is not null)
        {
            await ApplyAsync(reloaded, cancellationToken);
        }
    }

    private async Task ApplyAsync(
        SupplierDocumentResponse loaded,
        CancellationToken cancellationToken)
    {
        Document = loaded;
        var evidenceEligible =
            loaded.JournalEntryId is > 0 &&
            (loaded.Status == PostedStatus || loaded.Status == ReversedStatus);
        Evidence.BindRecord(
            "JournalEntry",
            evidenceEligible ? loaded.JournalEntryId : null,
            T("SupplierDocumentEvidenceRecordDisplay", loaded.SupplierInvoiceNumber));
        if (evidenceEligible)
        {
            await Evidence.RefreshAsync(cancellationToken);
        }
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (PurchasingApiException exception)
        {
            SetStatus(
                "PurchasingServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("PurchasingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
