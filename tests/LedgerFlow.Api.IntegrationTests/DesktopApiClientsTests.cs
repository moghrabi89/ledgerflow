using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class DesktopApiClientsTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(7L));

    [Fact]
    public async Task PurchasingApiClientCoversDocumentPostingReversalAgingAndExceptions()
    {
        var token = TestContext.Current.CancellationToken;
        var postCommandId = Guid.Parse("91000000-0000-4000-8000-000000000001");
        var reverseCommandId = Guid.Parse("91000000-0000-4000-8000-000000000002");
        var doc = new SupplierDocumentResponse(
            401, 20, "Invoice", "Credit", "SUP-1", "SUP-1", "FP",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
            null, null, 2100, "JOD", 116m, "Draft", null, RowVersion);
        var posted = new TaxDocumentPostResponse(
            901, "PI-2026-1", new DateOnly(2026, 12, 10), 116m, 116m, 100m, 16m, 116m, 1, 20,
            new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc));
        var reversed = new TaxDocumentReversalResponse(
            901, "PI-2026-1", 902, "RX-2026-1", new DateOnly(2026, 12, 11), 116m, 116m, 1, "Correction", 20,
            new DateTime(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc));
        var aging = new PayablesAgingResponse(
            new DateOnly(2026, 12, 15),
            new PayablesAgingTotalsResponse(100m, 0m, 0m, 0m, 0m, 100m),
            0m, 0m, 100m, 100m, 0m, true, []);

        var handler = new ScriptedHandler((message, call, _) => call switch
        {
            1 => JsonResponse(HttpStatusCode.OK, doc),
            2 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            3 => ProblemResponse(HttpStatusCode.Forbidden, """{"code":"PURCHASING_FORBIDDEN"}"""),
            4 => JsonResponse(HttpStatusCode.OK, posted),
            5 => throw new TaskCanceledException("Simulated purchasing post timeout."),
            6 => JsonResponse(HttpStatusCode.OK, new FinancialCommandOutcomeResponse(
                postCommandId, "PostSupplierDocument", "Succeeded", "SupplierDocument", 401,
                JsonSerializer.SerializeToElement(posted, WebJsonOptions), posted.PostedAtUtc)),
            7 => JsonResponse(HttpStatusCode.OK, reversed),
            8 => throw new HttpRequestException("Simulated purchasing reverse disconnect."),
            9 => JsonResponse(HttpStatusCode.OK, new FinancialCommandOutcomeResponse(
                reverseCommandId, "ReverseSupplierDocument", "Succeeded", "SupplierDocument", 401,
                JsonSerializer.SerializeToElement(reversed, WebJsonOptions), reversed.ReversedAtUtc)),
            10 => AssertPathAndRespond(message, "/api/v1/purchasing/payables/aging?asOfDate=2026-12-15", aging),
            11 => AssertPathAndRespond(message, "/api/v1/purchasing/payables/aging?asOfDate=2026-12-15&supplierPartyId=20", aging),
            12 => throw new HttpRequestException("Simulated mismatch."),
            13 => JsonResponse(HttpStatusCode.OK, new FinancialCommandOutcomeResponse(
                postCommandId, "OtherOp", "Succeeded", "Other", 401,
                JsonSerializer.SerializeToElement(posted, WebJsonOptions), posted.PostedAtUtc)),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });

        using var http = CreateHttpClient(handler);
        var client = new PurchasingApiClient(http);

        Assert.Equal(doc, await client.GetSupplierDocumentAsync(401, token));
        Assert.Null(await client.GetSupplierDocumentAsync(999, token));
        var forbidden = await Assert.ThrowsAsync<PurchasingApiException>(() => client.GetSupplierDocumentAsync(401, token));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("PURCHASING_FORBIDDEN", forbidden.ProblemCode);

        var postRequest = new PostSupplierDocumentRequest(postCommandId, new DateOnly(2026, 12, 10), RowVersion);
        Assert.Equal(posted, await client.PostSupplierDocumentAsync(401, postRequest, token));
        Assert.Equal(posted, await client.PostSupplierDocumentAsync(401, postRequest, token));

        var reverseRequest = new ReverseSupplierDocumentRequest(reverseCommandId, new DateOnly(2026, 12, 11), "Correction", RowVersion);
        Assert.Equal(reversed, await client.ReverseSupplierDocumentAsync(401, reverseRequest, token));
        Assert.Equal(reversed, await client.ReverseSupplierDocumentAsync(401, reverseRequest, token));

        Assert.Equal(aging.AsOfDate, (await client.GetPayablesAgingAsync(new DateOnly(2026, 12, 15), null, token)).AsOfDate);
        Assert.Equal(aging.AsOfDate, (await client.GetPayablesAgingAsync(new DateOnly(2026, 12, 15), 20, token)).AsOfDate);

        var unknown = await Assert.ThrowsAsync<PurchasingOutcomeUnknownException>(() => client.PostSupplierDocumentAsync(401, postRequest, token));
        Assert.Equal(postCommandId, unknown.CommandId);

        Assert.Null(new PurchasingApiException(HttpStatusCode.BadRequest, """{"title":"No code"}""").ProblemCode);
        Assert.Null(new PurchasingApiException(HttpStatusCode.InternalServerError, "not-json").ProblemCode);
    }

    [Fact]
    public async Task OrganizationalDimensionsApiClientCoversAllDimensionAndPolicyEndpoints()
    {
        var token = TestContext.Current.CancellationToken;
        var dim = new OrganizationalDimensionResponse(1, "CostCenter", "CC-1", "Ops", null, new DateOnly(2026, 1, 1), null, true, RowVersion);
        var pagedDims = new PagedOrganizationalDimensionResponse([dim], 1, 20, 1);
        var policy = new DimensionPolicyResponse(2, "Account", 10, null, "CostCenter", "Required", new DateOnly(2026, 1, 1), null, true, RowVersion);
        var pagedPolicies = new PagedDimensionPolicyResponse([policy], 1, 20, 1);
        var validation = new DimensionAssignmentValidationResponse(true, []);

        var handler = new ScriptedHandler((message, call, _) => call switch
        {
            1 => AssertPathAndRespond(message, "/api/v1/dimensions?type=CostCenter&activeOnly=true&page=1&pageSize=20&search=Ops&effectiveOn=2026-12-01", pagedDims),
            2 => AssertPathAndRespond(message, "/api/v1/dimensions?type=CostCenter&activeOnly=false&page=1&pageSize=20", pagedDims),
            3 => JsonResponse(HttpStatusCode.Created, dim),
            4 => JsonResponse(HttpStatusCode.OK, dim),
            5 => JsonResponse(HttpStatusCode.OK, dim with { IsActive = false }),
            6 => JsonResponse(HttpStatusCode.OK, dim),
            7 => AssertPathAndRespond(message, "/api/v1/dimension-policies?activeOnly=true&page=1&pageSize=20&dimensionType=CostCenter&effectiveOn=2026-12-01", pagedPolicies),
            8 => AssertPathAndRespond(message, "/api/v1/dimension-policies?activeOnly=false&page=1&pageSize=20", pagedPolicies),
            9 => JsonResponse(HttpStatusCode.Created, policy),
            10 => JsonResponse(HttpStatusCode.OK, policy),
            11 => JsonResponse(HttpStatusCode.OK, policy with { IsActive = false }),
            12 => JsonResponse(HttpStatusCode.OK, policy),
            13 => JsonResponse(HttpStatusCode.OK, validation),
            14 => ProblemResponse(HttpStatusCode.Conflict, """{"code":"DIM_CONFLICT"}"""),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });

        using var http = CreateHttpClient(handler);
        var client = new OrganizationalDimensionsApiClient(http);
        client.SetAccessToken("jwt-token");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);

        Assert.Equal(1, (await client.SearchAsync("CostCenter", "Ops", true, new DateOnly(2026, 12, 1), 1, 20, token)).TotalCount);
        Assert.Equal(1, (await client.SearchAsync("CostCenter", null, false, null, 1, 20, token)).TotalCount);
        Assert.Equal(dim, await client.CreateAsync(new CreateOrganizationalDimensionRequest("CostCenter", "CC-1", "Ops", null, new DateOnly(2026, 1, 1), null), token));
        Assert.Equal(dim, await client.UpdateAsync("CostCenter", 1, new UpdateOrganizationalDimensionRequest("CostCenter", "CC-1", "Ops", null, new DateOnly(2026, 1, 1), null, RowVersion), token));
        Assert.False((await client.DeactivateAsync("CostCenter", 1, RowVersion, token)).IsActive);
        Assert.True((await client.ReactivateAsync("CostCenter", 1, RowVersion, token)).IsActive);

        Assert.Equal(1, (await client.SearchPoliciesAsync("CostCenter", true, new DateOnly(2026, 12, 1), 1, 20, token)).TotalCount);
        Assert.Equal(1, (await client.SearchPoliciesAsync(null, false, null, 1, 20, token)).TotalCount);
        Assert.Equal(policy, await client.CreatePolicyAsync(new CreateDimensionPolicyRequest("Account", 10, null, "CostCenter", "Required", new DateOnly(2026, 1, 1), null), token));
        Assert.Equal(policy, await client.UpdatePolicyAsync(2, new UpdateDimensionPolicyRequest("Account", 10, null, "CostCenter", "Required", new DateOnly(2026, 1, 1), null, RowVersion), token));
        Assert.False((await client.DeactivatePolicyAsync(2, RowVersion, token)).IsActive);
        Assert.True((await client.ReactivatePolicyAsync(2, RowVersion, token)).IsActive);
        Assert.True((await client.ValidateAssignmentAsync(new DimensionAssignmentValidationRequest(10, "Journal", new DateOnly(2026, 12, 1), new DimensionAssignmentRequest(1, null, null, null, null)), token)).IsValid);

        var ex = await Assert.ThrowsAsync<OrganizationalDimensionApiException>(() => client.DeactivatePolicyAsync(2, RowVersion, token));
        Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
        Assert.Contains("DIM_CONFLICT", ex.ResponseBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TaxAdministrationApiClientCoversPeriodsActivationSubledgerReversalAndReconciliation()
    {
        var token = TestContext.Current.CancellationToken;
        var commandId = Guid.Parse("92000000-0000-4000-8000-000000000001");
        var period = new TaxPeriodResponse(1, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), "Open", null, null, null, RowVersion);
        var activation = new TaxActivationResponse(true, "REF-1", new DateOnly(2026, 1, 1), "REV-1", new DateOnly(2027, 1, 1), 1, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), RowVersion);
        var subledger = new TaxSubledgerResponse(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), "JOD", 16m, 0m, 0m, 16m, [], []);
        var reconciliation = new TaxReconciliationResponse(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), true, []);
        var reversed = new TaxDocumentReversalResponse(10, "TX-1", 11, "RX-1", new DateOnly(2026, 1, 15), 116m, 116m, 1, "Correction", 1, new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc));

        var handler = new ScriptedHandler((message, call, _) => call switch
        {
            1 => JsonResponse(HttpStatusCode.OK, new[] { period }),
            2 => JsonResponse(HttpStatusCode.Created, period),
            3 => JsonResponse(HttpStatusCode.OK, period with { Status = "Filed" }),
            4 => JsonResponse(HttpStatusCode.OK, activation),
            5 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            6 => JsonResponse(HttpStatusCode.OK, activation),
            7 => AssertPathAndRespond(message, "/api/v1/tax/subledger?fromDate=2026-01-01&toDate=2026-01-31", subledger),
            8 => JsonResponse(HttpStatusCode.OK, reversed),
            9 => throw new TaskCanceledException("Simulated tax reversal timeout."),
            10 => JsonResponse(HttpStatusCode.OK, new FinancialCommandOutcomeResponse(
                commandId, "ReverseTaxDocument", "Succeeded", "JournalEntry", 10,
                JsonSerializer.SerializeToElement(reversed, WebJsonOptions), reversed.ReversedAtUtc)),
            11 => AssertPathAndRespond(message, "/api/v1/tax/reconciliation?fromDate=2026-01-01&toDate=2026-01-31", reconciliation),
            12 => ProblemResponse(HttpStatusCode.Conflict, """{"code":"TAX_PERIOD_LOCKED"}"""),
            13 => throw new HttpRequestException("Simulated tax mismatch."),
            14 => JsonResponse(HttpStatusCode.OK, new FinancialCommandOutcomeResponse(
                commandId, "WrongOp", "Succeeded", "Other", 10,
                JsonSerializer.SerializeToElement(reversed, WebJsonOptions), reversed.ReversedAtUtc)),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });

        using var http = CreateHttpClient(handler);
        var client = new TaxAdministrationApiClient(http);

        Assert.Single(await client.ListPeriodsAsync(token));
        Assert.Equal(period, await client.CreatePeriodAsync(new CreateTaxPeriodRequest(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)), token));
        Assert.Equal("Filed", (await client.ChangePeriodStatusAsync(1, new ChangeTaxPeriodStatusRequest("Filed", RowVersion, "Filed"), token)).Status);
        Assert.Equal(activation, await client.GetActivationAsync(token));
        Assert.Null(await client.GetActivationAsync(token));
        Assert.Equal(activation, await client.SetActivationAsync(new SetTaxActivationRequest(true, "REF-1", new DateOnly(2026, 1, 1), "REV-1", new DateOnly(2027, 1, 1), RowVersion, "Enable"), token));
        Assert.Equal(16m, (await client.GetSubledgerAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), token)).NetTaxPayable);

        var revReq = new ReverseTaxDocumentRequest(commandId, new DateOnly(2026, 1, 15), "Correction");
        Assert.Equal(reversed, await client.ReverseDocumentAsync(10, revReq, token));
        Assert.Equal(reversed, await client.ReverseDocumentAsync(10, revReq, token));
        Assert.True((await client.GetReconciliationAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), token)).IsBalanced);

        var apiEx = await Assert.ThrowsAsync<TaxAdministrationApiException>(() => client.ListPeriodsAsync(token));
        Assert.Equal(HttpStatusCode.Conflict, apiEx.StatusCode);
        Assert.Equal("TAX_PERIOD_LOCKED", apiEx.ProblemCode);

        var unknown = await Assert.ThrowsAsync<TaxAdministrationOutcomeUnknownException>(() => client.ReverseDocumentAsync(10, revReq, token));
        Assert.Equal(commandId, unknown.CommandId);

        Assert.Null(new TaxAdministrationApiException(HttpStatusCode.BadRequest, """{"title":"No code"}""").ProblemCode);
        Assert.Null(new TaxAdministrationApiException(HttpStatusCode.BadRequest, "bad-json").ProblemCode);
    }

    [Fact]
    public async Task FxAdministrationApiClientCoversCurrenciesRatesRevaluationsAndReversal()
    {
        var token = TestContext.Current.CancellationToken;
        var commandId = Guid.Parse("93000000-0000-4000-8000-000000000001");
        var currency = new CurrencyResponse("USD", 2, true, RowVersion);
        var rate = new ExchangeRateResponse(1, "USD", "JOD", 0.709m, new DateOnly(2026, 12, 1), "CentralBank", "CBJ-1", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), RowVersion);
        var page = new FxRevaluationPageResponse([], null);
        var mutation = new FxRevaluationMutationResponse(5, "FX-2026-12", "Reversed", 10, "FX-1", 11, "RX-1", new DateOnly(2026, 12, 31), 10m, 10m, RowVersion);

        var handler = new ScriptedHandler((_, call, _) => call switch
        {
            1 => JsonResponse(HttpStatusCode.OK, new[] { currency }),
            2 => JsonResponse(HttpStatusCode.Created, currency),
            3 => JsonResponse(HttpStatusCode.OK, currency with { IsActive = false }),
            4 => JsonResponse(HttpStatusCode.OK, new[] { rate }),
            5 => JsonResponse(HttpStatusCode.Created, rate),
            6 => JsonResponse(HttpStatusCode.OK, page),
            7 => JsonResponse(HttpStatusCode.OK, mutation),
            8 => throw new TaskCanceledException("Simulated FX reversal timeout."),
            9 => JsonResponse(HttpStatusCode.OK, new FinancialCommandOutcomeResponse(
                commandId, "ReverseFxRevaluation", "Succeeded", "FxRevaluationRun", 5,
                JsonSerializer.SerializeToElement(mutation, WebJsonOptions), new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc))),
            10 => ProblemResponse(HttpStatusCode.BadRequest, """{"code":"FX_INVALID"}"""),
            11 => throw new HttpRequestException("Simulated FX mismatch."),
            12 => JsonResponse(HttpStatusCode.OK, new FinancialCommandOutcomeResponse(
                commandId, "WrongOp", "Succeeded", "Other", 5,
                JsonSerializer.SerializeToElement(mutation, WebJsonOptions), new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc))),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });

        using var http = CreateHttpClient(handler);
        var client = new FxAdministrationApiClient(http);
        client.SetAccessToken("fx-token");

        Assert.Single(await client.ListCurrenciesAsync(token));
        Assert.Equal(currency, await client.CreateCurrencyAsync(new CreateCurrencyRequest("USD", 2), token));
        Assert.False((await client.SetCurrencyStateAsync("USD", new SetCurrencyStateRequest(false, RowVersion), token)).IsActive);
        Assert.Single(await client.ListExchangeRatesAsync(token));
        Assert.Equal(rate, await client.RecordExchangeRateAsync(new RecordExchangeRateRequest("USD", "JOD", 0.709m, new DateOnly(2026, 12, 1), "CentralBank", "CBJ-1"), token));
        Assert.Empty((await client.ListRevaluationsAsync(token)).Items);

        var revReq = new ReverseFxRevaluationRequest(commandId, new DateOnly(2026, 12, 31), "Correction", RowVersion);
        Assert.Equal(mutation, await client.ReverseRevaluationAsync(5, revReq, token));
        Assert.Equal(mutation, await client.ReverseRevaluationAsync(5, revReq, token));

        var ex = await Assert.ThrowsAsync<FxAdministrationApiException>(() => client.ListCurrenciesAsync(token));
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("FX_INVALID", ex.ResponseBody, StringComparison.Ordinal);

        var unknown = await Assert.ThrowsAsync<FxAdministrationOutcomeUnknownException>(() => client.ReverseRevaluationAsync(5, revReq, token));
        Assert.Equal(commandId, unknown.CommandId);
    }

    [Fact]
    public async Task AccountsPartiesFiscalPeriodsWorkflowCompanyAndAuditClientsCoverAllRoutes()
    {
        var token = TestContext.Current.CancellationToken;

        // AccountsApiClient
        var account = new AccountResponse(1, "1100", "Cash", null, null, "Asset", "Debit", true, true, false, "None", true, false, false, "None", RowVersion);
        var accountHandler = new ScriptedHandler((_, call, _) => call switch
        {
            1 => JsonResponse(HttpStatusCode.OK, new PagedAccountResponse([account], 1, 20, 1)),
            2 => JsonResponse(HttpStatusCode.OK, new[] { new AccountTreeNodeResponse(account, []) }),
            3 => JsonResponse(HttpStatusCode.Created, account),
            4 => JsonResponse(HttpStatusCode.OK, account),
            5 => JsonResponse(HttpStatusCode.OK, account with { IsActive = false }),
            6 => JsonResponse(HttpStatusCode.OK, account),
            7 => ProblemResponse(HttpStatusCode.Conflict, "conflict"),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });
        using (var http = CreateHttpClient(accountHandler))
        {
            var client = new AccountsApiClient(http);
            client.SetAccessToken("t1");
            Assert.Equal(1, (await client.SearchAsync("Cash", true, true, 1, 20, token)).TotalCount);
            Assert.Single(await client.GetTreeAsync(token));
            Assert.Equal(account, await client.CreateAsync(new CreateAccountRequest("1100", "Cash", null, null, "Asset", "Debit", true, false, "None", true, false, false, "None"), token));
            Assert.Equal(account, await client.UpdateAsync(1, new UpdateAccountRequest("1100", "Cash", null, null, "Asset", "Debit", true, false, "None", true, false, false, "None", RowVersion), token));
            Assert.False((await client.DeactivateAsync(1, token)).IsActive);
            Assert.True((await client.ReactivateAsync(1, token)).IsActive);
            var ex = await Assert.ThrowsAsync<AccountApiException>(() => client.GetTreeAsync(token));
            Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
            Assert.Equal("conflict", ex.ResponseBody);
        }

        // PartiesApiClient
        var party = new PartyResponse(10, "C-1", "Customer", "Acme", null, null, null, null, null, null, null, null, true, null, RowVersion);
        var workflow = new WorkflowResponse(1, "party-create", "Party", 10, "Submitted", 0m, 1, 1, "hash", 1, true, [], RowVersion);
        var partyHandler = new ScriptedHandler((_, call, _) => call switch
        {
            1 => JsonResponse(HttpStatusCode.OK, new PagedPartyResponse([party], 1, 20, 1)),
            2 => JsonResponse(HttpStatusCode.Created, party),
            3 => JsonResponse(HttpStatusCode.OK, workflow),
            4 => JsonResponse(HttpStatusCode.OK, party),
            5 => JsonResponse(HttpStatusCode.OK, party with { IsActive = false }),
            6 => JsonResponse(HttpStatusCode.OK, party),
            7 => ProblemResponse(HttpStatusCode.BadRequest, "bad"),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });
        using (var http = CreateHttpClient(partyHandler))
        {
            var client = new PartiesApiClient(http);
            client.SetAccessToken("t2");
            Assert.Equal(1, (await client.SearchAsync("Customer", "Acme", 1, 20, token)).TotalCount);
            Assert.Equal(party, await client.CreateAsync(new CreatePartyRequest("C-1", "Customer", "Acme", null, null, null, null, null, null, null, null, null), token));
            Assert.Equal(workflow.Id, (await client.SubmitForApprovalAsync(10, token)).Id);
            Assert.Equal(party, await client.UpdateAsync(10, new UpdatePartyRequest("C-1", "Customer", "Acme", null, null, null, null, null, null, null, null, null, RowVersion), token));
            Assert.False((await client.DeactivateAsync(10, RowVersion, token)).IsActive);
            Assert.True((await client.ReactivateAsync(10, RowVersion, token)).IsActive);
            var ex = await Assert.ThrowsAsync<PartyApiException>(() => client.SearchAsync(null, null, 1, 20, token));
            Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
            Assert.Equal("bad", ex.ResponseBody);
        }

        // FiscalPeriodsApiClient
        var fy = new FiscalYearResponse(1, "FY2026", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), "Open", true, RowVersion);
        var period = new AccountingPeriodResponse(1, 1, 1, "Jan 2026", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), "Open", null, null, null, RowVersion);
        var fpHandler = new ScriptedHandler((_, call, _) => call switch
        {
            1 => JsonResponse(HttpStatusCode.OK, new[] { fy }),
            2 => JsonResponse(HttpStatusCode.Created, fy),
            3 => JsonResponse(HttpStatusCode.OK, new[] { period }),
            4 => JsonResponse(HttpStatusCode.Created, new[] { period }),
            5 => JsonResponse(HttpStatusCode.OK, period with { Status = "Locked" }),
            6 => JsonResponse(HttpStatusCode.OK, period),
            7 => ProblemResponse(HttpStatusCode.Conflict, "locked"),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });
        using (var http = CreateHttpClient(fpHandler))
        {
            var client = new FiscalPeriodsApiClient(http);
            client.SetAccessToken("t3");
            Assert.Single(await client.ListFiscalYearsAsync(token));
            Assert.Equal(fy, await client.CreateFiscalYearAsync(new CreateFiscalYearRequest("FY2026", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), true), token));
            Assert.Single(await client.ListPeriodsAsync(1, token));
            Assert.Single(await client.GeneratePeriodsAsync(1, token));
            Assert.Equal("Locked", (await client.LockPeriodAsync(1, RowVersion, "Close", token)).Status);
            Assert.Equal("Open", (await client.ReopenPeriodAsync(1, RowVersion, "Adjust", token)).Status);
            var ex = await Assert.ThrowsAsync<FiscalPeriodApiException>(() => client.ListFiscalYearsAsync(token));
            Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
            Assert.Equal("locked", ex.ResponseBody);
        }

        // WorkflowApiClient
        var wfHandler = new ScriptedHandler((_, call, _) => call switch
        {
            1 => JsonResponse(HttpStatusCode.OK, new[] { workflow }),
            2 => JsonResponse(HttpStatusCode.OK, workflow with { State = "Approved" }),
            3 => ProblemResponse(HttpStatusCode.Forbidden, "denied"),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });
        using (var http = CreateHttpClient(wfHandler))
        {
            var client = new WorkflowApiClient(http);
            client.SetAccessToken("t4");
            Assert.Single(await client.ListInboxAsync(token));
            Assert.Equal("Approved", (await client.DecideAsync(1, new DecideWorkflowRequest("Approve", 1, "hash", RowVersion, "OK"), token)).State);
            var ex = await Assert.ThrowsAsync<WorkflowApiException>(() => client.ListInboxAsync(token));
            Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
            Assert.Equal("denied", ex.ResponseBody);
        }

        // CompanySettingsApiClient
        var company = new CompanyResponse(1, "LF", "LedgerFlow", null, null, null, "JOD", 3, true, RowVersion);
        var settings = new CompanySettingsResponse(1, 1, 7, false, true, true, "UTC", RowVersion);
        var coHandler = new ScriptedHandler((_, call, _) => call switch
        {
            1 => JsonResponse(HttpStatusCode.OK, company),
            2 => JsonResponse(HttpStatusCode.OK, settings),
            3 => JsonResponse(HttpStatusCode.OK, settings),
            4 => ProblemResponse(HttpStatusCode.Conflict, "stale"),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });
        using (var http = CreateHttpClient(coHandler))
        {
            var client = new CompanySettingsApiClient(http);
            client.SetAccessToken("t5");
            Assert.Equal(company, await client.GetCompanyAsync(token));
            Assert.Equal(settings, await client.GetSettingsAsync(token));
            Assert.Equal(settings, await client.UpdateSettingsAsync(new UpdateCompanySettingsRequest(1, 1, 7, false, true, true, "UTC", RowVersion), token));
            var ex = await Assert.ThrowsAsync<CompanySettingsApiException>(() => client.GetCompanyAsync(token));
            Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
            Assert.Equal("stale", ex.ResponseBody);
        }

        // AuditViewerApiClient
        var auditPage = new AuditEventPageResponse([], null);
        var auditHandler = new ScriptedHandler((message, call, _) => call switch
        {
            1 => AssertPathAndRespond(message, "/api/v1/audit?pageSize=50&beforeId=100&userId=5&eventType=Login&entityType=User", auditPage),
            2 => AssertPathAndRespond(message, "/api/v1/audit?pageSize=100", auditPage),
            3 => ProblemResponse(HttpStatusCode.Forbidden, "audit-denied"),
            _ => throw new InvalidOperationException($"Unexpected call {call}")
        });
        using (var http = CreateHttpClient(auditHandler))
        {
            var client = new AuditViewerApiClient(http);
            client.SetAccessToken("t6");
            Assert.Empty((await client.QueryAsync(new AuditViewerQuery(100, 5, " Login ", " User ", 50), token)).Items);
            Assert.Empty((await client.QueryAsync(new AuditViewerQuery(null, null, " ", null), token)).Items);
            var ex = await Assert.ThrowsAsync<AuditViewerApiException>(() => client.QueryAsync(new AuditViewerQuery(null, null, null, null), token));
            Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
            Assert.Equal("audit-denied", ex.ResponseBody);
        }
    }

    private static HttpClient CreateHttpClient(HttpMessageHandler handler) =>
        new(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };

    private static Task<HttpResponseMessage> JsonResponse<T>(HttpStatusCode status, T payload) =>
        Task.FromResult(new HttpResponseMessage(status)
        {
            Content = JsonContent.Create(payload)
        });

    private static Task<HttpResponseMessage> ProblemResponse(HttpStatusCode status, string body) =>
        Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/problem+json")
        });

    private static Task<HttpResponseMessage> AssertPathAndRespond<T>(
        HttpRequestMessage message,
        string expectedPathAndQuery,
        T payload)
    {
        Assert.Equal(expectedPathAndQuery, message.RequestUri?.PathAndQuery);
        return JsonResponse(HttpStatusCode.OK, payload);
    }

    private sealed class ScriptedHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> script)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            script(request, ++_calls, cancellationToken);

        private int _calls;
    }
}
