using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class TaxEndpointsTests
{
    [Fact]
    public async Task TaxRoutesRequireTheirDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TaxTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);

        using (var unauthenticated = await anonymous.GetAsync("/api/v1/tax/periods", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }

        var forbidden = new List<HttpResponseMessage>
        {
            await accountant.PostAsJsonAsync("/api/v1/tax/documents", Document(Guid.NewGuid()), cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/tax/documents/41/reverse", new ReverseTaxDocumentRequest(Guid.NewGuid(), new DateOnly(2026, 12, 20), "Error"), cancellationToken),
            await accountant.GetAsync("/api/v1/tax/periods", cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/tax/periods", new CreateTaxPeriodRequest(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/tax/periods/1/status", new ChangeTaxPeriodStatusRequest("Closed", Convert.ToBase64String(new byte[8]), "Close"), cancellationToken),
            await accountant.GetAsync("/api/v1/tax/activation", cancellationToken),
            await accountant.PutAsJsonAsync("/api/v1/tax/activation", Activation(null), cancellationToken),
            await accountant.GetAsync("/api/v1/tax/subledger?fromDate=2026-12-01&toDate=2026-12-31", cancellationToken),
            await accountant.GetAsync("/api/v1/tax/reconciliation?fromDate=2026-12-01&toDate=2026-12-31", cancellationToken)
        };

        try
        {
            Assert.All(forbidden, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
            Assert.Empty(factory.DocumentStore.Posted);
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
    public async Task TaxDocumentRoutesMapCommandsOutcomesAndFailClosedResults()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TaxTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "tax-admin", "Tax-Admin-2026!", cancellationToken);

        using (var created = await client.PostAsJsonAsync("/api/v1/tax/documents", Document(Guid.NewGuid()), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var outcome = await created.Content.ReadFromJsonAsync<TaxDocumentPostResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(outcome);
            Assert.Equal("TX-2026-000001", outcome.JournalNo);
            Assert.Equal(17.600m, outcome.TaxAmount);
            Assert.Equal(2, outcome.TaxFactCount);
        }

        var posted = Assert.Single(factory.DocumentStore.Posted);
        Assert.Equal(LedgerFlow.Domain.Taxes.TaxFlowDirection.Output, posted.Direction);
        Assert.Equal(LedgerFlow.Domain.Taxes.TaxAdjustmentKind.Original, posted.AdjustmentKind);
        Assert.Equal(LedgerFlow.Domain.Taxes.TaxPricingBasis.Exclusive, posted.PricingBasis);
        Assert.Equal([1, 2], posted.Lines.Select(line => line.LineNo).ToArray());

        using (var replayed = await client.PostAsJsonAsync("/api/v1/tax/documents", Document(TestTaxDocumentStore.ReplayedCommandId), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
        }

        using (var numericName = await client.PostAsJsonAsync("/api/v1/tax/documents", Document(Guid.NewGuid()) with { Direction = "1" }, cancellationToken))
        {
            await AssertProblemAsync(numericName, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var unknownName = await client.PostAsJsonAsync("/api/v1/tax/documents", Document(Guid.NewGuid()) with { PricingBasis = "Gross" }, cancellationToken))
        {
            await AssertProblemAsync(unknownName, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var invalid = await client.PostAsJsonAsync("/api/v1/tax/documents", Document(Guid.Empty) with { Lines = [] }, cancellationToken))
        {
            await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var notActivated = await client.PostAsJsonAsync("/api/v1/tax/documents", Document(TestTaxDocumentStore.ActivationBlockedCommandId), cancellationToken))
        {
            await AssertProblemAsync(notActivated, HttpStatusCode.BadRequest, "TAX_ACTIVATION_REQUIRED", cancellationToken);
        }

        using (var locked = await client.PostAsJsonAsync("/api/v1/tax/documents", Document(TestTaxDocumentStore.PeriodLockedCommandId), cancellationToken))
        {
            await AssertProblemAsync(locked, (HttpStatusCode)423, "TAX_PERIOD_NOT_OPEN", cancellationToken);
        }

        using (var reversed = await client.PostAsJsonAsync(
                   "/api/v1/tax/documents/41/reverse",
                   new ReverseTaxDocumentRequest(Guid.NewGuid(), new DateOnly(2026, 12, 20), " Invoice issued in error "),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
            var reversal = await reversed.Content.ReadFromJsonAsync<TaxDocumentReversalResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversal);
            Assert.Equal(42, reversal.ReversalJournalEntryId);
            Assert.Equal("RX-2026-000001", reversal.ReversalJournalNo);
            Assert.Equal("Invoice issued in error", reversal.Reason);
        }

        using (var twice = await client.PostAsJsonAsync(
                   $"/api/v1/tax/documents/{TestTaxDocumentStore.AlreadyReversedJournalId}/reverse",
                   new ReverseTaxDocumentRequest(Guid.NewGuid(), new DateOnly(2026, 12, 20), "Again"),
                   cancellationToken))
        {
            await AssertProblemAsync(twice, HttpStatusCode.Conflict, "JOURNAL_ALREADY_REVERSED", cancellationToken);
        }

        using (var noReason = await client.PostAsJsonAsync(
                   "/api/v1/tax/documents/41/reverse",
                   new ReverseTaxDocumentRequest(Guid.NewGuid(), new DateOnly(2026, 12, 20), " "),
                   cancellationToken))
        {
            await AssertProblemAsync(noReason, HttpStatusCode.BadRequest, "REVERSAL_REASON_REQUIRED", cancellationToken);
        }
    }

    [Fact]
    public async Task TaxAdministrationRoutesGovernPeriodsActivationAndTheSubledger()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TaxTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "tax-admin", "Tax-Admin-2026!", cancellationToken);

        using (var missing = await client.GetAsync("/api/v1/tax/activation", cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        TaxActivationResponse activation;
        using (var set = await client.PutAsJsonAsync("/api/v1/tax/activation", Activation(null), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
            activation = (await set.Content.ReadFromJsonAsync<TaxActivationResponse>(cancellationToken: cancellationToken))!;
            Assert.True(activation.IsActive);
            Assert.Equal("ISTD-SYNTHETIC-2026", activation.AuthorityReference);
        }

        using (var stale = await client.PutAsJsonAsync("/api/v1/tax/activation", Activation(null), cancellationToken))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        using (var badToken = await client.PutAsJsonAsync("/api/v1/tax/activation", Activation("not-base64"), cancellationToken))
        {
            await AssertProblemAsync(badToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var tooLong = await client.PutAsJsonAsync(
                   "/api/v1/tax/activation",
                   Activation(activation.RowVersion) with { ReviewValidUntil = new DateOnly(2027, 6, 1) },
                   cancellationToken))
        {
            await AssertProblemAsync(tooLong, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        var current = await client.GetFromJsonAsync<TaxActivationResponse>("/api/v1/tax/activation", cancellationToken);
        Assert.Equal(activation.RowVersion, current!.RowVersion);

        TaxPeriodResponse period;
        using (var created = await client.PostAsJsonAsync(
                   "/api/v1/tax/periods",
                   new CreateTaxPeriodRequest(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            period = (await created.Content.ReadFromJsonAsync<TaxPeriodResponse>(cancellationToken: cancellationToken))!;
            Assert.Equal("Open", period.Status);
        }

        using (var overlap = await client.PostAsJsonAsync(
                   "/api/v1/tax/periods",
                   new CreateTaxPeriodRequest(new DateOnly(2026, 12, 15), new DateOnly(2027, 1, 14)),
                   cancellationToken))
        {
            await AssertProblemAsync(overlap, HttpStatusCode.BadRequest, "TAX_PERIOD_OVERLAP", cancellationToken);
        }

        using (var badStatus = await client.PostAsJsonAsync(
                   $"/api/v1/tax/periods/{period.Id}/status",
                   new ChangeTaxPeriodStatusRequest("2", period.RowVersion, "Close"),
                   cancellationToken))
        {
            await AssertProblemAsync(badStatus, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        TaxPeriodResponse closed;
        using (var close = await client.PostAsJsonAsync(
                   $"/api/v1/tax/periods/{period.Id}/status",
                   new ChangeTaxPeriodStatusRequest("Closed", period.RowVersion, "Return prepared"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, close.StatusCode);
            closed = (await close.Content.ReadFromJsonAsync<TaxPeriodResponse>(cancellationToken: cancellationToken))!;
            Assert.Equal("Closed", closed.Status);
            Assert.Equal("Return prepared", closed.StatusReason);
        }

        using (var staleStatus = await client.PostAsJsonAsync(
                   $"/api/v1/tax/periods/{period.Id}/status",
                   new ChangeTaxPeriodStatusRequest("Open", period.RowVersion, "Reopen"),
                   cancellationToken))
        {
            await AssertProblemAsync(staleStatus, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        TaxPeriodResponse filed;
        using (var file = await client.PostAsJsonAsync(
                   $"/api/v1/tax/periods/{period.Id}/status",
                   new ChangeTaxPeriodStatusRequest("filed", closed.RowVersion, "Return filed"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, file.StatusCode);
            filed = (await file.Content.ReadFromJsonAsync<TaxPeriodResponse>(cancellationToken: cancellationToken))!;
        }

        using (var reopenFiled = await client.PostAsJsonAsync(
                   $"/api/v1/tax/periods/{period.Id}/status",
                   new ChangeTaxPeriodStatusRequest("Open", filed.RowVersion, "Not allowed"),
                   cancellationToken))
        {
            await AssertProblemAsync(reopenFiled, HttpStatusCode.Conflict, "TAX_PERIOD_TRANSITION_INVALID", cancellationToken);
        }

        using (var unknownPeriod = await client.PostAsJsonAsync(
                   "/api/v1/tax/periods/999/status",
                   new ChangeTaxPeriodStatusRequest("Closed", filed.RowVersion, "Close"),
                   cancellationToken))
        {
            await AssertProblemAsync(unknownPeriod, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        var periods = await client.GetFromJsonAsync<TaxPeriodResponse[]>("/api/v1/tax/periods", cancellationToken);
        Assert.Equal("Filed", Assert.Single(periods!).Status);

        var subledger = await client.GetFromJsonAsync<TaxSubledgerResponse>(
            "/api/v1/tax/subledger?fromDate=2026-12-01&toDate=2026-12-31",
            cancellationToken);
        Assert.NotNull(subledger);
        Assert.Equal("JOD", subledger.CurrencyCode);
        Assert.Equal(0m, subledger.OutputTax);
        Assert.Equal(8.000m, subledger.RecoverableInputTax);
        Assert.Equal(-8.000m, subledger.NetTaxPayable);
        Assert.Equal(3, subledger.Lines.Count);
        Assert.Contains(subledger.Lines, line => line.IsReversal && line.EffectSign == -1 && line.TaxAmount == -17.600m && line.Direction == "Output");
        Assert.Equal(2, subledger.CodeTotals.Count);

        using (var invalidRange = await client.GetAsync("/api/v1/tax/subledger?fromDate=2026-12-31&toDate=2026-12-01", cancellationToken))
        {
            await AssertProblemAsync(invalidRange, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var missingRange = await client.GetAsync("/api/v1/tax/subledger", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingRange.StatusCode);
        }

        var reconciled = await client.GetFromJsonAsync<TaxReconciliationResponse>(
            "/api/v1/tax/reconciliation?fromDate=2026-12-01&toDate=2026-12-31",
            cancellationToken);
        Assert.NotNull(reconciled);
        Assert.True(reconciled.IsBalanced);
        Assert.Equal(2, reconciled.Accounts.Count);

        factory.ComplianceStore.ReconciliationBalanced = false;
        var unbalanced = await client.GetFromJsonAsync<TaxReconciliationResponse>(
            "/api/v1/tax/reconciliation?fromDate=2026-12-01&toDate=2026-12-31",
            cancellationToken);
        Assert.False(unbalanced!.IsBalanced);
        var differing = Assert.Single(unbalanced.Accounts, account => !account.IsBalanced);
        Assert.Equal("2210", differing.AccountCode);
        Assert.Equal(5.000m, differing.Difference);

        using (var invalidReconciliation = await client.GetAsync("/api/v1/tax/reconciliation?fromDate=2026-12-31&toDate=2026-12-01", cancellationToken))
        {
            await AssertProblemAsync(invalidReconciliation, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }
    }

    [Fact]
    public async Task OpenApiPublishesTheTaxRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TaxTestWebApplicationFactory();
        using var client = factory.CreateClient();

        using var openApi = await client.GetAsync("/openapi/v1.json", cancellationToken);
        openApi.EnsureSuccessStatusCode();
        await using var stream = await openApi.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.GetProperty("/api/v1/tax/documents").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/tax/documents/{journalEntryId}/reverse").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/tax/periods").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/tax/periods").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/tax/periods/{taxPeriodId}/status").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/tax/activation").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/tax/activation").TryGetProperty("put", out _));
        Assert.True(paths.GetProperty("/api/v1/tax/subledger").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/tax/reconciliation").TryGetProperty("get", out _));
    }

    private static PostTaxDocumentRequest Document(Guid commandId) =>
        new(
            commandId,
            "Output",
            "original",
            "Exclusive",
            new DateOnly(2026, 12, 10),
            new DateOnly(2026, 12, 10),
            new DateOnly(2026, 12, 10),
            null,
            1120,
            7,
            "INV-1001",
            "Taxable supply",
            [
                new TaxDocumentLineRequest(1, 4100, 30, 100.000m, "Consulting"),
                new TaxDocumentLineRequest(2, 4100, 30, 10.000m, null)
            ]);

    private static SetTaxActivationRequest Activation(string? rowVersion) =>
        new(
            true,
            "ISTD-SYNTHETIC-2026",
            new DateOnly(2026, 1, 1),
            "PR-TAX-SYNTHETIC",
            new DateOnly(2026, 12, 31),
            rowVersion,
            "Synthetic activation");

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        Assert.Equal(expectedCode, document.RootElement.GetProperty("code").GetString());
    }

    private static async Task<HttpClient> AuthenticatedAsync(
        TaxTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "TAX-API-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
