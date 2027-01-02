using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PaymentWorkspaceViewModelTests
{
    private static readonly long[] ExpectedCashBankIds = [110L, 111L];
    private static readonly long[] ExpectedSupplierIds = [501L, 502L];
    [Fact]
    public async Task InitializeFiltersCashBankAccountsAndSupplierParties()
    {
        var viewModel = CreateViewModel(out _, out _, out _);

        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            ExpectedCashBankIds,
            viewModel.CashBankAccounts.Select(item => item.Id).ToArray());
        Assert.Contains(viewModel.CounterpartAccounts, item => item.Id == 310);
        Assert.Contains(viewModel.CounterpartAccounts, item => item.Id == 510);
        Assert.DoesNotContain(viewModel.CounterpartAccounts, item => item.Id == 999);

        Assert.Equal(
            ExpectedSupplierIds,
            viewModel.SupplierParties.Select(item => item.Id).Order().ToArray());
        Assert.Contains(viewModel.ActiveParties, item => item.Id == 501);
        Assert.DoesNotContain(viewModel.ActiveParties, item => item.Id == 503);
    }

    [Fact]
    public async Task SaveRequiresThreeDecimalPaymentAmountAndExactAllocation()
    {
        var viewModel = CreateViewModel(out _, out _, out var payments);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.CashBankAccountId = 110;
        viewModel.Amount = 100.0001m;
        viewModel.Lines[0].AccountId = 310;
        viewModel.Lines[0].PartyId = 501;
        viewModel.Lines[0].Amount = 100.000m;

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Null(payments.LastCreateRequest);
        Assert.Contains(
            "at most three decimals",
            viewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);

        viewModel.Amount = 100.000m;
        viewModel.Lines[0].Amount = 99.000m;

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Null(payments.LastCreateRequest);
        Assert.Contains(
            "Allocation lines must equal",
            viewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);

        viewModel.Lines[0].Amount = 100.000m;
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(payments.LastCreateRequest);
        Assert.Equal(100.000m, viewModel.Amount);
        Assert.Equal(100.000m, viewModel.TotalAllocated);
        Assert.Equal(0.000m, viewModel.AllocationDifference);
        Assert.NotNull(viewModel.VoucherId);
        Assert.False(viewModel.IsDirty);
    }

    [Fact]
    public async Task MultiLinePaymentPostsAndBecomesReadOnlyWithCanonicalNumber()
    {
        var viewModel = CreateViewModel(out _, out _, out var payments);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.CashBankAccountId = 111;
        viewModel.PrimaryPartyId = 501;
        viewModel.Amount = 500.000m;
        viewModel.Description = "Supplier payment";

        var ap = viewModel.Lines[0];
        ap.AccountId = 310;
        ap.PartyId = 501;
        ap.Amount = 300.000m;
        ap.Description = "Supplier settlement";

        viewModel.AddLine();
        var expense = viewModel.Lines[1];
        expense.AccountId = 510;
        expense.Amount = 200.000m;
        expense.Description = "Office expense";

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(payments.LastCreateRequest);
        Assert.Equal(2, payments.LastCreateRequest.Lines.Count);
        Assert.Equal(500.000m, payments.LastCreateRequest.Lines.Sum(line => line.Amount));
        Assert.True(viewModel.CanPost);

        await viewModel.PostAsync(TestContext.Current.CancellationToken);

        Assert.True(payments.PostCalled);
        Assert.True(viewModel.IsPosted);
        Assert.False(viewModel.IsEditable);
        Assert.False(viewModel.CanSave);
        Assert.False(viewModel.CanPost);
        Assert.Equal("PV-2026-000001", viewModel.OfficialNumberDisplay);
        Assert.Equal(viewModel.OfficialNumberDisplay, viewModel.JournalDisplay);
        Assert.Equal(500.000m, viewModel.Amount);
        Assert.Equal(500.000m, viewModel.TotalAllocated);
        Assert.Null(viewModel.PendingCommandId);
    }

    [Fact]
    public async Task DirectExpensePaymentDoesNotRequireParty()
    {
        var viewModel = CreateViewModel(out _, out _, out var payments);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        viewModel.CashBankAccountId = 110;
        viewModel.PrimaryPartyId = null;
        viewModel.CounterpartyName = "Office supplies";
        viewModel.Amount = 125.375m;
        viewModel.Description = "Direct expense payment";

        var line = viewModel.Lines[0];
        line.AccountId = 510;
        line.PartyId = null;
        line.Amount = 125.375m;
        line.Description = "Office supplies";

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(payments.LastCreateRequest);
        Assert.Null(payments.LastCreateRequest.PrimaryPartyId);
        Assert.Null(payments.LastCreateRequest.Lines[0].PartyId);
        Assert.Equal(125.375m, viewModel.Amount);
        Assert.Equal(0.000m, viewModel.AllocationDifference);
    }

    [Fact]
    public async Task ConcurrencyConflictPreservesLocalPaymentChanges()
    {
        var viewModel = CreateViewModel(out _, out _, out var payments);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareValidDraft(viewModel);

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        viewModel.Description = "My local change";
        payments.ThrowConcurrencyOnReplace = true;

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
    public async Task UnknownPostingOutcomeRetainsCommandIdAndDraftState()
    {
        var viewModel = CreateViewModel(out _, out _, out var payments);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareValidDraft(viewModel);
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        payments.ThrowOutcomeUnknownOnPost = true;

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
        Assert.False(viewModel.IsPosted);
    }

    [Fact]
    public async Task PostedPaymentCanBeReversedAndBecomesFinalReadOnlyHistory()
    {
        var viewModel = CreateViewModel(out _, out _, out var payments);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareValidDraft(viewModel);
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);
        await viewModel.PostAsync(TestContext.Current.CancellationToken);

        Assert.True(viewModel.IsPosted);
        Assert.True(viewModel.CanReverse);

        viewModel.ReversalPostingDate = new DateTime(2026, 12, 7);
        viewModel.ReversalReason = "Customer payment correction";
        await viewModel.ReverseAsync(TestContext.Current.CancellationToken);

        Assert.True(payments.ReverseCalled);
        Assert.True(viewModel.IsReversed);
        Assert.True(viewModel.IsFinalized);
        Assert.False(viewModel.IsPosted);
        Assert.False(viewModel.IsEditable);
        Assert.False(viewModel.CanSave);
        Assert.False(viewModel.CanPost);
        Assert.False(viewModel.CanReverse);
        Assert.Equal("PV-2026-000001", viewModel.OfficialNumberDisplay);
        Assert.Equal("PV-2026-000001", viewModel.JournalDisplay);
        Assert.Equal("RX-2026-000001", viewModel.ReversalJournalDisplay);
        Assert.Equal("Customer payment correction", viewModel.ReversalReason);
        Assert.Null(viewModel.PendingCommandId);
    }

    [Fact]
    public async Task UnknownReversalOutcomeRetainsCommandIdAndPostedState()
    {
        var viewModel = CreateViewModel(out _, out _, out var payments);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareValidDraft(viewModel);
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);
        await viewModel.PostAsync(TestContext.Current.CancellationToken);

        payments.ThrowOutcomeUnknownOnReverse = true;
        viewModel.ReversalPostingDate = new DateTime(2026, 12, 7);
        viewModel.ReversalReason = "Correction";

        await viewModel.ReverseAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(viewModel.PendingCommandId);
        Assert.True(viewModel.IsPosted);
        Assert.False(viewModel.IsReversed);
        Assert.Contains(
            "status unknown",
            viewModel.StatusMessage,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "Command ID",
            viewModel.StatusMessage,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task SavedPaymentBindsSupportingEvidenceToExactVoucherIdentity()
    {
        var evidence = new DocumentEvidencePanelViewModelTests.RecordingDocumentEvidenceApiClient();
        var viewModel = CreateViewModel(out _, out _, out _, evidence);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);
        PrepareValidDraft(viewModel);

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Voucher", viewModel.Evidence.RecordType);
        Assert.Equal(901, viewModel.Evidence.RecordId);
        Assert.Equal(("Voucher", 901L), evidence.LastPolicyIdentity);
        Assert.Equal(("Voucher", 901L), evidence.LastListIdentity);
    }

    [Fact]
    public async Task SavedAndPostedPaymentCanBeReopenedById()
    {
        var viewModel = CreateViewModel(out _, out _, out var payments);
        await viewModel.InitializeAsync(TestContext.Current.CancellationToken);

        payments.SeedSavedDraft(901);
        viewModel.LookupVoucherIdText = "901";
        await viewModel.LoadVoucherCommand.ExecuteAsync(null);

        Assert.Equal(901, viewModel.VoucherId);
        Assert.Equal("Draft", viewModel.Status);
        Assert.Equal(100.000m, viewModel.Amount);
        Assert.True(viewModel.CanPost);
        Assert.False(viewModel.CanReverse);

        payments.SeedPostedPayment(902);
        viewModel.LookupVoucherIdText = "902";
        await viewModel.LoadVoucherCommand.ExecuteAsync(null);

        Assert.Equal(902, viewModel.VoucherId);
        Assert.Equal("Posted", viewModel.Status);
        Assert.Equal("PV-2026-000092", viewModel.OfficialNumberDisplay);
        Assert.True(viewModel.IsPosted);
        Assert.False(viewModel.CanPost);
        Assert.True(viewModel.CanReverse);
    }

    private static PaymentWorkspaceViewModel CreateViewModel(
        out RecordingAccountsApiClient accounts,
        out RecordingPartiesApiClient parties,
        out RecordingPaymentsApiClient payments,
        IDocumentEvidenceApiClient? evidenceApiClient = null)
    {
        accounts = new RecordingAccountsApiClient();
        parties = new RecordingPartiesApiClient();
        payments = new RecordingPaymentsApiClient();

        return new PaymentWorkspaceViewModel(
            payments,
            accounts,
            parties,
            evidenceApiClient);
    }

    private static void PrepareValidDraft(PaymentWorkspaceViewModel viewModel)
    {
        viewModel.CashBankAccountId = 110;
        viewModel.PrimaryPartyId = 501;
        viewModel.Amount = 100.000m;
        viewModel.Description = "Supplier payment";

        var line = viewModel.Lines[0];
        line.AccountId = 310;
        line.PartyId = 501;
        line.Amount = 100.000m;
        line.Description = "Settlement";
    }

    private sealed class RecordingAccountsApiClient : IAccountsApiClient
    {
        private readonly AccountResponse[] _accounts =
        [
            Account(100, "1000", "Parent", false, true, false, false, false, "None"),
            Account(110, "1110", "Cash", true, true, true, false, false, "None"),
            Account(111, "1120", "Bank", true, true, false, true, false, "None"),
            Account(310, "2100", "Accounts Payable", true, true, false, false, true, "SupplierOrBoth"),
            Account(510, "5100", "Office Expense", true, true, false, false, false, "None"),
            Account(999, "9999", "Inactive", true, false, true, false, false, "None")
        ];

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
            bool isActive,
            bool isCash,
            bool isBank,
            bool requiresParty,
            string partyRole) =>
            new(
                id,
                code,
                name,
                null,
                null,
                id == 310 ? "Liability" : id == 510 ? "Expense" : "Asset",
                id == 310 ? "Credit" : "Debit",
                isPosting,
                isActive,
                requiresParty,
                partyRole,
                isCash,
                isBank,
                id == 310,
                id == 310 ? "AccountsPayable" : "None",
                RowVersion(id));
    }

    private sealed class RecordingPartiesApiClient : IPartiesApiClient
    {
        private readonly PartyResponse[] _parties =
        [
            Party(500, "C001", "Customer", "Customer A", true),
            Party(501, "S001", "Supplier", "Supplier A", true),
            Party(502, "B001", "Both", "Both Party", true),
            Party(503, "C099", "Customer", "Inactive Customer", false)
        ];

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

            IEnumerable<PartyResponse> query = _parties;
            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(party =>
                    party.PartyCode.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    party.NameEn.Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            var items = query.ToArray();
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

        private static PartyResponse Party(
            long id,
            string code,
            string type,
            string name,
            bool isActive) =>
            new(
                id,
                code,
                type,
                name,
                null,
                null,
                null,
                null,
                null,
                null,
                type is "Customer" or "Both" ? 120 : null,
                type is "Supplier" or "Both" ? 310 : null,
                isActive,
                null,
                RowVersion(id));
    }

    private sealed class RecordingPaymentsApiClient : IPaymentsApiClient
    {
        private VoucherResponse? _current;
        private long _rowVersion = 10;

        public CreatePaymentDraftRequest? LastCreateRequest { get; private set; }

        public ReplaceVoucherDraftRequest? LastReplaceRequest { get; private set; }

        public bool ThrowConcurrencyOnReplace { get; set; }

        public bool ThrowOutcomeUnknownOnPost { get; set; }

        public bool ThrowOutcomeUnknownOnReverse { get; set; }

        public bool PostCalled { get; private set; }

        public bool ReverseCalled { get; private set; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<VoucherResponse> GetAsync(
            long voucherId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_current is null || _current.Id != voucherId)
            {
                throw new PaymentApiException(
                    HttpStatusCode.NotFound,
                    "RESOURCE_NOT_FOUND",
                    null,
                    "{}");
            }

            return Task.FromResult(Clone(_current));
        }

        public void SeedSavedDraft(long voucherId)
        {
            _current = new VoucherResponse(
                voucherId,
                "Payment",
                null,
                new DateOnly(2026, 12, 6),
                new DateOnly(2026, 12, 6),
                110,
                501,
                "Delta Supplier",
                "REF-PV-1",
                "BankTransfer",
                "Saved draft payment",
                100.000m,
                "Draft",
                null,
                null,
                NextRowVersion(),
                [new VoucherLineResponse(1, 1, 310, 501, 100.000m, "Settlement", null)]);
        }

        public void SeedPostedPayment(long voucherId)
        {
            _current = new VoucherResponse(
                voucherId,
                "Payment",
                "PV-2026-000092",
                new DateOnly(2026, 12, 6),
                new DateOnly(2026, 12, 6),
                110,
                501,
                "Delta Supplier",
                "REF-PV-2",
                "BankTransfer",
                "Posted payment",
                100.000m,
                "Posted",
                1501,
                new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc),
                NextRowVersion(),
                [new VoucherLineResponse(1, 1, 310, 501, 100.000m, "Settlement", null)]);
        }

        public Task<VoucherDocumentPrintModelResponse> GetPrintModelAsync(
            long voucherId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<VoucherResponse> CreateDraftAsync(
            CreatePaymentDraftRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastCreateRequest = request;
            _current = FromCreate(request, NextRowVersion());
            return Task.FromResult(Clone(_current));
        }

        public Task<VoucherResponse> ReplaceDraftAsync(
            long voucherId,
            ReplaceVoucherDraftRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ThrowConcurrencyOnReplace)
            {
                throw new PaymentApiException(
                    HttpStatusCode.Conflict,
                    "CONCURRENCY_CONFLICT",
                    "corr-payment-1",
                    "{}");
            }

            LastReplaceRequest = request;
            _current = new VoucherResponse(
                voucherId,
                "Payment",
                null,
                request.VoucherDate,
                request.PostingDate,
                request.CashBankAccountId,
                request.PrimaryPartyId,
                request.CounterpartyName,
                request.ReferenceNo,
                request.PaymentMethod,
                request.Description,
                request.Lines.Sum(line => line.Amount),
                "Draft",
                null,
                null,
                NextRowVersion(),
                request.Lines.Select((line, index) => ToLine(index + 1, line)).ToArray());

            return Task.FromResult(Clone(_current));
        }

        public Task DiscardDraftAsync(
            long voucherId,
            VoucherDraftDiscardRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _current = null;
            return Task.CompletedTask;
        }

        public Task<VoucherPostResponse> PostAsync(
            long voucherId,
            PostVoucherRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PostCalled = true;

            if (ThrowOutcomeUnknownOnPost)
            {
                throw new PaymentOutcomeUnknownException(
                    request.CommandId,
                    "Simulated ambiguous Payment result.");
            }

            var current = _current
                ?? throw new InvalidOperationException("No Payment Draft exists.");

            var postedAt = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
            var rowVersion = NextRowVersion();
            _current = current with
            {
                VoucherNo = "PV-2026-000001",
                Status = "Posted",
                JournalEntryId = 1501,
                PostedAtUtc = postedAt,
                RowVersion = rowVersion
            };

            return Task.FromResult(new VoucherPostResponse(
                voucherId,
                "PV-2026-000001",
                "Posted",
                current.Amount,
                1501,
                "PV-2026-000001",
                current.PostingDate,
                postedAt,
                rowVersion));
        }

        public Task<VoucherReversalResponse> ReverseAsync(
            long voucherId,
            ReverseVoucherRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReverseCalled = true;

            if (ThrowOutcomeUnknownOnReverse)
            {
                throw new PaymentOutcomeUnknownException(
                    request.CommandId,
                    "Simulated ambiguous Payment reversal result.");
            }

            var current = _current
                ?? throw new InvalidOperationException("No Payment exists.");

            if (!string.Equals(current.Status, "Posted", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Payment is not Posted.");
            }

            var reversedAt = new DateTime(2026, 12, 7, 1, 0, 0, DateTimeKind.Utc);
            var rowVersion = NextRowVersion();
            _current = current with
            {
                Status = "Reversed",
                RowVersion = rowVersion
            };

            return Task.FromResult(new VoucherReversalResponse(
                voucherId,
                current.VoucherNo
                    ?? throw new InvalidOperationException("Posted Payment has no number."),
                "Reversed",
                current.Amount,
                current.JournalEntryId
                    ?? throw new InvalidOperationException("Posted Payment has no Journal."),
                1502,
                "RX-2026-000001",
                request.PostingDate,
                current.Amount,
                current.Amount,
                request.Reason,
                reversedAt,
                rowVersion));
        }

        private static VoucherResponse FromCreate(
            CreatePaymentDraftRequest request,
            string rowVersion) =>
            new(
                901,
                "Payment",
                null,
                request.VoucherDate,
                request.PostingDate,
                request.CashBankAccountId,
                request.PrimaryPartyId,
                request.CounterpartyName,
                request.ReferenceNo,
                request.PaymentMethod,
                request.Description,
                request.Lines.Sum(line => line.Amount),
                "Draft",
                null,
                null,
                rowVersion,
                request.Lines.Select((line, index) => ToLine(index + 1, line)).ToArray());

        private string NextRowVersion() =>
            RowVersion(++_rowVersion);

        private static VoucherLineResponse ToLine(
            int id,
            VoucherLineRequest line) =>
            new(
                id,
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Amount,
                line.Description,
                line.ReferenceNo);

        private static VoucherResponse Clone(VoucherResponse voucher) =>
            voucher with
            {
                Lines = voucher.Lines.Select(line => line with { }).ToArray()
            };
    }

    private static string RowVersion(long value) =>
        Convert.ToBase64String(BitConverter.GetBytes(value));
}
