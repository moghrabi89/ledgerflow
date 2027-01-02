using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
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
    private SupplierDocumentResponse? _selectedDocument;
    private DateTime? _actionPostingDate;
    private string _reversalReason = string.Empty;
    private string _newSupplierPartyIdText = string.Empty;
    private string _newSupplierInvoiceNumber = string.Empty;
    private string _newInvoiceDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newPostingDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newDescription = string.Empty;
    private string _newSettlementAccountIdText = string.Empty;
    private string _newExpenseAccountIdText = string.Empty;
    private string _newQuantityText = "1";
    private string _newUnitPriceText = string.Empty;
    private string _newTaxCodeIdText = string.Empty;
    private bool _isBusy;

    public SupplierDocumentWorkspaceViewModel(
        IPurchasingApiClient client,
        IDocumentEvidenceApiClient? documentEvidenceApiClient = null,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        Evidence = new DocumentEvidencePanelViewModel(documentEvidenceApiClient, Localization);
        RefreshDocumentsCommand = new AsyncRelayCommand(RefreshDocumentsAsync, () => !IsBusy);
        CreateDraftCommand = new AsyncRelayCommand(CreateDraftAsync, () => !IsBusy);
    }

    public DocumentEvidencePanelViewModel Evidence { get; }

    public ObservableCollection<SupplierDocumentResponse> Documents { get; } = [];

    public IAsyncRelayCommand RefreshDocumentsCommand { get; }

    public IAsyncRelayCommand CreateDraftCommand { get; }

    public SupplierDocumentResponse? SelectedDocument
    {
        get => _selectedDocument;
        set
        {
            if (SetProperty(ref _selectedDocument, value) && value is not null)
            {
                DocumentIdText = value.Id.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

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

    public string NewSupplierPartyIdText
    {
        get => _newSupplierPartyIdText;
        set => SetProperty(ref _newSupplierPartyIdText, value);
    }

    public string NewSupplierInvoiceNumber
    {
        get => _newSupplierInvoiceNumber;
        set => SetProperty(ref _newSupplierInvoiceNumber, value);
    }

    public string NewInvoiceDateText
    {
        get => _newInvoiceDateText;
        set => SetProperty(ref _newInvoiceDateText, value);
    }

    public string NewPostingDateText
    {
        get => _newPostingDateText;
        set => SetProperty(ref _newPostingDateText, value);
    }

    public string NewDescription
    {
        get => _newDescription;
        set => SetProperty(ref _newDescription, value);
    }

    public string NewSettlementAccountIdText
    {
        get => _newSettlementAccountIdText;
        set => SetProperty(ref _newSettlementAccountIdText, value);
    }

    public string NewExpenseAccountIdText
    {
        get => _newExpenseAccountIdText;
        set => SetProperty(ref _newExpenseAccountIdText, value);
    }

    public string NewQuantityText
    {
        get => _newQuantityText;
        set => SetProperty(ref _newQuantityText, value);
    }

    public string NewUnitPriceText
    {
        get => _newUnitPriceText;
        set => SetProperty(ref _newUnitPriceText, value);
    }

    public string NewTaxCodeIdText
    {
        get => _newTaxCodeIdText;
        set => SetProperty(ref _newTaxCodeIdText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshDocumentsCommand.NotifyCanExecuteChanged();
                CreateDraftCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public async Task RefreshDocumentsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var items = await _client.ListDocumentsAsync(null, null, 100, cancellationToken);
            Documents.Clear();
            foreach (var item in items)
            {
                Documents.Add(item);
            }

            SetStatus("SuppDocUxListLoaded", Documents.Count);
        });
    }

    public async Task LoadSelectedDocumentAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedDocument is null)
        {
            return;
        }

        DocumentIdText = SelectedDocument.Id.ToString(CultureInfo.InvariantCulture);
        await LoadAsync(cancellationToken);
    }

    public async Task CreateDraftAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParsePositiveId(NewSupplierPartyIdText, out var supplierPartyId) ||
            string.IsNullOrWhiteSpace(NewSupplierInvoiceNumber) ||
            !TryParseDate(NewInvoiceDateText, out var invoiceDate) ||
            !TryParsePositiveId(NewExpenseAccountIdText, out var expenseAccountId) ||
            !TryParsePositiveId(NewTaxCodeIdText, out var taxCodeId) ||
            !TryParsePositiveDecimal(NewQuantityText, out var quantity) ||
            !TryParsePositiveDecimal(NewUnitPriceText, out var unitPrice))
        {
            SetStatus("SuppDocUxDraftValidationFailed");
            return;
        }

        long settlementAccountId;
        if (string.IsNullOrWhiteSpace(NewSettlementAccountIdText))
        {
            settlementAccountId = expenseAccountId;
        }
        else if (!TryParsePositiveId(NewSettlementAccountIdText, out settlementAccountId))
        {
            SetStatus("SuppDocUxDraftValidationFailed");
            return;
        }

        var lineAmount = decimal.Round(quantity * unitPrice, 3, MidpointRounding.AwayFromZero);
        if (lineAmount <= 0m)
        {
            SetStatus("SuppDocUxDraftValidationFailed");
            return;
        }

        var request = new CreateSupplierDocumentRequest(
            supplierPartyId,
            "Invoice",
            "Credit",
            NewSupplierInvoiceNumber.Trim(),
            invoiceDate,
            null,
            null,
            settlementAccountId,
            "Exclusive",
            [
                new SupplierDocumentLineRequest(
                    1,
                    null,
                    expenseAccountId,
                    taxCodeId,
                    null,
                    null,
                    lineAmount,
                    string.IsNullOrWhiteSpace(NewDescription) ? null : NewDescription.Trim())
            ]);

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateDraftAsync(request, cancellationToken);
            DocumentIdText = created.Id.ToString(CultureInfo.InvariantCulture);
            if (TryParseDate(NewPostingDateText, out var postingDate))
            {
                ActionPostingDate = postingDate.ToDateTime(TimeOnly.MinValue);
            }

            await ApplyAsync(created, cancellationToken);
            UpsertDocumentRow(created);
            NewSupplierInvoiceNumber = string.Empty;
            NewDescription = string.Empty;
            SetStatus("SuppDocUxDraftCreated", created.SupplierInvoiceNumber, created.Id);
        });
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

    private void UpsertDocumentRow(SupplierDocumentResponse item)
    {
        for (var i = 0; i < Documents.Count; i++)
        {
            if (Documents[i].Id == item.Id)
            {
                Documents[i] = item;
                return;
            }
        }

        Documents.Insert(0, item);
    }

    private static bool TryParsePositiveId(string? text, out long id) =>
        long.TryParse(
            text?.Trim(),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out id) &&
        id > 0;

    private bool TryParseDate(string? text, out DateOnly date)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            date = default;
            return false;
        }

        return DateOnly.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ||
               Localization.TryParseDate(trimmed, out date);
    }

    private bool TryParsePositiveDecimal(string? text, out decimal value)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            value = 0m;
            return false;
        }

        var parsed = decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out value) ||
                     Localization.TryParseNumber(trimmed, out value);
        return parsed && value > 0m;
    }
}
