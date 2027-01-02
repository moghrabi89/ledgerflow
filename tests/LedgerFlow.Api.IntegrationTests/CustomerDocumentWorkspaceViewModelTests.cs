using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Contracts.Documents;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class CustomerDocumentWorkspaceViewModelTests
{
    private static readonly string VersionOne = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task LoadRejectsInvalidIdentifierBeforeTheApiCall()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingSalesClient();
        var viewModel = new CustomerDocumentWorkspaceViewModel(client, new RecordingEvidenceClient());

        viewModel.DocumentIdText = "abc";
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, client.GetCalls);
        Assert.False(viewModel.HasDocument);
        Assert.Contains("valid customer document ID", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DraftDocumentCannotBeReversedAndEvidenceStaysUnboundUntilPosted()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingSalesClient { Document = Document("Draft", null) };
        var evidence = new RecordingEvidenceClient();
        var viewModel = new CustomerDocumentWorkspaceViewModel(client, evidence);

        viewModel.DocumentIdText = "7";
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.True(viewModel.HasDocument);
        Assert.True(viewModel.CanPost);
        Assert.False(viewModel.CanReverse);
        Assert.Equal(0, evidence.PolicyCalls);
        Assert.Null(viewModel.Evidence.RecordId);

        await viewModel.ReverseAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.ReverseCalls);
        Assert.Contains("posted document", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostingRequiresDateThenReloadsAndBindsEvidenceToTheJournalEntry()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingSalesClient { Document = Document("Draft", null) };
        var evidence = new RecordingEvidenceClient();
        var viewModel = new CustomerDocumentWorkspaceViewModel(client, evidence);
        var cancellationToken = TestContext.Current.CancellationToken;

        viewModel.DocumentIdText = "7";
        await viewModel.LoadAsync(cancellationToken);
        await viewModel.PostAsync(cancellationToken);
        Assert.Equal(0, client.PostCalls);
        Assert.Contains("posting date", viewModel.StatusMessage, StringComparison.Ordinal);

        client.AfterPost = Document("Posted", 91);
        viewModel.ActionPostingDate = new DateTime(2026, 12, 16);
        await viewModel.PostAsync(cancellationToken);

        Assert.Equal(1, client.PostCalls);
        Assert.Equal(VersionOne, client.LastPost!.RowVersion);
        Assert.Equal(new DateOnly(2026, 12, 16), client.LastPost.PostingDate);
        Assert.NotEqual(Guid.Empty, client.LastPost.CommandId);
        Assert.True(viewModel.CanReverse);
        Assert.False(viewModel.CanPost);
        Assert.Equal("JournalEntry", viewModel.Evidence.RecordType);
        Assert.Equal(91, viewModel.Evidence.RecordId);
        Assert.Equal(1, evidence.PolicyCalls);
        Assert.Equal("JournalEntry", evidence.LastRecord!.Value.Type);
        Assert.Equal(91L, evidence.LastRecord.Value.Id);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task ReversalRequiresReasonAndServerRejectionIsReportedWithItsCode()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingSalesClient { Document = Document("Posted", 91) };
        var viewModel = new CustomerDocumentWorkspaceViewModel(client, new RecordingEvidenceClient());
        var cancellationToken = TestContext.Current.CancellationToken;

        viewModel.DocumentIdText = "7";
        await viewModel.LoadAsync(cancellationToken);
        viewModel.ActionPostingDate = new DateTime(2026, 12, 17);
        await viewModel.ReverseAsync(cancellationToken);
        Assert.Equal(0, client.ReverseCalls);
        Assert.Contains("reason are required", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.ReversalReason = "  Duplicate invoice  ";
        client.ReverseFailure = new SalesApiException(
            HttpStatusCode.Conflict,
            "{\"code\":\"PERIOD_LOCKED\"}");
        await viewModel.ReverseAsync(cancellationToken);

        Assert.Equal(1, client.ReverseCalls);
        Assert.Equal("Duplicate invoice", client.LastReverse!.Reason);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("PERIOD_LOCKED", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task MissingDocumentClearsStateAndReportsNotFound()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingSalesClient { Document = Document("Posted", 91) };
        var viewModel = new CustomerDocumentWorkspaceViewModel(client, new RecordingEvidenceClient());
        var cancellationToken = TestContext.Current.CancellationToken;

        viewModel.DocumentIdText = "7";
        await viewModel.LoadAsync(cancellationToken);
        Assert.True(viewModel.HasDocument);

        client.Document = null;
        await viewModel.LoadAsync(cancellationToken);

        Assert.False(viewModel.HasDocument);
        Assert.Null(viewModel.Evidence.RecordId);
        Assert.Contains("was not found", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshDocumentsPopulatesListAndSelectingRowLoadsDocument()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var doc1 = Document("Draft", null);
        var doc2 = doc1 with { Id = 8, DocumentNumber = "SINV-101", Status = "Posted", JournalEntryId = 92 };
        var client = new RecordingSalesClient
        {
            ListedDocuments = [doc1, doc2],
            Document = doc2
        };
        var viewModel = new CustomerDocumentWorkspaceViewModel(client, new RecordingEvidenceClient());

        await viewModel.RefreshDocumentsCommand.ExecuteAsync(null);

        Assert.Equal(1, client.ListCalls);
        Assert.Equal(2, viewModel.Documents.Count);
        Assert.False(viewModel.IsBusy);

        viewModel.SelectedDocument = doc2;
        Assert.Equal("8", viewModel.DocumentIdText);
        await viewModel.LoadSelectedDocumentAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.GetCalls);
        Assert.NotNull(viewModel.Document);
        Assert.Equal(8, viewModel.Document!.Id);
    }

    [Fact]
    public async Task CreateDraftValidatesInputsAndCreatesDraftDocument()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var created = Document("Draft", null) with { Id = 15, DocumentNumber = "SINV-200", GrossAmount = 250.000m };
        var client = new RecordingSalesClient { CreatedDocument = created };
        var viewModel = new CustomerDocumentWorkspaceViewModel(client, new RecordingEvidenceClient());

        // Missing required fields blocks API call
        await viewModel.CreateDraftCommand.ExecuteAsync(null);
        Assert.Equal(0, client.CreateCalls);

        viewModel.NewCustomerPartyIdText = "3";
        viewModel.NewDocumentNumber = " SINV-200 ";
        viewModel.NewDocumentDateText = "2026-12-10";
        viewModel.NewPostingDateText = "2026-12-11";
        viewModel.NewDescription = " Consulting services ";
        viewModel.NewSettlementAccountIdText = "11";
        viewModel.NewRevenueAccountIdText = "4001";
        viewModel.NewQuantityText = "2";
        viewModel.NewUnitPriceText = "125";
        viewModel.NewTaxCodeIdText = "5";

        await viewModel.CreateDraftCommand.ExecuteAsync(null);

        Assert.Equal(1, client.CreateCalls);
        Assert.NotNull(client.LastCreate);
        Assert.Equal(3, client.LastCreate!.CustomerPartyId);
        Assert.Equal("Invoice", client.LastCreate.Kind);
        Assert.Equal("Credit", client.LastCreate.Settlement);
        Assert.Equal("SINV-200", client.LastCreate.DocumentNumber);
        Assert.Equal(new DateOnly(2026, 12, 10), client.LastCreate.DocumentDate);
        Assert.Equal(11, client.LastCreate.SettlementAccountId);
        Assert.Equal("Exclusive", client.LastCreate.PricingBasis);
        Assert.Single(client.LastCreate.Lines);
        Assert.Equal(4001, client.LastCreate.Lines[0].RevenueAccountId);
        Assert.Equal(5, client.LastCreate.Lines[0].TaxCodeId);
        Assert.Equal(250.000m, client.LastCreate.Lines[0].Amount);
        Assert.Null(client.LastCreate.Lines[0].Quantity);
        Assert.Null(client.LastCreate.Lines[0].UnitPrice);
        Assert.Equal("Consulting services", client.LastCreate.Lines[0].Description);
        Assert.Equal(15, viewModel.Document!.Id);
        Assert.Equal("15", viewModel.DocumentIdText);
        Assert.Equal(new DateTime(2026, 12, 11), viewModel.ActionPostingDate);
        Assert.Single(viewModel.Documents);
        Assert.Equal(string.Empty, viewModel.NewDocumentNumber);
        Assert.False(viewModel.IsBusy);
    }

    private static CustomerDocumentResponse Document(string status, long? journalEntryId) =>
        new(
            7,
            3,
            "Invoice",
            "Credit",
            "SINV-100",
            "SINV100",
            "fingerprint",
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 31),
            null,
            null,
            11,
            "JOD",
            116.000m,
            status,
            journalEntryId,
            null,
            VersionOne);

    private sealed class RecordingSalesClient : ISalesApiClient
    {
        public IReadOnlyList<CustomerDocumentResponse> ListedDocuments { get; set; } = [];

        public CustomerDocumentResponse? CreatedDocument { get; set; }

        public CustomerDocumentResponse? Document { get; set; }

        public CustomerDocumentResponse? AfterPost { get; set; }

        public Exception? ReverseFailure { get; set; }

        public int ListCalls { get; private set; }

        public int CreateCalls { get; private set; }

        public int GetCalls { get; private set; }

        public int PostCalls { get; private set; }

        public int ReverseCalls { get; private set; }

        public CreateCustomerDocumentRequest? LastCreate { get; private set; }

        public PostCustomerDocumentRequest? LastPost { get; private set; }

        public ReverseCustomerDocumentRequest? LastReverse { get; private set; }

        public Task<IReadOnlyList<CustomerDocumentResponse>> ListDocumentsAsync(
            long? customerPartyId = null,
            string? status = null,
            int take = 100,
            CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return Task.FromResult(ListedDocuments);
        }

        public Task<CustomerDocumentResponse> CreateDraftAsync(
            CreateCustomerDocumentRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateCalls++;
            LastCreate = request;
            return Task.FromResult(CreatedDocument ?? Document("Draft", null));
        }

        public Task<CustomerDocumentResponse?> GetCustomerDocumentAsync(
            long customerDocumentId,
            CancellationToken cancellationToken)
        {
            GetCalls++;
            return Task.FromResult(Document);
        }

        public Task<TaxDocumentPostResponse> PostCustomerDocumentAsync(
            long customerDocumentId,
            PostCustomerDocumentRequest request,
            CancellationToken cancellationToken)
        {
            PostCalls++;
            LastPost = request;
            Document = AfterPost ?? Document;
            return Task.FromResult(new TaxDocumentPostResponse(
                91,
                "TX-91",
                request.PostingDate,
                116.000m,
                116.000m,
                100.000m,
                16.000m,
                116.000m,
                1,
                1,
                new DateTime(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc)));
        }

        public Task<TaxDocumentReversalResponse> ReverseCustomerDocumentAsync(
            long customerDocumentId,
            ReverseCustomerDocumentRequest request,
            CancellationToken cancellationToken)
        {
            ReverseCalls++;
            LastReverse = request;
            if (ReverseFailure is not null)
            {
                throw ReverseFailure;
            }

            throw new InvalidOperationException("Reversal success is not part of this fake.");
        }

        public Task<ReceivablesAgingResponse> GetReceivablesAgingAsync(
            DateOnly asOfDate,
            long? customerPartyId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingEvidenceClient : IDocumentEvidenceApiClient
    {
        public int PolicyCalls { get; private set; }

        public (string Type, long Id)? LastRecord { get; private set; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<DocumentEvidencePolicyResponse> GetPolicyAsync(
            string recordType,
            long recordId,
            CancellationToken cancellationToken)
        {
            PolicyCalls++;
            LastRecord = (recordType, recordId);
            throw new DocumentEvidenceApiException(
                HttpStatusCode.NotFound,
                null,
                null,
                "{}");
        }

        public Task<IReadOnlyList<DocumentEvidenceResponse>> ListAsync(
            string recordType,
            long recordId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<DocumentEvidenceVersionResponse>> ListVersionsAsync(
            long documentEvidenceId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DocumentEvidenceResponse> UploadAsync(
            DocumentEvidenceUploadRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DocumentEvidenceResponse> AddVersionAsync(
            DocumentEvidenceVersionUploadRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DocumentEvidenceDownloadedContent> DownloadAsync(
            long documentEvidenceId,
            int? versionNumber,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
