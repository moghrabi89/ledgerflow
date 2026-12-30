using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Treasury;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Treasury;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class TreasuryEndpointsTests
{
    [Fact]
    public async Task TreasuryRoutesRequireAuthenticationAndDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TreasuryTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);

        var unauthenticatedResponses = new List<HttpResponseMessage>
        {
            await anonymous.GetAsync("/api/v1/treasury/accounts", cancellationToken),
            await anonymous.GetAsync("/api/v1/treasury/reconciliations/1", cancellationToken),
            await anonymous.GetAsync("/api/v1/treasury/cheques", cancellationToken),
            await anonymous.GetAsync("/api/v1/treasury/cash-position", cancellationToken)
        };

        try
        {
            Assert.All(unauthenticatedResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in unauthenticatedResponses)
            {
                response.Dispose();
            }
        }

        var rowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));
        var forbidden = new List<HttpResponseMessage>
        {
            await accountant.GetAsync("/api/v1/treasury/accounts", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/accounts",
                new CreateTreasuryAccountRequest(
                    "BANK-01",
                    "Main Operating Bank",
                    "BankAccount",
                    1010,
                    "JOD",
                    "Arab Bank",
                    "JO94CBJO0010000000000131000302",
                    "ARABJOAX",
                    0m,
                    0m,
                    null),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/statements/import",
                new ImportBankStatementRequest(
                    1,
                    "STMT-2026-12",
                    new DateOnly(2026, 12, 1),
                    new DateOnly(2026, 12, 31),
                    1000.000m,
                    1250.000m,
                    "Date,Description,Reference,Debit,Credit,Balance\n2026-12-10,Deposit,DEP-1,0.000,250.000,1250.000",
                    null,
                    null,
                    "Reference",
                    null,
                    null,
                    "Balance"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/reconciliations",
                new StartBankReconciliationRequest(1, 1, new DateOnly(2026, 12, 31)),
                cancellationToken),
            await accountant.GetAsync("/api/v1/treasury/reconciliations/1", cancellationToken),
            await accountant.GetAsync("/api/v1/treasury/reconciliations/1/suggestions", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/reconciliations/1/matches",
                new ManualReconciliationMatchRequest(1, [5001], "Match"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/reconciliations/1/finalize",
                new FinalizeBankReconciliationRequest(rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/reconciliations/1/reverse",
                new ReverseBankReconciliationRequest("Correction", rowVersion),
                cancellationToken),
            await accountant.GetAsync("/api/v1/treasury/cheques", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/cheques",
                new RegisterChequeRequest(
                    1,
                    "Received",
                    "CHQ-1001",
                    null,
                    null,
                    new DateOnly(2026, 12, 10),
                    new DateOnly(2026, 12, 20),
                    250.000m,
                    "JOD"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/cheques/1/transition",
                new TransitionChequeRequest(
                    Guid.NewGuid(),
                    "Deposited",
                    new DateOnly(2026, 12, 11),
                    null,
                    null,
                    null,
                    rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/transfers",
                new PostTreasuryTransferRequest(
                    Guid.NewGuid(),
                    1,
                    2,
                    new DateOnly(2026, 12, 15),
                    100.000m,
                    1m,
                    "Internal transfer"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/transfers/1/reverse",
                new ReverseTreasuryDocumentRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 12, 16),
                    "Mistake",
                    rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/adjustments",
                new PostTreasuryAdjustmentRequest(
                    Guid.NewGuid(),
                    1,
                    5010,
                    "BankCharge",
                    new DateOnly(2026, 12, 15),
                    10.000m,
                    1m,
                    "Monthly bank fee"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/treasury/adjustments/1/reverse",
                new ReverseTreasuryDocumentRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 12, 16),
                    "Waived fee",
                    rowVersion),
                cancellationToken),
            await accountant.GetAsync("/api/v1/treasury/cash-position?asOfDate=2026-12-31", cancellationToken)
        };

        try
        {
            Assert.All(forbidden, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in forbidden)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task DomainValidationAndConflictErrorsReturnRfc9457ProblemDetails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TreasuryTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "treasury-admin", "Treasury-Admin-2026!", cancellationToken);

        using (var missingGl = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/accounts",
                   new CreateTreasuryAccountRequest(
                       "BANK-MISSING",
                       "Missing GL Account",
                       "BankAccount",
                       9999,
                       "JOD",
                       "Arab Bank",
                       "JO94CBJO0010000000000131000302",
                       "ARABJOAX",
                       0m,
                       0m,
                       null),
                   cancellationToken))
        {
            await AssertProblemAsync(
                missingGl,
                HttpStatusCode.UnprocessableEntity,
                TreasuryService.GlAccountNotFoundErrorCode,
                cancellationToken);
        }

        using (var missingReconciliation = await admin.GetAsync("/api/v1/treasury/reconciliations/99999", cancellationToken))
        {
            await AssertProblemAsync(
                missingReconciliation,
                HttpStatusCode.NotFound,
                TreasuryService.ReconciliationNotFoundErrorCode,
                cancellationToken);
        }

        using (var created = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/accounts",
                   new CreateTreasuryAccountRequest(
                       "BANK-01",
                       "Operating Bank JOD",
                       "BankAccount",
                       1010,
                       "JOD",
                       "Arab Bank",
                       "JO94CBJO0010000000000131000302",
                       "ARABJOAX",
                       0m,
                       0m,
                       null),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        }

        using (var duplicateGlLink = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/accounts",
                   new CreateTreasuryAccountRequest(
                       "BANK-02",
                       "Duplicate GL Link",
                       "BankAccount",
                       1010,
                       "JOD",
                       "Arab Bank",
                       "JO94CBJO0010000000000131000303",
                       "ARABJOAX",
                       0m,
                       0m,
                       null),
                   cancellationToken))
        {
            await AssertProblemAsync(
                duplicateGlLink,
                HttpStatusCode.Conflict,
                TreasuryService.GlAccountAlreadyLinkedErrorCode,
                cancellationToken);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksMutatingTreasuryRoutesWith503()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TreasuryTestWebApplicationFactory(maintenanceModeEnabled: true);
        using var admin = await AuthenticatedAsync(factory, "treasury-admin", "Treasury-Admin-2026!", cancellationToken);

        using (var createAccount = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/accounts",
                   new CreateTreasuryAccountRequest(
                       "BANK-MAINT",
                       "Blocked Bank",
                       "BankAccount",
                       1010,
                       "JOD",
                       "Arab Bank",
                       "JO94CBJO0010000000000131000302",
                       "ARABJOAX",
                       0m,
                       0m,
                       null),
                   cancellationToken))
        {
            await AssertProblemAsync(
                createAccount,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        using (var postTransfer = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/transfers",
                   new PostTreasuryTransferRequest(
                       Guid.NewGuid(),
                       1,
                       2,
                       new DateOnly(2026, 12, 20),
                       100.000m,
                       1m,
                       "Blocked during maintenance"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                postTransfer,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        using (var readAccounts = await admin.GetAsync("/api/v1/treasury/accounts", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, readAccounts.StatusCode);
        }
    }

    [Fact]
    public async Task TreasuryAccountStatementReconciliationTransferAndCashPositionWorkEndToEnd()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TreasuryTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "treasury-admin", "Treasury-Admin-2026!", cancellationToken);

        TreasuryAccountResponse bankAccount;
        using (var createBank = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/accounts",
                   new CreateTreasuryAccountRequest(
                       "BANK-JOD",
                       "Main Operating Bank JOD",
                       "BankAccount",
                       1010,
                       "JOD",
                       "Arab Bank",
                       "JO94CBJO0010000000000131000302",
                       "ARABJOAX",
                       0m,
                       0m,
                       null),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createBank.StatusCode);
            bankAccount = await createBank.Content.ReadFromJsonAsync<TreasuryAccountResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Bank account response was empty.");
        }

        TreasuryAccountResponse cashboxAccount;
        using (var createCash = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/accounts",
                   new CreateTreasuryAccountRequest(
                       "CASH-JOD",
                       "Main Cashbox JOD",
                       "Cashbox",
                       1020,
                       "JOD",
                       null,
                       null,
                       null,
                       0m,
                       0m,
                       201),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createCash.StatusCode);
            cashboxAccount = await createCash.Content.ReadFromJsonAsync<TreasuryAccountResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Cashbox account response was empty.");
        }

        using (var listResponse = await admin.GetAsync("/api/v1/treasury/accounts", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var accounts = await listResponse.Content.ReadFromJsonAsync<TreasuryAccountResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(accounts);
            Assert.Equal(2, accounts.Length);
        }

        factory.TreasuryStore.SeedBookLine(
            bankAccount.GlAccountId,
            new TreasuryBookLineData(
                JournalEntryLineId: 7001,
                JournalEntryId: 700,
                PostingDate: new DateOnly(2026, 12, 10),
                SignedAmount: 250.000m,
                ReferenceNo: "DEP-2026-01",
                Description: "Customer wire deposit",
                IsMatched: false));

        BankStatementImportResponse importedStatement;
        using (var importResponse = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/statements/import",
                   new ImportBankStatementRequest(
                       bankAccount.Id,
                       "STMT-2026-12",
                       new DateOnly(2026, 12, 1),
                       new DateOnly(2026, 12, 31),
                       0.000m,
                       250.000m,
                       "Date,Description,Reference,Debit,Credit,Balance\n2026-12-10,Customer wire deposit,DEP-2026-01,0.000,250.000,250.000",
                       null,
                       null,
                       "Reference",
                       null,
                       null,
                       "Balance"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, importResponse.StatusCode);
            importedStatement = await importResponse.Content.ReadFromJsonAsync<BankStatementImportResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Statement import response was empty.");
        }

        Assert.Equal(1, importedStatement.LineCount);
        var statementLine = Assert.Single(importedStatement.Lines);

        BankReconciliationResponse reconciliation;
        using (var startRec = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/reconciliations",
                   new StartBankReconciliationRequest(
                       bankAccount.Id,
                       importedStatement.Id,
                       new DateOnly(2026, 12, 31)),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, startRec.StatusCode);
            reconciliation = await startRec.Content.ReadFromJsonAsync<BankReconciliationResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Reconciliation response was empty.");
        }

        Assert.Equal("InProgress", reconciliation.Status);

        using (var getRec = await admin.GetAsync($"/api/v1/treasury/reconciliations/{reconciliation.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getRec.StatusCode);
            var fetched = await getRec.Content.ReadFromJsonAsync<BankReconciliationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(fetched);
            Assert.Equal(reconciliation.Id, fetched.Id);
        }

        using (var suggestionsResponse = await admin.GetAsync(
                   $"/api/v1/treasury/reconciliations/{reconciliation.Id}/suggestions",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, suggestionsResponse.StatusCode);
            var suggestions = await suggestionsResponse.Content
                .ReadFromJsonAsync<BankReconciliationMatchSuggestionResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(suggestions);
            var suggestion = Assert.Single(suggestions);
            Assert.Equal(statementLine.Id, suggestion.BankStatementLineId);
            Assert.Contains(7001L, suggestion.JournalEntryLineIds);
        }

        using (var matchResponse = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/reconciliations/{reconciliation.Id}/matches",
                   new ManualReconciliationMatchRequest(
                       statementLine.Id,
                       [7001L],
                       "Exact wire match"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, matchResponse.StatusCode);
            reconciliation = await matchResponse.Content.ReadFromJsonAsync<BankReconciliationResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Matched reconciliation response was empty.");
        }

        Assert.Equal(1, reconciliation.MatchedCount);
        Assert.Equal(0, reconciliation.UnmatchedStatementLineCount);

        using (var finalizeResponse = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/reconciliations/{reconciliation.Id}/finalize",
                   new FinalizeBankReconciliationRequest(reconciliation.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, finalizeResponse.StatusCode);
            reconciliation = await finalizeResponse.Content.ReadFromJsonAsync<BankReconciliationResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Finalized reconciliation response was empty.");
        }

        Assert.Equal("Finalized", reconciliation.Status);
        Assert.Equal(0m, reconciliation.Difference);

        TreasuryTransferResponse transfer;
        using (var transferResponse = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/transfers",
                   new PostTreasuryTransferRequest(
                       Guid.NewGuid(),
                       bankAccount.Id,
                       cashboxAccount.Id,
                       new DateOnly(2026, 12, 20),
                       100.000m,
                       1m,
                       "Cashbox funding transfer"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, transferResponse.StatusCode);
            transfer = await transferResponse.Content.ReadFromJsonAsync<TreasuryTransferResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Transfer response was empty.");
        }

        Assert.Equal("Posted", transfer.Status);
        Assert.Equal(100.000m, transfer.BaseAmount);

        using (var cashPositionResponse = await admin.GetAsync(
                   "/api/v1/treasury/cash-position?asOfDate=2026-12-31",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, cashPositionResponse.StatusCode);
            var position = await cashPositionResponse.Content.ReadFromJsonAsync<TreasuryCashPositionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(position);
            Assert.Equal("JOD", position.BaseCurrencyCode);
            Assert.Equal(2, position.Accounts.Count);
            Assert.Equal(250.000m, position.TotalBaseCurrencyBalance);
            Assert.NotEmpty(position.ForecastBuckets);
        }

        // Reverse finalized reconciliation -> Reversed, then second reversal -> 409 Conflict
        using (var reverseRecResponse = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/reconciliations/{reconciliation.Id}/reverse",
                   new ReverseBankReconciliationRequest("Incorrect statement date", reconciliation.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reverseRecResponse.StatusCode);
            reconciliation = await reverseRecResponse.Content.ReadFromJsonAsync<BankReconciliationResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Reversed reconciliation response was empty.");
        }

        Assert.Equal("Reversed", reconciliation.Status);

        using (var reverseAgain = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/reconciliations/{reconciliation.Id}/reverse",
                   new ReverseBankReconciliationRequest("Second attempt", reconciliation.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(
                reverseAgain,
                HttpStatusCode.Conflict,
                TreasuryService.ReconciliationStatusConflictErrorCode,
                cancellationToken);
        }

        // Reverse transfer -> Reversed
        using (var reverseTransferResponse = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/transfers/{transfer.Id}/reverse",
                   new ReverseTreasuryDocumentRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 12, 21),
                       "Duplicate funding transfer",
                       transfer.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reverseTransferResponse.StatusCode);
            var reversedTransfer = await reverseTransferResponse.Content.ReadFromJsonAsync<TreasuryTransferResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversedTransfer);
            Assert.Equal("Reversed", reversedTransfer.Status);
        }

        // Missing transfer reversal -> 404 NotFound
        using (var missingTransferReverse = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/transfers/99999/reverse",
                   new ReverseTreasuryDocumentRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 12, 21),
                       "Not found",
                       transfer.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(
                missingTransferReverse,
                HttpStatusCode.NotFound,
                "TREASURY_RESOURCE_NOT_FOUND",
                cancellationToken);
        }
    }

    [Fact]
    public async Task ChequesAdjustmentsAndInvalidEnumBranchesWorkEndToEnd()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TreasuryTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "treasury-admin", "Treasury-Admin-2026!", cancellationToken);

        // Invalid account kind -> 400 BadRequest
        using (var badKind = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/accounts",
                   new CreateTreasuryAccountRequest(
                       "BAD-01",
                       "Invalid Kind",
                       "CryptoWallet",
                       1010,
                       "JOD",
                       null,
                       null,
                       null,
                       0m,
                       0m,
                       null),
                   cancellationToken))
        {
            await AssertProblemAsync(badKind, HttpStatusCode.BadRequest, "TREASURY_INVALID_ACCOUNT_KIND", cancellationToken);
        }

        TreasuryAccountResponse bankAccount;
        using (var createBank = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/accounts",
                   new CreateTreasuryAccountRequest(
                       "BANK-CHQ",
                       "Cheque Clearing Bank",
                       "BankAccount",
                       1010,
                       "JOD",
                       "Arab Bank",
                       "JO94CBJO0010000000000131000302",
                       "ARABJOAX",
                       0m,
                       0m,
                       null),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createBank.StatusCode);
            bankAccount = await createBank.Content.ReadFromJsonAsync<TreasuryAccountResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Bank account response was empty.");
        }

        // Invalid cheque direction -> 400 BadRequest
        using (var badDir = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/cheques",
                   new RegisterChequeRequest(
                       bankAccount.Id,
                       "Inbound",
                       "CHQ-BAD",
                       null,
                       null,
                       new DateOnly(2026, 12, 10),
                       new DateOnly(2026, 12, 20),
                       150.000m,
                       "JOD"),
                   cancellationToken))
        {
            await AssertProblemAsync(badDir, HttpStatusCode.BadRequest, "TREASURY_INVALID_CHEQUE_DIRECTION", cancellationToken);
        }

        // Register received cheque
        ChequeResponse cheque;
        using (var regResp = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/cheques",
                   new RegisterChequeRequest(
                       bankAccount.Id,
                       "Received",
                       "CHQ-2026-001",
                       null,
                       null,
                       new DateOnly(2026, 12, 10),
                       new DateOnly(2026, 12, 20),
                       150.000m,
                       "JOD"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, regResp.StatusCode);
            cheque = await regResp.Content.ReadFromJsonAsync<ChequeResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Cheque response was empty.");
        }

        Assert.Equal("Registered", cheque.Status);

        // List cheques with filters and invalid status
        using (var listResp = await admin.GetAsync(
                   $"/api/v1/treasury/cheques?treasuryAccountId={bankAccount.Id}&status=Registered",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var cheques = await listResp.Content.ReadFromJsonAsync<ChequeResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(cheques);
            Assert.Single(cheques);
        }

        using (var badChequeFilter = await admin.GetAsync("/api/v1/treasury/cheques?status=Unknown", cancellationToken))
        {
            await AssertProblemAsync(badChequeFilter, HttpStatusCode.BadRequest, "TREASURY_INVALID_CHEQUE_STATUS", cancellationToken);
        }

        // Invalid transition target status -> 400 BadRequest
        using (var badTarget = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/cheques/{cheque.Id}/transition",
                   new TransitionChequeRequest(
                       Guid.NewGuid(),
                       "NotAStatus",
                       new DateOnly(2026, 12, 12),
                       null,
                       null,
                       null,
                       cheque.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(badTarget, HttpStatusCode.BadRequest, "TREASURY_INVALID_CHEQUE_STATUS", cancellationToken);
        }

        // Transition Registered -> Deposited -> Cleared
        using (var depositResp = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/cheques/{cheque.Id}/transition",
                   new TransitionChequeRequest(
                       Guid.NewGuid(),
                       "Deposited",
                       new DateOnly(2026, 12, 15),
                       null,
                       null,
                       null,
                       cheque.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, depositResp.StatusCode);
            cheque = await depositResp.Content.ReadFromJsonAsync<ChequeResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Deposited cheque response was empty.");
        }

        Assert.Equal("Deposited", cheque.Status);

        using (var clearResp = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/cheques/{cheque.Id}/transition",
                   new TransitionChequeRequest(
                       Guid.NewGuid(),
                       "Cleared",
                       new DateOnly(2026, 12, 20),
                       5010,
                       null,
                       null,
                       cheque.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, clearResp.StatusCode);
            cheque = await clearResp.Content.ReadFromJsonAsync<ChequeResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Cleared cheque response was empty.");
        }

        Assert.Equal("Cleared", cheque.Status);
        Assert.NotNull(cheque.ClearingJournalEntryId);

        // Missing cheque transition -> 422 UnprocessableEntity
        using (var missingCheque = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/cheques/99999/transition",
                   new TransitionChequeRequest(
                       Guid.NewGuid(),
                       "Deposited",
                       new DateOnly(2026, 12, 15),
                       null,
                       null,
                       null,
                       cheque.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(missingCheque, HttpStatusCode.UnprocessableEntity, TreasuryService.ChequeNotFoundErrorCode, cancellationToken);
        }

        // Post adjustment: invalid kind -> 400 BadRequest
        using (var badAdjKind = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/adjustments",
                   new PostTreasuryAdjustmentRequest(
                       Guid.NewGuid(),
                       bankAccount.Id,
                       5010,
                       "InvalidKind",
                       new DateOnly(2026, 12, 22),
                       15.000m,
                       1m,
                       "Invalid kind test"),
                   cancellationToken))
        {
            await AssertProblemAsync(badAdjKind, HttpStatusCode.BadRequest, "TREASURY_INVALID_ADJUSTMENT_KIND", cancellationToken);
        }

        // Post BankCharge adjustment -> 200 OK
        TreasuryAdjustmentResponse adjustment;
        using (var adjResp = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/adjustments",
                   new PostTreasuryAdjustmentRequest(
                       Guid.NewGuid(),
                       bankAccount.Id,
                       5010,
                       "BankCharge",
                       new DateOnly(2026, 12, 22),
                       15.000m,
                       1m,
                       "Monthly wire fee"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, adjResp.StatusCode);
            adjustment = await adjResp.Content.ReadFromJsonAsync<TreasuryAdjustmentResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Adjustment response was empty.");
        }

        Assert.Equal("Posted", adjustment.Status);
        Assert.Equal("BankCharge", adjustment.Kind);
        Assert.Equal(15.000m, adjustment.BaseAmount);

        // Reverse adjustment -> 200 OK
        using (var revAdjResp = await admin.PostAsJsonAsync(
                   $"/api/v1/treasury/adjustments/{adjustment.Id}/reverse",
                   new ReverseTreasuryDocumentRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 12, 23),
                       "Bank waived monthly fee",
                       adjustment.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revAdjResp.StatusCode);
            var reversedAdj = await revAdjResp.Content.ReadFromJsonAsync<TreasuryAdjustmentResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversedAdj);
            Assert.Equal("Reversed", reversedAdj.Status);
        }

        // Reverse non-existent adjustment -> 404 NotFound
        using (var missingAdj = await admin.PostAsJsonAsync(
                   "/api/v1/treasury/adjustments/99999/reverse",
                   new ReverseTreasuryDocumentRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 12, 23),
                       "Not found",
                       adjustment.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(missingAdj, HttpStatusCode.NotFound, "TREASURY_RESOURCE_NOT_FOUND", cancellationToken);
        }
    }

    private static async Task<HttpClient> AuthenticatedAsync(
        TreasuryTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "integration-test"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.AccessToken);
        return client;
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        Assert.Equal(expectedCode, document.RootElement.GetProperty("code").GetString());
    }

    private sealed class TreasuryTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;

        public TreasuryTestWebApplicationFactory(bool maintenanceModeEnabled = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            var passwordHasher = new AspNetPasswordHashService();
            IdentityStore = new TreasuryTestSecurityIdentityStore(Store, passwordHasher);
        }

        public TreasuryTestSecurityIdentityStore IdentityStore { get; }

        public InMemoryTreasuryStore TreasuryStore { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserIdentityStore>();
                services.AddSingleton<IUserIdentityStore>(IdentityStore);
                services.RemoveAll<ITreasuryStore>();
                services.AddSingleton<ITreasuryStore>(TreasuryStore);
                services.RemoveAll<IWorkflowStore>();
                services.AddSingleton<IWorkflowStore>(new NoWorkflowPolicyStore());

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class TreasuryTestSecurityIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public TreasuryTestSecurityIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [301] = new(
                    301,
                    1,
                    "treasury-admin",
                    "Treasury Administrator",
                    passwordHasher.HashPassword("Treasury-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.TreasuryView,
                        PermissionKeys.TreasuryManage,
                        PermissionKeys.TreasuryReconcile,
                        PermissionKeys.TreasuryPost
                    ])
            };
        }

        public Task<SecurityUser?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
        {
            var local = _users.Values.SingleOrDefault(
                user => string.Equals(user.Username, username, StringComparison.Ordinal));
            return local is not null
                ? Task.FromResult<SecurityUser?>(local)
                : _inner.FindByUsernameAsync(username, cancellationToken);
        }

        public Task<SecurityUser?> FindByIdAsync(long userId, CancellationToken cancellationToken) =>
            _users.TryGetValue(userId, out var user)
                ? Task.FromResult<SecurityUser?>(user)
                : _inner.FindByIdAsync(userId, cancellationToken);

        public Task<AuthenticationFailureState> RecordFailedLoginAsync(
            long userId,
            int maxFailedAccessAttempts,
            TimeSpan lockoutDuration,
            DateTime nowUtc,
            CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.FromResult(new AuthenticationFailureState(1, null, false))
                : _inner.RecordFailedLoginAsync(userId, maxFailedAccessAttempts, lockoutDuration, nowUtc, cancellationToken);

        public Task RecordSuccessfulLoginAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.CompletedTask
                : _inner.RecordSuccessfulLoginAsync(userId, nowUtc, cancellationToken);

        public Task UpdatePasswordHashAsync(long userId, string passwordHash, CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.CompletedTask
                : _inner.UpdatePasswordHashAsync(userId, passwordHash, cancellationToken);

        public Task WriteSecurityAuditAsync(SecurityAuditEntry auditEntry, CancellationToken cancellationToken) =>
            _inner.WriteSecurityAuditAsync(auditEntry, cancellationToken);
    }

    private sealed class InMemoryTreasuryStore : ITreasuryStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<long, TreasuryGlAccountInfo> _glAccounts = new()
        {
            [1010] = new(1010, "1010", "Main Operating Bank", true, true, false, false, true, false),
            [1020] = new(1020, "1020", "Main Cashbox", true, true, false, false, false, true),
            [5010] = new(5010, "5010", "Bank Charges Expense", true, true, false, false, false, false)
        };
        private readonly Dictionary<long, TreasuryAccountRecord> _accounts = [];
        private readonly Dictionary<long, BankStatementImportRecord> _statements = [];
        private readonly Dictionary<long, List<BankStatementLineRecord>> _statementLines = [];
        private readonly Dictionary<long, BankReconciliationRecord> _reconciliations = [];
        private readonly Dictionary<long, List<BankReconciliationMatchRecord>> _reconciliationMatches = [];
        private readonly Dictionary<long, List<TreasuryBookLineData>> _bookLinesByGl = [];
        private readonly Dictionary<long, ChequeRegisterRecord> _cheques = [];
        private readonly Dictionary<long, TreasuryTransferRecord> _transfers = [];
        private readonly Dictionary<long, TreasuryAdjustmentRecord> _adjustments = [];

        private long _nextAccountId = 10;
        private long _nextStatementId = 100;
        private long _nextStatementLineId = 1000;
        private long _nextReconciliationId = 200;
        private long _nextMatchId = 2000;
        private long _nextChequeId = 300;
        private long _nextTransferId = 400;
        private long _nextAdjustmentId = 500;
        private long _nextJournalId = 9000;
        private long _rowVersionCounter = 1;

        public void SeedBookLine(long glAccountId, TreasuryBookLineData line)
        {
            lock (_gate)
            {
                if (!_bookLinesByGl.TryGetValue(glAccountId, out var list))
                {
                    list = [];
                    _bookLinesByGl[glAccountId] = list;
                }

                list.Add(line);
            }
        }

        public Task<TreasuryCompanyContext?> GetCompanyContextAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<TreasuryCompanyContext?>(
                companyId == 1 ? new TreasuryCompanyContext(1, "JOD", 3) : null);

        public Task<TreasuryCurrencyInfo?> GetCurrencyAsync(
            long companyId,
            string currencyCode,
            CancellationToken cancellationToken)
        {
            if (companyId != 1)
            {
                return Task.FromResult<TreasuryCurrencyInfo?>(null);
            }

            return currencyCode.ToUpperInvariant() switch
            {
                "JOD" => Task.FromResult<TreasuryCurrencyInfo?>(new TreasuryCurrencyInfo("JOD", 3, true)),
                "USD" => Task.FromResult<TreasuryCurrencyInfo?>(new TreasuryCurrencyInfo("USD", 2, true)),
                _ => Task.FromResult<TreasuryCurrencyInfo?>(null)
            };
        }

        public Task<decimal?> GetActiveExchangeRateAsync(
            long companyId,
            string transactionCurrencyCode,
            string baseCurrencyCode,
            DateOnly effectiveDate,
            CancellationToken cancellationToken) =>
            Task.FromResult<decimal?>(null);

        public Task<TreasuryGlAccountInfo?> GetGlAccountAsync(
            long companyId,
            long glAccountId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(companyId == 1 ? _glAccounts.GetValueOrDefault(glAccountId) : null);
            }
        }

        public Task<TreasuryAccountRecord?> GetTreasuryAccountByIdAsync(
            long companyId,
            long treasuryAccountId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var found = _accounts.Values.SingleOrDefault(
                    a => a.CompanyId == companyId && a.Id == treasuryAccountId);
                return Task.FromResult(found);
            }
        }

        public Task<TreasuryAccountRecord?> GetTreasuryAccountByGlAccountIdAsync(
            long companyId,
            long glAccountId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var found = _accounts.Values.SingleOrDefault(
                    a => a.CompanyId == companyId && a.GlAccountId == glAccountId);
                return Task.FromResult(found);
            }
        }

        public Task<IReadOnlyList<TreasuryAccountRecord>> ListTreasuryAccountsAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<TreasuryAccountRecord> result = _accounts.Values
                    .Where(a => a.CompanyId == companyId)
                    .OrderBy(a => a.Id)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<TreasuryAccountRecord> CreateTreasuryAccountAsync(
            TreasuryAccountRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = ++_nextAccountId;
                record.RowVersion = NextRowVersion();
                _accounts[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<DateOnly?> GetLastFinalizedStatementEndDateAsync(
            long companyId,
            long treasuryAccountId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var last = _reconciliations.Values
                    .Where(r => r.CompanyId == companyId &&
                                r.TreasuryAccountId == treasuryAccountId &&
                                r.Status == (int)BankReconciliationStatus.Finalized)
                    .Select(r => _statements[r.BankStatementImportId].StatementEndDate)
                    .OrderDescending()
                    .FirstOrDefault();
                return Task.FromResult<DateOnly?>(last == default ? null : last);
            }
        }

        public Task<IReadOnlyList<string>> GetStatementFingerprintsAsync(
            long companyId,
            long treasuryAccountId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<string> result = _statements.Values
                    .Where(s => s.CompanyId == companyId && s.TreasuryAccountId == treasuryAccountId)
                    .Select(s => s.FingerprintSha256)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<(BankStatementImportRecord Import, IReadOnlyList<BankStatementLineRecord> Lines)> ImportBankStatementAsync(
            BankStatementImportRecord importRecord,
            IReadOnlyList<BankStatementLineRecord> lines,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                importRecord.Id = ++_nextStatementId;
                importRecord.RowVersion = NextRowVersion();
                _statements[importRecord.Id] = importRecord;

                var savedLines = new List<BankStatementLineRecord>(lines.Count);
                foreach (var line in lines)
                {
                    line.Id = ++_nextStatementLineId;
                    line.BankStatementImportId = importRecord.Id;
                    line.RowVersion = NextRowVersion();
                    savedLines.Add(line);
                }

                _statementLines[importRecord.Id] = savedLines;
                return Task.FromResult<(BankStatementImportRecord, IReadOnlyList<BankStatementLineRecord>)>(
                    (importRecord, savedLines.ToArray()));
            }
        }

        public Task<BankStatementImportRecord?> GetBankStatementImportAsync(
            long companyId,
            long importId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var found = _statements.Values.SingleOrDefault(
                    s => s.CompanyId == companyId && s.Id == importId);
                return Task.FromResult(found);
            }
        }

        public Task<BankReconciliationRecord> StartReconciliationAsync(
            BankReconciliationRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = ++_nextReconciliationId;
                record.RowVersion = NextRowVersion();
                _reconciliations[record.Id] = record;
                _reconciliationMatches[record.Id] = [];
                return Task.FromResult(record);
            }
        }

        public Task<TreasuryReconciliationBundle?> GetReconciliationBundleAsync(
            long companyId,
            long reconciliationId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_reconciliations.TryGetValue(reconciliationId, out var rec) || rec.CompanyId != companyId)
                {
                    return Task.FromResult<TreasuryReconciliationBundle?>(null);
                }

                return Task.FromResult<TreasuryReconciliationBundle?>(BuildBundle(rec));
            }
        }

        public Task<IReadOnlyList<TreasuryBookLineData>> GetBookLinesForReconciliationAsync(
            long companyId,
            long glAccountId,
            DateOnly upToDate,
            string accountCurrencyCode,
            string baseCurrencyCode,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var matchedBookIds = _reconciliationMatches.Values
                    .SelectMany(list => list)
                    .Select(m => m.JournalEntryLineId)
                    .ToHashSet();

                var lines = _bookLinesByGl.TryGetValue(glAccountId, out var list)
                    ? list
                        .Where(l => l.PostingDate <= upToDate)
                        .Select(l => l with { IsMatched = l.IsMatched || matchedBookIds.Contains(l.JournalEntryLineId) })
                        .ToArray()
                    : [];

                return Task.FromResult<IReadOnlyList<TreasuryBookLineData>>(lines);
            }
        }

        public Task<decimal> GetGlBookBalanceAsync(
            long companyId,
            long glAccountId,
            DateOnly upToDate,
            string accountCurrencyCode,
            string baseCurrencyCode,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var balance = _bookLinesByGl.TryGetValue(glAccountId, out var list)
                    ? list.Where(l => l.PostingDate <= upToDate).Sum(l => l.SignedAmount)
                    : 0m;
                return Task.FromResult(balance);
            }
        }

        public Task<TreasuryReconciliationBundle> ApplyManualMatchAsync(
            long companyId,
            long reconciliationId,
            long statementLineId,
            IReadOnlyList<BankReconciliationMatchRecord> matches,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken,
            Guid? commandId = null,
            byte[]? expectedRowVersion = null)
        {
            lock (_gate)
            {
                var rec = _reconciliations[reconciliationId];
                var matchList = _reconciliationMatches[reconciliationId];
                foreach (var match in matches)
                {
                    match.Id = ++_nextMatchId;
                    matchList.Add(match);
                }

                var stmtLine = _statementLines[rec.BankStatementImportId].Single(l => l.Id == statementLineId);
                stmtLine.Status = (int)BankStatementLineStatus.Matched;
                rec.RowVersion = NextRowVersion();
                return Task.FromResult(BuildBundle(rec));
            }
        }

        public Task<TreasuryReconciliationBundle> FinalizeReconciliationAsync(
            long companyId,
            long reconciliationId,
            decimal bookBalance,
            decimal statementClosingBalance,
            decimal outstandingDepositsTotal,
            decimal unpresentedChequesTotal,
            decimal difference,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset finalizedAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            Guid? commandId = null)
        {
            lock (_gate)
            {
                var rec = _reconciliations[reconciliationId];
                rec.BookBalance = bookBalance;
                rec.StatementClosingBalance = statementClosingBalance;
                rec.OutstandingDepositsTotal = outstandingDepositsTotal;
                rec.UnpresentedChequesTotal = unpresentedChequesTotal;
                rec.Difference = difference;
                rec.Status = (int)BankReconciliationStatus.Finalized;
                rec.FinalizedAtUtc = finalizedAtUtc;
                rec.FinalizedByUserId = userId;
                rec.RowVersion = NextRowVersion();
                return Task.FromResult(BuildBundle(rec));
            }
        }

        public Task<TreasuryReconciliationBundle> ReverseReconciliationAsync(
            long companyId,
            long reconciliationId,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset reversedAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            Guid? commandId = null)
        {
            lock (_gate)
            {
                var rec = _reconciliations[reconciliationId];
                rec.Status = (int)BankReconciliationStatus.Reversed;
                rec.UpdatedAtUtc = reversedAtUtc;
                rec.RowVersion = NextRowVersion();
                return Task.FromResult(BuildBundle(rec));
            }
        }

        public Task<ChequeRegisterRecord> RegisterChequeAsync(
            ChequeRegisterRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = ++_nextChequeId;
                record.RowVersion = NextRowVersion();
                _cheques[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<ChequeRegisterRecord?> GetChequeByIdAsync(
            long companyId,
            long chequeId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var found = _cheques.Values.SingleOrDefault(
                    c => c.CompanyId == companyId && c.Id == chequeId);
                return Task.FromResult(found);
            }
        }

        public Task<IReadOnlyList<ChequeRegisterRecord>> ListChequesAsync(
            long companyId,
            long? treasuryAccountId,
            ChequeStatus? status,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IEnumerable<ChequeRegisterRecord> query = _cheques.Values.Where(c => c.CompanyId == companyId);
                if (treasuryAccountId.HasValue)
                {
                    query = query.Where(c => c.TreasuryAccountId == treasuryAccountId.Value);
                }

                if (status.HasValue)
                {
                    var code = (int)status.Value;
                    query = query.Where(c => c.Status == code);
                }

                return Task.FromResult<IReadOnlyList<ChequeRegisterRecord>>(query.OrderBy(c => c.Id).ToArray());
            }
        }

        public Task<ChequeRegisterRecord> TransitionChequeAsync(
            long companyId,
            long chequeId,
            Guid commandId,
            ChequeStatus targetStatus,
            DateOnly actionDate,
            long? offsetAccountId,
            string? reason,
            string? replacementChequeNumber,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var cheque = _cheques[chequeId];
                cheque.Status = (int)targetStatus;
                cheque.BounceReason = targetStatus == ChequeStatus.Bounced ? reason : cheque.BounceReason;
                if (targetStatus == ChequeStatus.Cleared)
                {
                    cheque.ClearingJournalEntryId = ++_nextJournalId;
                }

                cheque.UpdatedAtUtc = occurredAtUtc;
                cheque.RowVersion = NextRowVersion();
                return Task.FromResult(cheque);
            }
        }

        public Task<TreasuryTransferRecord> PostTransferAsync(
            long companyId,
            Guid commandId,
            TreasuryAccountRecord sourceAccount,
            TreasuryAccountRecord destinationAccount,
            DateOnly transferDate,
            decimal sourceAmount,
            decimal destinationAmount,
            decimal exchangeRate,
            decimal baseAmount,
            string baseCurrencyCode,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            decimal? destinationExchangeRate = null,
            long? fxGainLossAccountId = null)
        {
            lock (_gate)
            {
                var id = ++_nextTransferId;
                var journalId = ++_nextJournalId;
                var transfer = new TreasuryTransferRecord
                {
                    Id = id,
                    CompanyId = companyId,
                    TransferNumber = string.Create(CultureInfo.InvariantCulture, $"TR-{id:D6}"),
                    SourceTreasuryAccountId = sourceAccount.Id,
                    DestinationTreasuryAccountId = destinationAccount.Id,
                    TransferDate = transferDate,
                    SourceAmount = sourceAmount,
                    SourceCurrencyCode = sourceAccount.CurrencyCode,
                    ExchangeRate = exchangeRate,
                    BaseAmount = baseAmount,
                    JournalEntryId = journalId,
                    Status = (int)TreasuryTransferStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    UpdatedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _transfers[id] = transfer;

                SeedBookLineInternal(
                    sourceAccount.GlAccountId,
                    new TreasuryBookLineData(
                        journalId * 10 + 1,
                        journalId,
                        transferDate,
                        -sourceAmount,
                        transfer.TransferNumber,
                        description,
                        false));
                SeedBookLineInternal(
                    destinationAccount.GlAccountId,
                    new TreasuryBookLineData(
                        journalId * 10 + 2,
                        journalId,
                        transferDate,
                        destinationAmount,
                        transfer.TransferNumber,
                        description,
                        false));

                return Task.FromResult(transfer);
            }
        }

        public Task<TreasuryTransferRecord> ReverseTransferAsync(
            long companyId,
            long transferId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_transfers.TryGetValue(transferId, out var transfer) || transfer.CompanyId != companyId)
                {
                    throw new KeyNotFoundException($"Treasury transfer {transferId} was not found.");
                }

                transfer.Status = (int)TreasuryTransferStatus.Reversed;
                transfer.UpdatedAtUtc = occurredAtUtc;
                transfer.RowVersion = NextRowVersion();
                return Task.FromResult(transfer);
            }
        }

        public Task<TreasuryAdjustmentRecord> PostAdjustmentAsync(
            long companyId,
            Guid commandId,
            TreasuryAccountRecord account,
            long offsetAccountId,
            TreasuryAdjustmentKind kind,
            DateOnly adjustmentDate,
            decimal amount,
            decimal exchangeRate,
            decimal baseAmount,
            string baseCurrencyCode,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var id = ++_nextAdjustmentId;
                var journalId = ++_nextJournalId;
                var adjustment = new TreasuryAdjustmentRecord
                {
                    Id = id,
                    CompanyId = companyId,
                    AdjustmentNumber = string.Create(CultureInfo.InvariantCulture, $"TADJ-{id:D6}"),
                    TreasuryAccountId = account.Id,
                    OffsetAccountId = offsetAccountId,
                    Kind = (int)kind,
                    AdjustmentDate = adjustmentDate,
                    Amount = amount,
                    CurrencyCode = account.CurrencyCode,
                    ExchangeRate = exchangeRate,
                    BaseAmount = baseAmount,
                    JournalEntryId = journalId,
                    Status = (int)TreasuryTransferStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    UpdatedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _adjustments[id] = adjustment;
                return Task.FromResult(adjustment);
            }
        }

        public Task<TreasuryAdjustmentRecord> ReverseAdjustmentAsync(
            long companyId,
            long adjustmentId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_adjustments.TryGetValue(adjustmentId, out var adjustment) || adjustment.CompanyId != companyId)
                {
                    throw new KeyNotFoundException($"Treasury adjustment {adjustmentId} was not found.");
                }

                adjustment.Status = (int)TreasuryTransferStatus.Reversed;
                adjustment.UpdatedAtUtc = occurredAtUtc;
                adjustment.RowVersion = NextRowVersion();
                return Task.FromResult(adjustment);
            }
        }

        public Task<TreasuryCashPositionData?> LoadCashPositionDataAsync(
            long companyId,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != 1)
                {
                    return Task.FromResult<TreasuryCashPositionData?>(null);
                }

                var accounts = _accounts.Values
                    .Where(a => a.CompanyId == companyId && a.IsActive)
                    .OrderBy(a => a.Id)
                    .Select(a =>
                    {
                        var bal = _bookLinesByGl.TryGetValue(a.GlAccountId, out var lines)
                            ? lines.Where(l => l.PostingDate <= asOfDate).Sum(l => l.SignedAmount)
                            : 0m;
                        return new TreasuryAccountBalanceData(a, bal);
                    })
                    .ToArray();

                var activeCheques = _cheques.Values
                    .Where(c => c.CompanyId == companyId &&
                                c.Status is (int)ChequeStatus.Registered or (int)ChequeStatus.Deposited)
                    .ToArray();

                var data = new TreasuryCashPositionData(
                    new TreasuryCompanyContext(1, "JOD", 3),
                    accounts,
                    activeCheques,
                    [],
                    new Dictionary<string, decimal>(StringComparer.Ordinal) { ["USD"] = 0.709m },
                    new Dictionary<string, byte>(StringComparer.Ordinal) { ["JOD"] = 3, ["USD"] = 2 });

                return Task.FromResult<TreasuryCashPositionData?>(data);
            }
        }

        private TreasuryReconciliationBundle BuildBundle(BankReconciliationRecord rec) =>
            new(
                rec,
                _accounts[rec.TreasuryAccountId],
                _statements[rec.BankStatementImportId],
                _statementLines[rec.BankStatementImportId].ToArray(),
                _reconciliationMatches[rec.Id].ToArray());

        private void SeedBookLineInternal(long glAccountId, TreasuryBookLineData line)
        {
            if (!_bookLinesByGl.TryGetValue(glAccountId, out var list))
            {
                list = [];
                _bookLinesByGl[glAccountId] = list;
            }

            list.Add(line);
        }

        private byte[] NextRowVersion() => BitConverter.GetBytes(++_rowVersionCounter);
    }
}
