using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class LedgerReportsViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task LedgerReportsApiClientCoversAllReportAndLookupEndpointsAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var trialBalance = CreateTrialBalanceResponse();
        var trialBalancePrintModel = CreateTrialBalancePrintModelResponse();
        var generalLedger = CreateGeneralLedgerResponse();
        var accountStatement = CreateAccountStatementResponse();
        var customerStatement = CreatePartyStatementResponse("Customer");
        var supplierStatement = CreatePartyStatementResponse("Supplier");
        var generalJournal = CreateGeneralJournalResponse();
        var accounts = new PagedAccountResponse([CreateCashAccount(), CreateBankAccount()], 1, 200, 2);
        var parties = new PagedPartyResponse([CreateCustomerParty(), CreateSupplierParty()], 1, 200, 2);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/reports/trial-balance?fromDate=2026-01-01&toDate=2026-12-31",
                trialBalance),
            2 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/reports/general-ledger?accountId=101&fromDate=2026-01-01&toDate=2026-12-31",
                generalLedger),
            3 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/reports/account-statement?accountId=101&fromDate=2026-01-01&toDate=2026-12-31",
                accountStatement),
            4 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/reports/customer-statement?partyId=201&fromDate=2026-01-01&toDate=2026-12-31",
                customerStatement),
            5 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/reports/supplier-statement?partyId=202&fromDate=2026-01-01&toDate=2026-12-31",
                supplierStatement),
            6 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/reports/general-journal?fromDate=2026-01-01&toDate=2026-12-31",
                generalJournal),
            7 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/accounts?postingOnly=true&activeOnly=true&page=1&pageSize=200",
                accounts),
            8 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/parties?page=1&pageSize=200&type=Customer",
                parties),
            9 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/reports/trial-balance/print-model?fromDate=2026-01-01&toDate=2026-12-31",
                trialBalancePrintModel),
            10 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/reports/trial-balance/export-model?fromDate=2026-01-01&toDate=2026-12-31",
                trialBalancePrintModel),
            11 => CreateProblemResponse(
                HttpStatusCode.Forbidden,
                """{"code":"REPORT_ACCESS_DENIED","correlationId":"corr-rep-1"}"""),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new LedgerReportsApiClient(http);

        client.SetAccessToken("  jwt-reports-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-reports-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        var from = new DateOnly(2026, 1, 1);
        var to = new DateOnly(2026, 12, 31);

        var tb = await client.GetTrialBalanceAsync(from, to, token);
        Assert.Equal(2, tb.Rows.Count);
        Assert.Equal(0m, tb.Difference);

        var gl = await client.GetGeneralLedgerAsync(101, from, to, token);
        Assert.Equal("1101", gl.AccountCode);

        var stmt = await client.GetAccountStatementAsync(101, from, to, token);
        Assert.Single(stmt.Lines);

        var custStmt = await client.GetCustomerStatementAsync(201, from, to, token);
        Assert.Equal("Customer", custStmt.StatementType);

        var suppStmt = await client.GetSupplierStatementAsync(202, from, to, token);
        Assert.Equal("Supplier", suppStmt.StatementType);

        var gj = await client.GetGeneralJournalAsync(from, to, token);
        Assert.Equal(2, gj.Lines.Count);

        var loadedAccounts = await client.ListPostingAccountsAsync(token);
        Assert.Equal(2, loadedAccounts.Count);

        var loadedParties = await client.ListPartiesAsync("Customer", token);
        Assert.Equal(2, loadedParties.Count);

        var tbPrint = await client.GetTrialBalancePrintModelAsync(from, to, "Print", token);
        Assert.Equal(2, tbPrint.Report.Rows.Count);

        var tbExport = await client.GetTrialBalancePrintModelAsync(from, to, "Export", token);
        Assert.Equal(2, tbExport.Report.Rows.Count);

        var forbidden = await Assert.ThrowsAsync<LedgerReportsApiException>(
            () => client.GetTrialBalanceAsync(from, to, token));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("REPORT_ACCESS_DENIED", forbidden.ProblemCode);
        Assert.Equal("corr-rep-1", forbidden.CorrelationId);
    }

    [Fact]
    public async Task LoadWorkspaceAndTrialBalancePopulatesRowsTotalsAndCashBankSummary()
    {
        var client = new RecordingLedgerReportsApiClient();
        var viewModel = new LedgerReportsViewModel(client, new LocalizationService("en-US"))
        {
            FromDate = "2026-01-01",
            ToDate = "2026-12-31"
        };

        await viewModel.LoadWorkspaceCommand.ExecuteAsync(null);

        Assert.Equal(1, client.ListAccountsCalls);
        Assert.Equal(1, client.ListPartiesCalls);
        Assert.Equal(1, client.TrialBalanceCalls);
        Assert.Equal(2, viewModel.Accounts.Count);
        Assert.Equal(2, viewModel.Parties.Count);
        Assert.Equal(2, viewModel.TrialBalanceRows.Count);
        Assert.True(viewModel.IsTrialBalanceBalanced);
        Assert.Equal(15000.000m, viewModel.TrialBalanceTotalClosingDebit);
        Assert.Equal(15000.000m, viewModel.TrialBalanceTotalClosingCredit);
        Assert.Equal(0m, viewModel.TrialBalanceDifference);

        // Cash & Bank summary built from Trial Balance + Cash/Bank accounts
        Assert.Equal(2, viewModel.CashBankSummaryRows.Count);
        Assert.Equal(5000.000m, viewModel.CashBankTotalCash);
        Assert.Equal(10000.000m, viewModel.CashBankTotalBank);
        Assert.Equal(15000.000m, viewModel.CashBankGrandTotal);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task LoadGeneralLedgerAndAccountStatementPopulateLinesAndBalances()
    {
        var client = new RecordingLedgerReportsApiClient();
        var viewModel = new LedgerReportsViewModel(client, new LocalizationService("en-US"))
        {
            FromDate = "2026-01-01",
            ToDate = "2026-12-31",
            SelectedAccount = CreateCashAccount()
        };

        await viewModel.LoadGeneralLedgerCommand.ExecuteAsync(null);
        Assert.Equal(1, client.GeneralLedgerCalls);
        Assert.Single(viewModel.GeneralLedgerLines);
        Assert.Contains("1101", viewModel.GeneralLedgerAccountDisplay, StringComparison.Ordinal);
        Assert.Equal(4000.000m, viewModel.GeneralLedgerPeriodDebit);
        Assert.Equal(1000.000m, viewModel.GeneralLedgerPeriodCredit);

        await viewModel.LoadAccountStatementCommand.ExecuteAsync(null);
        Assert.Equal(1, client.AccountStatementCalls);
        Assert.Single(viewModel.AccountStatementLines);
        Assert.Contains("1101", viewModel.AccountStatementAccountDisplay, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadPartyStatementRoutesCustomerAndSupplierAndLoadsJournalRegister()
    {
        var client = new RecordingLedgerReportsApiClient();
        var viewModel = new LedgerReportsViewModel(client, new LocalizationService("en-US"))
        {
            FromDate = "2026-01-01",
            ToDate = "2026-12-31",
            SelectedParty = CreateCustomerParty(),
            SelectedPartyStatementType = "Customer"
        };

        await viewModel.LoadPartyStatementCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CustomerStatementCalls);
        Assert.Equal(0, client.SupplierStatementCalls);
        Assert.Single(viewModel.PartyStatementLines);
        Assert.Contains("CUST-01", viewModel.PartyStatementPartyDisplay, StringComparison.Ordinal);

        viewModel.SelectedParty = CreateSupplierParty();
        viewModel.SelectedPartyStatementType = "Supplier";
        await viewModel.LoadPartyStatementCommand.ExecuteAsync(null);
        Assert.Equal(1, client.SupplierStatementCalls);
        Assert.Single(viewModel.PartyStatementLines);

        await viewModel.LoadJournalRegisterCommand.ExecuteAsync(null);
        Assert.Equal(1, client.GeneralJournalCalls);
        Assert.Equal(2, viewModel.JournalRegisterLines.Count);
        Assert.Equal(5000.000m, viewModel.JournalRegisterTotalDebit);
        Assert.Equal(5000.000m, viewModel.JournalRegisterTotalCredit);
        Assert.Equal(0m, viewModel.JournalRegisterDifference);
        Assert.True(viewModel.IsJournalRegisterBalanced);
    }

    [Fact]
    public async Task ValidationGuardsAndApiErrorsUpdateStatusSafely()
    {
        var client = new RecordingLedgerReportsApiClient();
        var viewModel = new LedgerReportsViewModel(client, new LocalizationService("en-US"))
        {
            FromDate = "invalid-date",
            ToDate = "2026-12-31"
        };

        await viewModel.LoadTrialBalanceCommand.ExecuteAsync(null);
        Assert.Equal(0, client.TrialBalanceCalls);

        viewModel.FromDate = "2026-12-31";
        viewModel.ToDate = "2026-01-01";
        await viewModel.LoadTrialBalanceCommand.ExecuteAsync(null);
        Assert.Equal(0, client.TrialBalanceCalls);

        viewModel.FromDate = "2026-01-01";
        viewModel.ToDate = "2026-12-31";
        viewModel.SelectedAccount = null;
        await viewModel.LoadGeneralLedgerCommand.ExecuteAsync(null);
        Assert.Equal(0, client.GeneralLedgerCalls);

        viewModel.SelectedParty = null;
        await viewModel.LoadPartyStatementCommand.ExecuteAsync(null);
        Assert.Equal(0, client.CustomerStatementCalls);

        client.NextException = new LedgerReportsApiException(
            HttpStatusCode.InternalServerError,
            "REPORT_QUERY_FAILED",
            "corr-err-1",
            "{}");
        await viewModel.LoadTrialBalanceCommand.ExecuteAsync(null);
        Assert.False(viewModel.IsBusy);
        Assert.Equal(0, client.TrialBalanceCalls);
        Assert.Null(viewModel.TrialBalanceReport);

        client.NextException = new HttpRequestException("Connection refused");
        await viewModel.LoadJournalRegisterCommand.ExecuteAsync(null);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task PrintAndExportTrialBalanceBuildsPrintDocumentAndUpdatesStatus()
    {
        var client = new RecordingLedgerReportsApiClient();
        var viewModel = new LedgerReportsViewModel(client, new LocalizationService("en-US"))
        {
            FromDate = "2026-01-01",
            ToDate = "2026-12-31"
        };

        await viewModel.PrintTrialBalanceCommand.ExecuteAsync(null);

        Assert.Equal(1, client.TrialBalancePrintModelCalls);
        Assert.Equal("Print", client.LastPrintPurpose);
        Assert.NotNull(viewModel.LastTrialBalancePrintDocument);
        Assert.Equal("Trial Balance", viewModel.LastTrialBalancePrintDocument.Title);
        Assert.Equal(2, viewModel.TrialBalanceRows.Count);
        Assert.False(viewModel.IsBusy);

        await viewModel.ExportTrialBalancePdfCommand.ExecuteAsync(null);

        Assert.Equal(2, client.TrialBalancePrintModelCalls);
        Assert.Equal("Export", client.LastPrintPurpose);
        Assert.NotNull(viewModel.LastTrialBalancePrintDocument);
        Assert.False(viewModel.IsBusy);
    }

    private static AccountResponse CreateCashAccount() =>
        new(101, "1101", "Main Cash", "الصندوق الرئيسي", null, "Asset", "Debit",
            true, true, false, "None", true, false, false, "None", RowVersion);

    private static AccountResponse CreateBankAccount() =>
        new(102, "1102", "Arab Bank", "البنك العربي", null, "Asset", "Debit",
            true, true, false, "None", false, true, false, "None", RowVersion);

    private static PartyResponse CreateCustomerParty() =>
        new(201, "CUST-01", "Customer", "Acme Customer", "عميل أكمي", null, null, null, null, null, null, null, true, null, RowVersion);

    private static PartyResponse CreateSupplierParty() =>
        new(202, "SUPP-01", "Supplier", "Delta Supplier", "مورد دلتا", null, null, null, null, null, null, null, true, null, RowVersion);

    private static TrialBalanceReportResponse CreateTrialBalanceResponse() =>
        new(
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            TotalOpeningDebit: 2000.000m,
            TotalOpeningCredit: 2000.000m,
            TotalPeriodDebit: 13000.000m,
            TotalPeriodCredit: 13000.000m,
            TotalClosingDebit: 15000.000m,
            TotalClosingCredit: 15000.000m,
            Difference: 0m,
            Rows:
            [
                new TrialBalanceRowResponse(101, "1101", "Main Cash", "الصندوق الرئيسي", "Debit", 2000.000m, 0m, 4000.000m, 1000.000m, 5000.000m, 0m),
                new TrialBalanceRowResponse(102, "1102", "Arab Bank", "البنك العربي", "Debit", 0m, 0m, 10000.000m, 0m, 10000.000m, 0m)
            ]);

    private static TrialBalancePrintModelResponse CreateTrialBalancePrintModelResponse() =>
        new(
            new ReportPrintContextResponse(
                1,
                "ACME",
                "Acme Trading Co.",
                "شركة أكمي للتجارة",
                "JOD",
                3,
                "TrialBalance",
                new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc),
                1),
            CreateTrialBalanceResponse());

    private static GeneralLedgerReportResponse CreateGeneralLedgerResponse() =>
        new(
            101, "1101", "Main Cash", "الصندوق الرئيسي", "Debit",
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31),
            new ReportBalanceResponse(2000.000m, "Dr"),
            4000.000m,
            1000.000m,
            new ReportBalanceResponse(5000.000m, "Dr"),
            [
                new GeneralLedgerLineResponse(
                    new DateOnly(2026, 2, 10), 9001, "JV-2026-0001", "ManualJournal", "Posted",
                    "REF-10", 1, null, null, null, null, "Cash receipt", 4000.000m, 0m,
                    new ReportBalanceResponse(6000.000m, "Dr"), false, false)
            ]);

    private static AccountStatementReportResponse CreateAccountStatementResponse() =>
        new(
            101, "1101", "Main Cash", "الصندوق الرئيسي", "Debit",
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31),
            new ReportBalanceResponse(2000.000m, "Dr"),
            4000.000m,
            1000.000m,
            new ReportBalanceResponse(5000.000m, "Dr"),
            [
                new GeneralLedgerLineResponse(
                    new DateOnly(2026, 2, 10), 9001, "JV-2026-0001", "ManualJournal", "Posted",
                    "REF-10", 1, null, null, null, null, "Cash receipt", 4000.000m, 0m,
                    new ReportBalanceResponse(6000.000m, "Dr"), false, false)
            ]);

    private static PartyStatementReportResponse CreatePartyStatementResponse(string statementType) =>
        new(
            statementType,
            statementType == "Customer" ? 201 : 202,
            statementType == "Customer" ? "CUST-01" : "SUPP-01",
            statementType,
            statementType == "Customer" ? "Acme Customer" : "Delta Supplier",
            statementType == "Customer" ? "عميل أكمي" : "مورد دلتا",
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            new ReportBalanceResponse(1000.000m, "Dr"),
            2500.000m,
            500.000m,
            new ReportBalanceResponse(3000.000m, "Dr"),
            [
                new PartyStatementLineResponse(
                    new DateOnly(2026, 3, 5), 9002, "JV-2026-0002", "SalesInvoice", "Posted",
                    "INV-100", 1, 1201, "1201", "Accounts Receivable", "الذمم المدينة",
                    "Invoice posting", 2500.000m, 0m, new ReportBalanceResponse(3500.000m, "Dr"), false, false)
            ]);

    private static GeneralJournalReportResponse CreateGeneralJournalResponse() =>
        new(
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            5000.000m,
            5000.000m,
            [
                new GeneralJournalLineResponse(
                    new DateOnly(2026, 2, 10), 9001, "JV-2026-0001", "ManualJournal", "Posted",
                    "REF-10", 1, 101, "1101", "Main Cash", "الصندوق الرئيسي", null, null, null, null,
                    "Cash receipt", 5000.000m, 0m, false, false),
                new GeneralJournalLineResponse(
                    new DateOnly(2026, 2, 10), 9001, "JV-2026-0001", "ManualJournal", "Posted",
                    "REF-10", 2, 4001, "4001", "Sales Revenue", "إيرادات المبيعات", null, null, null, null,
                    "Cash receipt", 0m, 5000.000m, false, false)
            ]);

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

    private static Task<HttpResponseMessage> CreateProblemResponse(HttpStatusCode statusCode, string body) =>
        Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/problem+json")
        });

    private sealed class ScriptedHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, Interlocked.Increment(ref _calls), cancellationToken);
    }

    private sealed class RecordingLedgerReportsApiClient : ILedgerReportsApiClient
    {
        public Exception? NextException { get; set; }

        public int TrialBalanceCalls { get; private set; }

        public int TrialBalancePrintModelCalls { get; private set; }

        public string? LastPrintPurpose { get; private set; }

        public int GeneralLedgerCalls { get; private set; }

        public int AccountStatementCalls { get; private set; }

        public int CustomerStatementCalls { get; private set; }

        public int SupplierStatementCalls { get; private set; }

        public int GeneralJournalCalls { get; private set; }

        public int ListAccountsCalls { get; private set; }

        public int ListPartiesCalls { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public Task<TrialBalanceReportResponse> GetTrialBalanceAsync(
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            TrialBalanceCalls++;
            return Task.FromResult(CreateTrialBalanceResponse());
        }

        public Task<TrialBalancePrintModelResponse> GetTrialBalancePrintModelAsync(
            DateOnly fromDate,
            DateOnly toDate,
            string purpose = "Print",
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            TrialBalancePrintModelCalls++;
            LastPrintPurpose = purpose;
            return Task.FromResult(CreateTrialBalancePrintModelResponse());
        }

        public Task<GeneralLedgerReportResponse> GetGeneralLedgerAsync(
            long accountId,
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            GeneralLedgerCalls++;
            return Task.FromResult(CreateGeneralLedgerResponse());
        }

        public Task<AccountStatementReportResponse> GetAccountStatementAsync(
            long accountId,
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            AccountStatementCalls++;
            return Task.FromResult(CreateAccountStatementResponse());
        }

        public Task<PartyStatementReportResponse> GetCustomerStatementAsync(
            long partyId,
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            CustomerStatementCalls++;
            return Task.FromResult(CreatePartyStatementResponse("Customer"));
        }

        public Task<PartyStatementReportResponse> GetSupplierStatementAsync(
            long partyId,
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            SupplierStatementCalls++;
            return Task.FromResult(CreatePartyStatementResponse("Supplier"));
        }

        public Task<GeneralJournalReportResponse> GetGeneralJournalAsync(
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            GeneralJournalCalls++;
            return Task.FromResult(CreateGeneralJournalResponse());
        }

        public Task<IReadOnlyList<AccountResponse>> ListPostingAccountsAsync(
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            ListAccountsCalls++;
            return Task.FromResult<IReadOnlyList<AccountResponse>>([CreateCashAccount(), CreateBankAccount()]);
        }

        public Task<IReadOnlyList<PartyResponse>> ListPartiesAsync(
            string? partyType = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            ListPartiesCalls++;
            return Task.FromResult<IReadOnlyList<PartyResponse>>([CreateCustomerParty(), CreateSupplierParty()]);
        }

        private void ThrowIfConfigured()
        {
            if (NextException is not null)
            {
                var ex = NextException;
                NextException = null;
                throw ex;
            }
        }
    }
}
