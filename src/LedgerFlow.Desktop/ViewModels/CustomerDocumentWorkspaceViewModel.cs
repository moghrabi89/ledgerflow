using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class CustomerDocumentWorkspaceViewModel : LocalizedViewModelBase
{
    private const string DraftStatus = "Draft";
    private const string PostedStatus = "Posted";
    private const string ReversedStatus = "Reversed";

    private readonly ISalesApiClient _client;
    private string _documentIdText = string.Empty;
    private CustomerDocumentResponse? _document;
    private CustomerDocumentResponse? _selectedDocument;
    private DateTime? _actionPostingDate;
    private string _reversalReason = string.Empty;
    private string _newCustomerPartyIdText = string.Empty;
    private string _newDocumentNumber = string.Empty;
    private string _newDocumentDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newPostingDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newDescription = string.Empty;
    private string _newSettlementAccountIdText = string.Empty;
    private string _newRevenueAccountIdText = string.Empty;
    private string _newQuantityText = "1";
    private string _newUnitPriceText = string.Empty;
    private string _newTaxCodeIdText = string.Empty;
    private bool _isBusy;

    public CustomerDocumentWorkspaceViewModel(
        ISalesApiClient client,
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

    public ObservableCollection<CustomerDocumentResponse> Documents { get; } = [];

    public IAsyncRelayCommand RefreshDocumentsCommand { get; }

    public IAsyncRelayCommand CreateDraftCommand { get; }

    public CustomerDocumentResponse? SelectedDocument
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

    public CustomerDocumentResponse? Document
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
        Document is null ? string.Empty : T("CustomerDocumentStatus" + Document.Status);

    public string DocumentKindDisplay =>
        Document is null ? string.Empty : T("CustomerDocumentKind" + Document.Kind);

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

    public string NewCustomerPartyIdText
    {
        get => _newCustomerPartyIdText;
        set => SetProperty(ref _newCustomerPartyIdText, value);
    }

    public string NewDocumentNumber
    {
        get => _newDocumentNumber;
        set => SetProperty(ref _newDocumentNumber, value);
    }

    public string NewDocumentDateText
    {
        get => _newDocumentDateText;
        set => SetProperty(ref _newDocumentDateText, value);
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

    public string NewRevenueAccountIdText
    {
        get => _newRevenueAccountIdText;
        set => SetProperty(ref _newRevenueAccountIdText, value);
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

            SetStatus("CustDocUxListLoaded", Documents.Count);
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
        if (!TryParsePositiveId(NewCustomerPartyIdText, out var customerPartyId) ||
            string.IsNullOrWhiteSpace(NewDocumentNumber) ||
            !TryParseDate(NewDocumentDateText, out var documentDate) ||
            !TryParsePositiveId(NewRevenueAccountIdText, out var revenueAccountId) ||
            !TryParsePositiveId(NewTaxCodeIdText, out var taxCodeId) ||
            !TryParsePositiveDecimal(NewQuantityText, out var quantity) ||
            !TryParsePositiveDecimal(NewUnitPriceText, out var unitPrice))
        {
            SetStatus("CustDocUxDraftValidationFailed");
            return;
        }

        long settlementAccountId;
        if (string.IsNullOrWhiteSpace(NewSettlementAccountIdText))
        {
            settlementAccountId = revenueAccountId;
        }
        else if (!TryParsePositiveId(NewSettlementAccountIdText, out settlementAccountId))
        {
            SetStatus("CustDocUxDraftValidationFailed");
            return;
        }

        var lineAmount = decimal.Round(quantity * unitPrice, 3, MidpointRounding.AwayFromZero);
        if (lineAmount <= 0m)
        {
            SetStatus("CustDocUxDraftValidationFailed");
            return;
        }

        var request = new CreateCustomerDocumentRequest(
            customerPartyId,
            "Invoice",
            "Credit",
            NewDocumentNumber.Trim(),
            documentDate,
            null,
            null,
            settlementAccountId,
            "Exclusive",
            [
                new CustomerDocumentLineRequest(
                    1,
                    null,
                    revenueAccountId,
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
            NewDocumentNumber = string.Empty;
            NewDescription = string.Empty;
            SetStatus("CustDocUxDraftCreated", created.DocumentNumber, created.Id);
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
            SetStatus("CustomerDocumentIdRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var loaded = await _client.GetCustomerDocumentAsync(documentId, cancellationToken);
            if (loaded is null)
            {
                Document = null;
                Evidence.BindRecord("JournalEntry", null, T("CustomerDocumentEvidenceRecordLabel"));
                SetStatus("CustomerDocumentNotFound", documentId);
                return;
            }

            await ApplyAsync(loaded, cancellationToken);
            SetStatus("CustomerDocumentLoaded", loaded.DocumentNumber, DocumentStatusDisplay);
        });
    }

    public async Task PostAsync(CancellationToken cancellationToken = default)
    {
        if (Document is null || !CanPost)
        {
            SetStatus("CustomerDocumentPostNotAllowed");
            return;
        }

        if (ActionPostingDate is null)
        {
            SetStatus("CustomerDocumentPostingDateRequired");
            return;
        }

        var current = Document;
        await ExecuteAsync(async () =>
        {
            var posted = await _client.PostCustomerDocumentAsync(
                current.Id,
                new PostCustomerDocumentRequest(
                    Guid.NewGuid(),
                    DateOnly.FromDateTime(ActionPostingDate.Value),
                    current.RowVersion),
                cancellationToken);
            await ReloadAfterActionAsync(current.Id, cancellationToken);
            SetStatus("CustomerDocumentPosted", posted.JournalNo);
        });
    }

    public async Task ReverseAsync(CancellationToken cancellationToken = default)
    {
        if (Document is null || !CanReverse)
        {
            SetStatus("CustomerDocumentReverseNotAllowed");
            return;
        }

        if (ActionPostingDate is null || string.IsNullOrWhiteSpace(ReversalReason))
        {
            SetStatus("CustomerDocumentReversalFieldsRequired");
            return;
        }

        var current = Document;
        await ExecuteAsync(async () =>
        {
            var reversal = await _client.ReverseCustomerDocumentAsync(
                current.Id,
                new ReverseCustomerDocumentRequest(
                    Guid.NewGuid(),
                    DateOnly.FromDateTime(ActionPostingDate.Value),
                    ReversalReason.Trim(),
                    current.RowVersion),
                cancellationToken);
            ReversalReason = string.Empty;
            await ReloadAfterActionAsync(current.Id, cancellationToken);
            SetStatus(
                "CustomerDocumentReversed",
                reversal.OriginalJournalNo,
                reversal.ReversalJournalNo);
        });
    }

    private async Task ReloadAfterActionAsync(
        long documentId,
        CancellationToken cancellationToken)
    {
        var reloaded = await _client.GetCustomerDocumentAsync(documentId, cancellationToken);
        if (reloaded is not null)
        {
            await ApplyAsync(reloaded, cancellationToken);
        }
    }

    private async Task ApplyAsync(
        CustomerDocumentResponse loaded,
        CancellationToken cancellationToken)
    {
        Document = loaded;
        var evidenceEligible =
            loaded.JournalEntryId is > 0 &&
            (loaded.Status == PostedStatus || loaded.Status == ReversedStatus);
        Evidence.BindRecord(
            "JournalEntry",
            evidenceEligible ? loaded.JournalEntryId : null,
            T("CustomerDocumentEvidenceRecordDisplay", loaded.DocumentNumber));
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
        catch (SalesApiException exception)
        {
            SetStatus(
                "SalesServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("SalesOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void UpsertDocumentRow(CustomerDocumentResponse item)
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
