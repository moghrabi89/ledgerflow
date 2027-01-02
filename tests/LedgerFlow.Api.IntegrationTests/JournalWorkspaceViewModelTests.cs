using System.Net;
using System.Net.Http;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class JournalWorkspaceViewModelTests
{
    [Fact]
    public async Task EditorUsesEligibleLookupsAndMaintainsMutuallyExclusiveSides()
    {
        var viewModel = CreateViewModel(out var accounts, out _, out _);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.All(viewModel.EligibleAccounts, account =>
            Assert.DoesNotContain("Parent", account.DisplayName, StringComparison.Ordinal));
        Assert.True(accounts.PostingOnlyObserved);
        Assert.True(accounts.ActiveOnlyObserved);

        var first = viewModel.Lines[0];
        first.AccountId = 110;
        first.Debit = 125.375m;
        first.Credit = 10.000m;

        Assert.Equal(0m, first.Debit);
        Assert.Equal(10.000m, first.Credit);

        var second = viewModel.Lines[1];
        second.AccountId = 510;
        second.Debit = 10.000m;

        Assert.Equal(10.000m, viewModel.TotalDebit);
        Assert.Equal(10.000m, viewModel.TotalCredit);
        Assert.True(viewModel.IsBalanced);
    }

    [Fact]
    public async Task SuccessfulPostBecomesReadOnlyOnlyAfterServerPostedStateIsReloaded()
    {
        var viewModel = CreateViewModel(out _, out _, out var journals);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareBalancedDraft(viewModel);

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(viewModel.JournalId);
        Assert.Equal("Draft", viewModel.Status);
        Assert.Null(viewModel.JournalNo);
        Assert.True(viewModel.CanPost);

        await viewModel.PostAsync(TestContext.Current.CancellationToken);

        Assert.True(journals.PostCalled);
        Assert.True(journals.GetAfterPostCalled);
        Assert.Equal("Posted", viewModel.Status);
        Assert.Equal("JV-2026-000001", viewModel.JournalNo);
        Assert.True(viewModel.IsPosted);
        Assert.False(viewModel.IsEditable);
        Assert.False(viewModel.CanSave);
        Assert.Null(viewModel.PendingCommandId);
    }

    [Fact]
    public async Task ConcurrencyConflictPreservesLocalChangesAndRequiresExplicitReload()
    {
        var viewModel = CreateViewModel(out _, out _, out var journals);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareBalancedDraft(viewModel);
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        viewModel.Description = "My local change";
        journals.ThrowConcurrencyOnReplace = true;

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.True(viewModel.HasConcurrencyConflict);
        Assert.Equal("My local change", viewModel.Description);
        Assert.Contains(
            "changed in another session",
            viewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);

        viewModel.ReviewMyChanges();
        Assert.Contains(
            "no silent merge",
            viewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NetworkInterruptionDuringPostLeavesOutcomeUnknownAndRetainsCommandId()
    {
        var viewModel = CreateViewModel(out _, out _, out var journals);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareBalancedDraft(viewModel);
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        journals.ThrowNetworkOnPost = true;

        await viewModel.PostAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(viewModel.PendingCommandId);
        Assert.Contains(
            "status unknown",
            viewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "Command ID",
            viewModel.StatusMessage,
            StringComparison.Ordinal);
        Assert.Equal("Draft", viewModel.Status);
    }

    [Fact]
    public async Task PostedInquiryLoadsTrueReadOnlyState()
    {
        var viewModel = CreateViewModel(out _, out _, out var journals);
        journals.SeedPostedJournal();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.LoadAsync(1001, TestContext.Current.CancellationToken);

        Assert.True(viewModel.IsPosted);
        Assert.False(viewModel.IsEditable);
        Assert.Equal("JV-2026-000001", viewModel.OfficialNumberDisplay);
        Assert.Equal(100.000m, viewModel.TotalDebit);
        Assert.Equal(100.000m, viewModel.TotalCredit);
    }

    [Fact]
    public async Task SavedJournalBindsSupportingEvidenceToExactJournalIdentity()
    {
        var evidence = new DocumentEvidencePanelViewModelTests.RecordingDocumentEvidenceApiClient();
        var viewModel = CreateViewModel(out _, out _, out _, evidence);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareBalancedDraft(viewModel);

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal("JournalEntry", viewModel.Evidence.RecordType);
        Assert.Equal(1001, viewModel.Evidence.RecordId);
        Assert.Equal(("JournalEntry", 1001L), evidence.LastPolicyIdentity);
        Assert.Equal(("JournalEntry", 1001L), evidence.LastListIdentity);
    }

    [Fact]
    public async Task PostedJournalCanBeReversedFromViewModel()
    {
        var viewModel = CreateViewModel(out _, out _, out var journals);
        journals.SeedPostedJournal();

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        await viewModel.LoadAsync(1001, TestContext.Current.CancellationToken);

        Assert.True(viewModel.IsPosted);
        Assert.True(viewModel.CanReverse);
        Assert.True(viewModel.ReverseCommand.CanExecute(null));

        viewModel.ReversalDateText = "2026-12-07";
        viewModel.ReversalReason = "Manual journal correction";

        await viewModel.ReverseCommand.ExecuteAsync(null);

        Assert.True(journals.ReverseCalled);
        Assert.NotNull(journals.LastReverseRequest);
        Assert.Equal(new DateOnly(2026, 12, 7), journals.LastReverseRequest.PostingDate);
        Assert.Equal("Manual journal correction", journals.LastReverseRequest.Reason);
        Assert.Equal("JV-2026-000002", viewModel.ReversalJournalNo);
        Assert.Null(viewModel.PendingCommandId);
        Assert.False(viewModel.IsBusy);
    }

    private static JournalWorkspaceViewModel CreateViewModel(
        out RecordingAccountsApiClient accounts,
        out RecordingPartiesApiClient parties,
        out RecordingJournalsApiClient journals,
        IDocumentEvidenceApiClient? evidenceApiClient = null)
    {
        accounts = new RecordingAccountsApiClient();
        parties = new RecordingPartiesApiClient();
        journals = new RecordingJournalsApiClient();

        return new JournalWorkspaceViewModel(
            journals,
            accounts,
            parties,
            null,
            evidenceApiClient);
    }

    private static void PrepareBalancedDraft(JournalWorkspaceViewModel viewModel)
    {
        viewModel.Description = "Accrual adjustment";

        var debit = viewModel.Lines[0];
        debit.AccountId = 510;
        debit.Debit = 100.000m;
        debit.Description = "Expense";

        var credit = viewModel.Lines[1];
        credit.AccountId = 110;
        credit.Credit = 100.000m;
        credit.Description = "Cash offset";
    }

    private sealed class RecordingAccountsApiClient : IAccountsApiClient
    {
        private readonly AccountResponse[] _accounts =
        [
            Account(100, "1000", "Parent", false, true),
            Account(110, "1110", "Cash", true, true),
            Account(510, "5100", "Office Expense", true, true),
            Account(999, "9999", "Inactive", true, false)
        ];

        public bool PostingOnlyObserved { get; private set; }

        public bool ActiveOnlyObserved { get; private set; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<PagedAccountResponse> SearchAsync(
            string? search,
            bool postingOnly,
            bool activeOnly,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (postingOnly)
            {
                PostingOnlyObserved = true;
            }

            if (activeOnly)
            {
                ActiveOnlyObserved = true;
            }

            IEnumerable<AccountResponse> query = _accounts;
            if (postingOnly)
            {
                query = query.Where(account => account.IsPostingAccount);
            }

            if (activeOnly)
            {
                query = query.Where(account => account.IsActive);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(account =>
                    account.Code.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    account.NameEn.Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            var items = query.ToArray();
            return Task.FromResult(new PagedAccountResponse(items, page, pageSize, items.Length));
        }

        public Task<IReadOnlyList<AccountTreeNodeResponse>> GetTreeAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AccountTreeNodeResponse>>([]);

        public Task<AccountResponse> CreateAsync(
            CreateAccountRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountResponse> UpdateAsync(
            long accountId,
            UpdateAccountRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountResponse> DeactivateAsync(
            long accountId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountResponse> ReactivateAsync(
            long accountId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private static AccountResponse Account(
            long id,
            string code,
            string name,
            bool isPosting,
            bool isActive) =>
            new(
                id,
                code,
                name,
                null,
                null,
                "Asset",
                "Debit",
                isPosting,
                isActive,
                false,
                "None",
                false,
                false,
                false,
                "None",
                RowVersion(id));
    }

    private sealed class RecordingPartiesApiClient : IPartiesApiClient
    {
        public void SetAccessToken(string accessToken)
        {
        }

        public Task<PagedPartyResponse> SearchAsync(
            string? partyType,
            string? search,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            PartyResponse[] items =
            [
                new(
                    500,
                    "C001",
                    "Customer",
                    "Customer A",
                    "العميل أ",
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    true,
                    null,
                    RowVersion(500)),
                new(
                    501,
                    "S001",
                    "Supplier",
                    "Historical Supplier",
                    "مورد تاريخي",
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    false,
                    null,
                    RowVersion(501))
            ];

            if (!string.IsNullOrWhiteSpace(search))
            {
                items = items
                    .Where(party =>
                        party.PartyCode.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                        party.NameEn.Contains(search, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            }

            return Task.FromResult(new PagedPartyResponse(items, page, pageSize, items.Length));
        }

        public Task<PartyResponse> CreateAsync(
            CreatePartyRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowResponse> SubmitForApprovalAsync(
            long partyId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyResponse> UpdateAsync(
            long partyId,
            UpdatePartyRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyResponse> DeactivateAsync(
            long partyId,
            string rowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyResponse> ReactivateAsync(
            long partyId,
            string rowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingJournalsApiClient : IJournalsApiClient
    {
        private JournalResponse? _current;
        private long _rowVersion = 10;
        private bool _posted;

        public bool ThrowConcurrencyOnReplace { get; set; }

        public bool ThrowNetworkOnPost { get; set; }

        public bool PostCalled { get; private set; }

        public bool ReverseCalled { get; private set; }

        public ReverseJournalRequest? LastReverseRequest { get; private set; }

        public bool GetAfterPostCalled { get; private set; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<JournalDocumentPrintModelResponse> GetPrintModelAsync(
            long journalId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<JournalResponse> GetAsync(
            long journalId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_current is null || _current.Id != journalId)
            {
                throw new JournalApiException(
                    HttpStatusCode.NotFound,
                    "RESOURCE_NOT_FOUND",
                    null,
                    "{}");
            }

            if (_posted)
            {
                GetAfterPostCalled = true;
            }

            return Task.FromResult(Clone(_current));
        }

        public Task<JournalResponse> CreateDraftAsync(
            CreateJournalDraftRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _current = FromCreate(request, NextRowVersion());
            return Task.FromResult(Clone(_current));
        }

        public Task<JournalResponse> ReplaceDraftAsync(
            long journalId,
            ReplaceJournalDraftRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ThrowConcurrencyOnReplace)
            {
                throw new JournalApiException(
                    HttpStatusCode.Conflict,
                    "CONCURRENCY_CONFLICT",
                    "corr-1",
                    "{}");
            }

            _current = new JournalResponse(
                journalId,
                null,
                request.JournalType,
                request.DocumentDate,
                request.PostingDate,
                request.ReferenceNo,
                request.Description,
                "Draft",
                request.Lines.Sum(line => line.Debit),
                request.Lines.Sum(line => line.Credit),
                null,
                NextRowVersion(),
                request.Lines.Select((line, index) => ToLine(index + 1, line)).ToArray());

            return Task.FromResult(Clone(_current));
        }

        public Task DiscardDraftAsync(
            long journalId,
            JournalDraftDiscardRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _current = null;
            return Task.CompletedTask;
        }

        public Task<WorkflowResponse> SubmitForApprovalAsync(
            long journalId,
            SubmitJournalApprovalRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<JournalPostResponse> PostAsync(
            long journalId,
            PostJournalRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PostCalled = true;

            if (ThrowNetworkOnPost)
            {
                throw new HttpRequestException("Simulated response loss.");
            }

            var current = _current
                ?? throw new InvalidOperationException("No Draft exists.");

            _posted = true;
            _current = current with
            {
                JournalNo = "JV-2026-000001",
                Status = "Posted",
                PostedAtUtc = new DateTime(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc),
                RowVersion = NextRowVersion()
            };

            return Task.FromResult(new JournalPostResponse(
                journalId,
                _current.JournalNo!,
                _current.Status,
                _current.PostingDate,
                _current.TotalDebit,
                _current.TotalCredit,
                _current.PostedAtUtc!.Value,
                _current.RowVersion));
        }

        public Task<JournalReversalResponse> ReverseAsync(
            long journalId,
            ReverseJournalRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReverseCalled = true;
            LastReverseRequest = request;

            var current = _current
                ?? throw new InvalidOperationException("No Posted Journal exists.");

            return Task.FromResult(new JournalReversalResponse(
                journalId,
                journalId + 1,
                "JV-2026-000002",
                "Posted",
                request.PostingDate,
                current.TotalDebit,
                current.TotalCredit,
                request.Reason,
                new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc),
                NextRowVersion()));
        }

        public void SeedPostedJournal()
        {
            _posted = true;
            _current = new JournalResponse(
                1001,
                "JV-2026-000001",
                "General",
                new DateOnly(2026, 12, 6),
                new DateOnly(2026, 12, 6),
                "REF-1",
                "Posted Journal",
                "Posted",
                100.000m,
                100.000m,
                new DateTime(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc),
                NextRowVersion(),
                [
                    new JournalLineResponse(1, 1, 510, null, 100.000m, 0m, "Expense", null),
                    new JournalLineResponse(2, 2, 110, null, 0m, 100.000m, "Cash", null)
                ]);
        }

        private static JournalResponse FromCreate(
            CreateJournalDraftRequest request,
            string rowVersion) =>
            new(
                1001,
                null,
                request.JournalType,
                request.DocumentDate,
                request.PostingDate,
                request.ReferenceNo,
                request.Description,
                "Draft",
                request.Lines.Sum(line => line.Debit),
                request.Lines.Sum(line => line.Credit),
                null,
                rowVersion,
                request.Lines.Select((line, index) => ToLine(index + 1, line)).ToArray());

        private string NextRowVersion() =>
            RowVersion(++_rowVersion);

        private static JournalLineResponse ToLine(
            int id,
            JournalLineRequest line) =>
            new(
                id,
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Debit,
                line.Credit,
                line.Description,
                line.ReferenceNo);

        private static JournalResponse Clone(JournalResponse journal) =>
            journal with
            {
                Lines = journal.Lines.Select(line => line with { }).ToArray()
            };
    }

    private static string RowVersion(long value) =>
        Convert.ToBase64String(BitConverter.GetBytes(value));
}
