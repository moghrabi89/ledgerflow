using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class TreasuryDesktopViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task TreasuryApiClientCoversAccountsCashPositionChequesReconciliationAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var account = CreateAccountResponse(11, "BANK-01");
        var cashPosition = CreateCashPositionResponse();
        var cheque = CreateChequeResponse(301, 11, "Registered");
        var reconciliation = CreateReconciliationResponse(201, 11, "Finalized");

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/treasury/accounts", new[] { account }),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/treasury/cash-position", cashPosition),
            3 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/treasury/cash-position?asOfDate=2026-12-31", cashPosition),
            4 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/treasury/cheques", new[] { cheque }),
            5 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/treasury/cheques?treasuryAccountId=11", new[] { cheque }),
            6 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/treasury/cheques?status=Registered", new[] { cheque }),
            7 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/treasury/cheques?treasuryAccountId=11&status=Deposited", new[] { cheque }),
            8 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/treasury/reconciliations/201", reconciliation),
            9 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            10 => CreateProblemResponse(HttpStatusCode.Forbidden, """{"code":"TREASURY_PERMISSION_DENIED"}"""),
            11 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new TreasuryApiClient(http);

        client.SetAccessToken("  jwt-treasury-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-treasury-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-treasury-token");
        var accounts = await client.ListAccountsAsync(token);
        Assert.Single(accounts);

        var posDefault = await client.GetCashPositionAsync(cancellationToken: token);
        Assert.Equal("JOD", posDefault.BaseCurrencyCode);

        var posDated = await client.GetCashPositionAsync(new DateOnly(2026, 12, 31), token);
        Assert.Equal(500.000m, posDated.TotalBaseCurrencyBalance);

        Assert.Single(await client.ListChequesAsync(cancellationToken: token));
        Assert.Single(await client.ListChequesAsync(treasuryAccountId: 11, cancellationToken: token));
        Assert.Single(await client.ListChequesAsync(status: " Registered ", cancellationToken: token));
        Assert.Single(await client.ListChequesAsync(treasuryAccountId: 11, status: "Deposited", cancellationToken: token));

        Assert.Equal(reconciliation, await client.GetReconciliationAsync(201, token));
        Assert.Null(await client.GetReconciliationAsync(999, token));

        var forbidden = await Assert.ThrowsAsync<TreasuryApiException>(() => client.GetReconciliationAsync(201, token));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("TREASURY_PERMISSION_DENIED", forbidden.ProblemCode);
        Assert.Contains("403", forbidden.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ListAccountsAsync(token));

        Assert.Null(new TreasuryApiException(HttpStatusCode.BadRequest, """{"title":"No code"}""").ProblemCode);
        Assert.Null(new TreasuryApiException(HttpStatusCode.InternalServerError, "not-json").ProblemCode);
    }

    [Fact]
    public async Task WorkspaceViewModelRefreshLoadReconciliationAndCultureSwitchWorkEndToEnd()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var account = CreateAccountResponse(11, "BANK-01");
        var cheque = CreateChequeResponse(301, 11, "Registered");
        var reconciliation = CreateReconciliationResponse(201, 11, "Finalized");

        var client = new RecordingTreasuryApiClient
        {
            Accounts = [account],
            CashPosition = CreateCashPositionResponse(),
            Cheques = [cheque],
            ReconciliationById = reconciliation
        };

        var localization = new LocalizationService("en-US");
        var viewModel = new TreasuryWorkspaceViewModel(client, localization);

        Assert.True(viewModel.RefreshCommand.CanExecute(null));
        Assert.True(viewModel.LoadReconciliationCommand.CanExecute(null));

        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Single(viewModel.Accounts);
        Assert.Single(viewModel.ForecastBuckets);
        Assert.Single(viewModel.Cheques);
        Assert.Equal(500.000m, viewModel.TotalBaseCurrencyBalance);
        Assert.Equal("JOD", viewModel.BaseCurrencyCode);
        Assert.False(viewModel.IsBusy);

        // Load reconciliation
        viewModel.ReconciliationIdInput = " 201 ";
        await viewModel.LoadReconciliationCommand.ExecuteAsync(null);
        Assert.Equal(201, client.LastReconciliationId);
        Assert.Contains("201", viewModel.ReconciliationSummary, StringComparison.Ordinal);
        Assert.Contains("Finalized", viewModel.ReconciliationSummary, StringComparison.Ordinal);

        // Switch culture to ar-JO and back to en-US: both StatusMessage and ReconciliationSummary re-render
        var englishSummary = viewModel.ReconciliationSummary;
        var englishStatus = viewModel.StatusMessage;
        localization.SetCulture("ar-JO");
        Assert.NotEqual(englishSummary, viewModel.ReconciliationSummary);
        Assert.NotEqual(englishStatus, viewModel.StatusMessage);

        localization.SetCulture("en-US");
        Assert.Equal(englishSummary, viewModel.ReconciliationSummary);
        Assert.Equal(englishStatus, viewModel.StatusMessage);

        // Not-found reconciliation clears summary
        client.ReconciliationById = null;
        viewModel.ReconciliationIdInput = "999";
        await viewModel.LoadReconciliationAsync(token);
        Assert.Equal(string.Empty, viewModel.ReconciliationSummary);
        Assert.Contains("999", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WorkspaceViewModelHandlesInvalidIdsErrorsAndBusyGuards()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingTreasuryApiClient();
        var viewModel = new TreasuryWorkspaceViewModel(client, new LocalizationService("en-US"));

        foreach (var invalid in new[] { "", "   ", "xyz", "0", "-10" })
        {
            viewModel.ReconciliationIdInput = invalid;
            await viewModel.LoadReconciliationAsync(token);
            Assert.Null(client.LastReconciliationId);
            Assert.False(string.IsNullOrWhiteSpace(viewModel.StatusMessage));
        }

        // API exception with problem code
        client.NextException = new TreasuryApiException(HttpStatusCode.Conflict, """{"code":"TREASURY_CONFLICT"}""");
        await viewModel.RefreshAsync(token);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("TREASURY_CONFLICT", viewModel.StatusMessage, StringComparison.Ordinal);

        // API exception without problem code on LoadReconciliation
        client.NextException = new TreasuryApiException(HttpStatusCode.ServiceUnavailable, "maintenance");
        viewModel.ReconciliationIdInput = "201";
        await viewModel.LoadReconciliationAsync(token);
        Assert.Contains("503", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("-", viewModel.StatusMessage, StringComparison.Ordinal);

        // Unexpected exceptions
        client.NextException = new InvalidOperationException("Failure");
        await viewModel.RefreshAsync(token);
        Assert.False(viewModel.IsBusy);

        client.NextException = new InvalidOperationException("Failure");
        await viewModel.LoadReconciliationAsync(token);
        Assert.False(viewModel.IsBusy);

        // Busy guard blocks re-entrant calls
        client.NextException = null;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.BlockingGate = gate;

        var inFlight = viewModel.RefreshAsync(token);
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.RefreshCommand.CanExecute(null));
        Assert.False(viewModel.LoadReconciliationCommand.CanExecute(null));

        var listCalls = client.ListAccountsCalls;
        await viewModel.RefreshAsync(token);
        await viewModel.LoadReconciliationAsync(token);
        Assert.Equal(listCalls, client.ListAccountsCalls);

        gate.SetResult();
        await inFlight;
        Assert.False(viewModel.IsBusy);
    }

    private static TreasuryAccountResponse CreateAccountResponse(long id, string code) =>
        new(
            Id: id,
            CompanyId: 1,
            Code: code,
            Name: "Main Operating Bank",
            Kind: "BankAccount",
            GlAccountId: 1010,
            CurrencyCode: "JOD",
            BankName: "Arab Bank",
            AccountNumberOrIban: "JO94CBJO0010000000000131000302",
            SwiftBic: "ARABJOAX",
            OverdraftLimit: 0m,
            ImprestLimit: 0m,
            CustodianUserId: null,
            IsActive: true,
            RowVersion: RowVersion);

    private static TreasuryCashPositionResponse CreateCashPositionResponse() =>
        new(
            AsOfDate: new DateOnly(2026, 12, 31),
            BaseCurrencyCode: "JOD",
            TotalBaseCurrencyBalance: 500.000m,
            Accounts:
            [
                new CashPositionAccountResponse(11, "BANK-01", "Main Operating Bank", "BankAccount", "JOD", 500.000m, 500.000m)
            ],
            ForecastBuckets:
            [
                new CashForecastBucketResponse("Next 7 Days", 7, 100.000m, 25.000m, 75.000m, 575.000m)
            ]);

    private static ChequeResponse CreateChequeResponse(long id, long accountId, string status) =>
        new(
            Id: id,
            TreasuryAccountId: accountId,
            Direction: "Received",
            ChequeNumber: "CHQ-1001",
            PartyId: null,
            VoucherId: null,
            ClearingJournalEntryId: null,
            IssueDate: new DateOnly(2026, 12, 10),
            MaturityDate: new DateOnly(2026, 12, 20),
            IsPostDated: true,
            Amount: 250.000m,
            CurrencyCode: "JOD",
            Status: status,
            BounceReason: null,
            RowVersion: RowVersion);

    private static BankReconciliationResponse CreateReconciliationResponse(long id, long accountId, string status) =>
        new(
            Id: id,
            TreasuryAccountId: accountId,
            BankStatementImportId: 100,
            StatementDate: new DateOnly(2026, 12, 31),
            BookBalance: 500.000m,
            StatementClosingBalance: 500.000m,
            OutstandingDepositsTotal: 0m,
            UnpresentedChequesTotal: 0m,
            Difference: 0m,
            Status: status,
            MatchedCount: 4,
            UnmatchedStatementLineCount: 0,
            FinalizedAtUtc: new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero),
            RowVersion: RowVersion);

    private static Task<HttpResponseMessage> AssertRequestAndJsonAsync<T>(
        HttpRequestMessage request,
        HttpMethod expectedMethod,
        string expectedPathAndQuery,
        T payload)
    {
        Assert.Equal(expectedMethod, request.Method);
        Assert.Equal(expectedPathAndQuery, request.RequestUri?.PathAndQuery);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(payload, options: WebJsonOptions)
        });
    }

    private static Task<HttpResponseMessage> CreateProblemResponse(HttpStatusCode statusCode, string json) =>
        Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/problem+json")
        });

    private sealed class ScriptedHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            return responder(request, call, cancellationToken);
        }
    }

    private sealed class RecordingTreasuryApiClient : ITreasuryApiClient
    {
        public IReadOnlyList<TreasuryAccountResponse> Accounts { get; set; } = [];
        public TreasuryCashPositionResponse CashPosition { get; set; } = CreateCashPositionResponse();
        public IReadOnlyList<ChequeResponse> Cheques { get; set; } = [];
        public BankReconciliationResponse? ReconciliationById { get; set; }
        public Exception? NextException { get; set; }
        public TaskCompletionSource? BlockingGate { get; set; }

        public int ListAccountsCalls { get; private set; }
        public long? LastReconciliationId { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public async Task<IReadOnlyList<TreasuryAccountResponse>> ListAccountsAsync(
            CancellationToken cancellationToken = default)
        {
            ListAccountsCalls++;
            if (BlockingGate is not null)
            {
                await BlockingGate.Task;
            }

            if (NextException is not null)
            {
                throw NextException;
            }

            return Accounts;
        }

        public Task<TreasuryCashPositionResponse> GetCashPositionAsync(
            DateOnly? asOfDate = null,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CashPosition);
        }

        public Task<IReadOnlyList<ChequeResponse>> ListChequesAsync(
            long? treasuryAccountId = null,
            string? status = null,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Cheques);
        }

        public Task<BankReconciliationResponse?> GetReconciliationAsync(
            long reconciliationId,
            CancellationToken cancellationToken = default)
        {
            LastReconciliationId = reconciliationId;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(ReconciliationById);
        }
    }
}
