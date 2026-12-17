using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class SalesEndpointsTests
{
    private static readonly DateOnly ReferenceDate = new(2026, 12, 10);

    [Fact]
    public async Task SalesRoutesRequireTheirDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new SalesTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);
        using var approver = await AuthenticatedAsync(factory, "sales-approver", "Sales-Approver-2026!", cancellationToken);
        var rowVersion = Convert.ToBase64String(new byte[8]);
        var action = new SalesDocumentActionRequest(rowVersion);

        using (var unauthenticated = await anonymous.GetAsync("/api/v1/sales/orders/1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }

        var forbidden = new List<HttpResponseMessage>
        {
            await accountant.GetAsync("/api/v1/sales/customers/10/profile", cancellationToken),
            await accountant.PutAsJsonAsync("/api/v1/sales/customers/10/profile", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/quotations", new { }, cancellationToken),
            await accountant.GetAsync("/api/v1/sales/quotations/1", cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/quotations/1/submit", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/quotations/1/approve", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/quotations/1/reject", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/quotations/1/send", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/quotations/1/expire", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/quotations/1/cancel", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/orders", new { }, cancellationToken),
            await accountant.GetAsync("/api/v1/sales/orders/1", cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/orders/1/submit", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/orders/1/approve", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/orders/1/reject", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/orders/1/issue", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/orders/1/close", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/orders/1/cancel", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/documents", new { }, cancellationToken),
            await accountant.GetAsync("/api/v1/sales/documents/1", cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/documents/1/post", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/documents/1/reverse", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/settlements/allocate", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/sales/settlements/1/release", new { }, cancellationToken),
            await accountant.GetAsync("/api/v1/sales/aging?asOfDate=2026-12-10", cancellationToken),
            await approver.PostAsJsonAsync("/api/v1/sales/orders/1/submit", action, cancellationToken),
            await approver.PostAsJsonAsync("/api/v1/sales/quotations/1/submit", action, cancellationToken),
            await approver.PostAsJsonAsync("/api/v1/sales/documents/1/post", new { }, cancellationToken)
        };

        try
        {
            Assert.All(forbidden, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
            Assert.Empty(factory.OperationsStore.QuotationActions);
            Assert.Empty(factory.OperationsStore.OrderActions);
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
    public async Task CustomerProfileRoutesEnforceNamesAndRowVersions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new SalesTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "sales-admin", "Sales-Admin-2026!", cancellationToken);

        using (var missing = await client.GetAsync("/api/v1/sales/customers/10/profile", cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var numericName = await client.PutAsJsonAsync("/api/v1/sales/customers/10/profile", Profile(null) with { Origin = "1" }, cancellationToken))
        {
            await AssertProblemAsync(numericName, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var badToken = await client.PutAsJsonAsync("/api/v1/sales/customers/10/profile", Profile("not-base64"), cancellationToken))
        {
            await AssertProblemAsync(badToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        CustomerSalesProfileResponse? created;
        using (var first = await client.PutAsJsonAsync("/api/v1/sales/customers/10/profile", Profile(null), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            created = await first.Content.ReadFromJsonAsync<CustomerSalesProfileResponse>(cancellationToken: cancellationToken);
        }

        Assert.NotNull(created);
        Assert.Equal(10, created.PartyId);
        Assert.Equal("Local", created.Origin);
        Assert.Equal("Advisory", created.CreditPolicy);

        using (var replay = await client.PutAsJsonAsync("/api/v1/sales/customers/10/profile", Profile(null), cancellationToken))
        {
            await AssertProblemAsync(replay, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        using (var updated = await client.PutAsJsonAsync("/api/v1/sales/customers/10/profile", Profile(created.RowVersion) with { NetPaymentTermsDays = 45 }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            var profile = await updated.Content.ReadFromJsonAsync<CustomerSalesProfileResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(profile);
            Assert.Equal(45, profile.NetPaymentTermsDays);
        }

        using (var read = await client.GetAsync("/api/v1/sales/customers/10/profile", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }
    }

    [Fact]
    public async Task QuotationRoutesMapLifecycleActionsAndEnforceSegregationOfDuties()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new SalesTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "sales-admin", "Sales-Admin-2026!", cancellationToken);
        using var approver = await AuthenticatedAsync(factory, "sales-approver", "Sales-Approver-2026!", cancellationToken);

        SalesQuotationResponse quotation;
        using (var created = await admin.PostAsJsonAsync("/api/v1/sales/quotations", Quotation("QT-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            quotation = await created.Content.ReadFromJsonAsync<SalesQuotationResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Quotation response was empty.");
            Assert.EndsWith($"/api/v1/sales/quotations/{quotation.Id}", created.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal("Draft", quotation.Status);
        Assert.Equal(25.000m, quotation.GrossTotal);
        Assert.Equal(1, Assert.Single(quotation.Lines).LineNo);

        using (var invalid = await admin.PostAsJsonAsync("/api/v1/sales/quotations", Quotation("QT-2") with { ValidUntilDate = ReferenceDate.AddDays(-1) }, cancellationToken))
        {
            await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var duplicate = await admin.PostAsJsonAsync("/api/v1/sales/quotations", Quotation(TestSalesOperationsStore.DuplicateNumber), cancellationToken))
        {
            await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "SALES_DUPLICATE_NUMBER", cancellationToken);
        }

        using (var badToken = await admin.PostAsJsonAsync($"/api/v1/sales/quotations/{quotation.Id}/submit", new SalesDocumentActionRequest("%%%"), cancellationToken))
        {
            await AssertProblemAsync(badToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var missing = await admin.PostAsJsonAsync("/api/v1/sales/quotations/9999/submit", new SalesDocumentActionRequest(quotation.RowVersion), cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        var staleToken = quotation.RowVersion;
        quotation = await TransitionQuotationAsync(admin, quotation, "submit", "Submitted", cancellationToken);

        using (var selfApproval = await admin.PostAsJsonAsync($"/api/v1/sales/quotations/{quotation.Id}/approve", new SalesDocumentActionRequest(quotation.RowVersion), cancellationToken))
        {
            await AssertProblemAsync(selfApproval, HttpStatusCode.Conflict, "SALES_SEGREGATION_OF_DUTIES", cancellationToken);
        }

        quotation = await TransitionQuotationAsync(approver, quotation, "approve", "Approved", cancellationToken);
        quotation = await TransitionQuotationAsync(admin, quotation, "send", "Sent", cancellationToken);
        quotation = await TransitionQuotationAsync(admin, quotation, "expire", "Expired", cancellationToken);

        Assert.Equal(
            [
                SalesQuotationAction.Submit,
                SalesQuotationAction.Approve,
                SalesQuotationAction.Send,
                SalesQuotationAction.Expire
            ],
            factory.OperationsStore.QuotationActions);

        using (var stale = await admin.PostAsJsonAsync($"/api/v1/sales/quotations/{quotation.Id}/cancel", new SalesDocumentActionRequest(staleToken), cancellationToken))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        using (var read = await admin.GetAsync($"/api/v1/sales/quotations/{quotation.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var body = await read.Content.ReadFromJsonAsync<SalesQuotationResponse>(cancellationToken: cancellationToken);
            Assert.Equal("Expired", body?.Status);
        }

        using (var unknown = await admin.GetAsync("/api/v1/sales/quotations/9999", cancellationToken))
        {
            await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }
    }

    [Fact]
    public async Task OrderRoutesEnforceSegregationOfDutiesAndTransitions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new SalesTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "sales-admin", "Sales-Admin-2026!", cancellationToken);
        using var approver = await AuthenticatedAsync(factory, "sales-approver", "Sales-Approver-2026!", cancellationToken);

        SalesOrderResponse order;
        using (var created = await admin.PostAsJsonAsync("/api/v1/sales/orders", Order("SO-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            order = await created.Content.ReadFromJsonAsync<SalesOrderResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Order response was empty.");
            Assert.EndsWith($"/api/v1/sales/orders/{order.Id}", created.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal("Draft", order.Status);
        Assert.Equal("JOD", order.CurrencyCode);
        Assert.Equal(25.000m, order.GrossTotal);
        Assert.Equal("Advisory", order.CreditPolicy);
        Assert.Equal(25.000m, Assert.Single(order.Lines).Amount);

        using (var duplicate = await admin.PostAsJsonAsync("/api/v1/sales/orders", Order(TestSalesOperationsStore.DuplicateNumber), cancellationToken))
        {
            await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "SALES_DUPLICATE_NUMBER", cancellationToken);
        }

        using (var negativePrice = await admin.PostAsJsonAsync("/api/v1/sales/orders", Order("SO-2", unitPrice: -1m), cancellationToken))
        {
            await AssertProblemAsync(negativePrice, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        order = await TransitionOrderAsync(admin, order, "submit", "Submitted", cancellationToken);

        using (var selfApproval = await admin.PostAsJsonAsync($"/api/v1/sales/orders/{order.Id}/approve", new SalesDocumentActionRequest(order.RowVersion), cancellationToken))
        {
            await AssertProblemAsync(selfApproval, HttpStatusCode.Conflict, "SALES_SEGREGATION_OF_DUTIES", cancellationToken);
        }

        order = await TransitionOrderAsync(approver, order, "approve", "Approved", cancellationToken);
        var beforeIssue = order;
        order = await TransitionOrderAsync(admin, order, "issue", "Issued", cancellationToken);

        using (var stale = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/orders/{order.Id}/close",
                   new SalesDocumentActionRequest(beforeIssue.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        order = await TransitionOrderAsync(admin, order, "close", "Closed", cancellationToken);
        Assert.Equal(
            [
                SalesOrderAction.Submit,
                SalesOrderAction.Approve,
                SalesOrderAction.Issue,
                SalesOrderAction.Close
            ],
            factory.OperationsStore.OrderActions);

        using (var read = await admin.GetAsync($"/api/v1/sales/orders/{order.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        using (var unknown = await admin.GetAsync("/api/v1/sales/orders/9999", cancellationToken))
        {
            await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var approverCanRead = await approver.GetAsync($"/api/v1/sales/orders/{order.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, approverCanRead.StatusCode);
        }
    }

    [Fact]
    public async Task CustomerDocumentRoutesMapPostingReversalAndFailClosedResults()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new SalesTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "sales-admin", "Sales-Admin-2026!", cancellationToken);

        CustomerDocumentResponse? document;
        using (var created = await client.PostAsJsonAsync("/api/v1/sales/documents", CustomerDocument("SI-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            document = await created.Content.ReadFromJsonAsync<CustomerDocumentResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(document);
            Assert.EndsWith($"/api/v1/sales/documents/{document.Id}", created.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal("Draft", document.Status);
        Assert.Equal("Invoice", document.Kind);
        Assert.Equal(100m, document.GrossAmount);

        using (var numericName = await client.PostAsJsonAsync("/api/v1/sales/documents", CustomerDocument("SI-2") with { Kind = "7" }, cancellationToken))
        {
            await AssertProblemAsync(numericName, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var noLines = await client.PostAsJsonAsync("/api/v1/sales/documents", CustomerDocument("SI-3") with { Lines = [] }, cancellationToken))
        {
            await AssertProblemAsync(noLines, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var duplicate = await client.PostAsJsonAsync("/api/v1/sales/documents", CustomerDocument(TestCustomerDocumentStore.DuplicateDocumentNumber), cancellationToken))
        {
            await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "CUSTOMER_DOCUMENT_DUPLICATE", cancellationToken);
        }

        using (var missingCommand = await client.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/post",
                   new PostCustomerDocumentRequest(Guid.Empty, ReferenceDate, document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(missingCommand, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var unknown = await client.PostAsJsonAsync(
                   "/api/v1/sales/documents/9999/post",
                   new PostCustomerDocumentRequest(Guid.NewGuid(), ReferenceDate, document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var locked = await client.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/post",
                   new PostCustomerDocumentRequest(Guid.NewGuid(), TestCustomerDocumentStore.LockedPostingDate, document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(locked, (HttpStatusCode)423, "PERIOD_LOCKED", cancellationToken);
        }

        using (var posted = await client.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/post",
                   new PostCustomerDocumentRequest(Guid.NewGuid(), ReferenceDate, document.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            var outcome = await posted.Content.ReadFromJsonAsync<TaxDocumentPostResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(outcome);
            Assert.Equal("SI-2026-000001", outcome.JournalNo);
            Assert.Equal(16.000m, outcome.TaxAmount);
        }

        using (var read = await client.GetAsync($"/api/v1/sales/documents/{document.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var body = await read.Content.ReadFromJsonAsync<CustomerDocumentResponse>(cancellationToken: cancellationToken);
            Assert.Equal("Posted", body?.Status);
            Assert.Equal(9101, body?.JournalEntryId);
        }

        using (var noReason = await client.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/reverse",
                   new ReverseCustomerDocumentRequest(Guid.NewGuid(), ReferenceDate, " ", document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(noReason, HttpStatusCode.BadRequest, "REVERSAL_REASON_REQUIRED", cancellationToken);
        }

        using (var reversed = await client.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/reverse",
                   new ReverseCustomerDocumentRequest(Guid.NewGuid(), ReferenceDate, " Wrong customer ", document.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
            var reversal = await reversed.Content.ReadFromJsonAsync<TaxDocumentReversalResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversal);
            Assert.Equal("RX-2026-000001", reversal.ReversalJournalNo);
            Assert.Equal("Wrong customer", reversal.Reason);
        }

        using (var unknownDocument = await client.GetAsync("/api/v1/sales/documents/9999", cancellationToken))
        {
            await AssertProblemAsync(unknownDocument, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }
    }

    [Fact]
    public async Task SettlementRoutesAllocateReleaseAndReportAging()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new SalesTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "sales-admin", "Sales-Admin-2026!", cancellationToken);

        CustomerAllocationResponse? allocation;
        using (var created = await client.PostAsJsonAsync("/api/v1/sales/settlements/allocate", Allocation("ReceiptVoucher", 31, 40m), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            allocation = await created.Content.ReadFromJsonAsync<CustomerAllocationResponse>(cancellationToken: cancellationToken);
        }

        Assert.NotNull(allocation);
        Assert.Equal("Active", allocation.Status);
        Assert.Equal(31, allocation.ReceiptVoucherId);
        Assert.Null(allocation.SourceCustomerDocumentId);

        using (var creditNote = await client.PostAsJsonAsync("/api/v1/sales/settlements/allocate", Allocation("CreditNote", 600, 10m), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, creditNote.StatusCode);
            var body = await creditNote.Content.ReadFromJsonAsync<CustomerAllocationResponse>(cancellationToken: cancellationToken);
            Assert.Equal(600, body?.SourceCustomerDocumentId);
        }

        using (var numericName = await client.PostAsJsonAsync("/api/v1/sales/settlements/allocate", Allocation("9", 31, 40m), cancellationToken))
        {
            await AssertProblemAsync(numericName, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var selfSettlement = await client.PostAsJsonAsync("/api/v1/sales/settlements/allocate", Allocation("CreditNote", 500, 10m), cancellationToken))
        {
            await AssertProblemAsync(selfSettlement, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var rejected = await client.PostAsJsonAsync("/api/v1/sales/settlements/allocate", Allocation("ReceiptVoucher", 31, TestCustomerSettlementStore.RejectedAmount), cancellationToken))
        {
            await AssertProblemAsync(rejected, HttpStatusCode.Conflict, "CUSTOMER_SETTLEMENT_ALLOCATION_REJECTED", cancellationToken);
        }

        using (var released = await client.PostAsJsonAsync(
                   $"/api/v1/sales/settlements/{allocation.Id}/release",
                   new ReleaseCustomerSettlementRequest("Applied to wrong invoice", allocation.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, released.StatusCode);
            var body = await released.Content.ReadFromJsonAsync<CustomerAllocationResponse>(cancellationToken: cancellationToken);
            Assert.Equal("Released", body?.Status);
            Assert.NotNull(body?.ReleasedAtUtc);
        }

        using (var missing = await client.PostAsJsonAsync(
                   $"/api/v1/sales/settlements/{TestCustomerSettlementStore.MissingAllocationId}/release",
                   new ReleaseCustomerSettlementRequest("Cleanup", allocation.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var badToken = await client.PostAsJsonAsync(
                   "/api/v1/sales/settlements/700/release",
                   new ReleaseCustomerSettlementRequest("Cleanup", "%%%"),
                   cancellationToken))
        {
            await AssertProblemAsync(badToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var aging = await client.GetAsync("/api/v1/sales/aging?asOfDate=2026-12-15", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, aging.StatusCode);
            var report = await aging.Content.ReadFromJsonAsync<ReceivablesAgingResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(report);
            Assert.True(report.IsReconciled);
            Assert.Equal(100m, report.Totals.Total);
            Assert.Null(report.CustomerPartyId);
            var row = Assert.Single(report.Rows);
            Assert.Equal("Days1To30", Assert.Single(row.Documents).Bucket);
        }

        using (var customerScoped = await client.GetAsync("/api/v1/sales/aging?asOfDate=2026-12-15&customerPartyId=77", cancellationToken))
        {
            var report = await customerScoped.Content.ReadFromJsonAsync<ReceivablesAgingResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(report);
            Assert.Equal(77, report.CustomerPartyId);
            Assert.Equal(77, Assert.Single(report.Rows).CustomerPartyId);
        }

        using (var invalidCustomer = await client.GetAsync("/api/v1/sales/aging?asOfDate=2026-12-15&customerPartyId=0", cancellationToken))
        {
            await AssertProblemAsync(invalidCustomer, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }
    }

    [Fact]
    public async Task OpenApiPublishesAllSalesRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new SalesTestWebApplicationFactory();
        using var client = factory.CreateClient();

        using var openApi = await client.GetAsync("/openapi/v1.json", cancellationToken);
        openApi.EnsureSuccessStatusCode();
        await using var stream = await openApi.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        Assert.Equal("3.2.0", document.RootElement.GetProperty("openapi").GetString());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.GetProperty("/api/v1/sales/customers/{customerPartyId}/profile").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/customers/{customerPartyId}/profile").TryGetProperty("put", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/quotations").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/quotations/{id}").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/quotations/{id}/submit").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/quotations/{id}/approve").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/quotations/{id}/reject").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/quotations/{id}/send").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/quotations/{id}/expire").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/quotations/{id}/cancel").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/orders").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/orders/{id}").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/orders/{id}/submit").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/orders/{id}/approve").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/orders/{id}/reject").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/orders/{id}/issue").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/orders/{id}/close").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/orders/{id}/cancel").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/documents").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/documents/{id}").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/documents/{id}/post").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/documents/{id}/reverse").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/settlements/allocate").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/settlements/{allocationId}/release").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/sales/aging").TryGetProperty("get", out _));
    }

    [Fact]
    public async Task SalesEndpointsMapValidationNotFoundConflictAndLockedErrorsAcrossAllRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new SalesTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "sales-admin", "Sales-Admin-2026!", cancellationToken);
        using var approver = await AuthenticatedAsync(factory, "sales-approver", "Sales-Approver-2026!", cancellationToken);
        var validRowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));
        var shortRowVersion = Convert.ToBase64String(new byte[] { 1, 2, 3 });

        // Profile: invalid CreditPolicy enum name, short Base64 RowVersion, service validation failure
        using (var badPolicy = await admin.PutAsJsonAsync("/api/v1/sales/customers/10/profile", Profile(null) with { CreditPolicy = "UnknownPolicy" }, cancellationToken))
        {
            await AssertProblemAsync(badPolicy, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var shortToken = await admin.PutAsJsonAsync("/api/v1/sales/customers/10/profile", Profile(shortRowVersion), cancellationToken))
        {
            await AssertProblemAsync(shortToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var badCurrency = await admin.PutAsJsonAsync("/api/v1/sales/customers/10/profile", Profile(null) with { DefaultCurrencyCode = "US" }, cancellationToken))
        {
            await AssertProblemAsync(badCurrency, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        // Quotation: reject & cancel routes, short Base64 RowVersion
        SalesQuotationResponse quotation;
        using (var created = await admin.PostAsJsonAsync("/api/v1/sales/quotations", Quotation("QT-ERR-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            quotation = await created.Content.ReadFromJsonAsync<SalesQuotationResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Quotation response was empty.");
        }

        quotation = await TransitionQuotationAsync(admin, quotation, "submit", "Submitted", cancellationToken);
        quotation = await TransitionQuotationAsync(approver, quotation, "reject", "Rejected", cancellationToken);
        quotation = await TransitionQuotationAsync(admin, quotation, "cancel", "Cancelled", cancellationToken);

        using (var shortQuotationToken = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/quotations/{quotation.Id}/cancel",
                   new SalesDocumentActionRequest(shortRowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(shortQuotationToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        // Order: reject & cancel routes, invalid Base64 RowVersion, not found on transition
        SalesOrderResponse order;
        using (var created = await admin.PostAsJsonAsync("/api/v1/sales/orders", Order("SO-ERR-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            order = await created.Content.ReadFromJsonAsync<SalesOrderResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Order response was empty.");
        }

        using (var badOrderToken = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/orders/{order.Id}/submit",
                   new SalesDocumentActionRequest("%%%"),
                   cancellationToken))
        {
            await AssertProblemAsync(badOrderToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var missingOrder = await admin.PostAsJsonAsync(
                   "/api/v1/sales/orders/9999/submit",
                   new SalesDocumentActionRequest(validRowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(missingOrder, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        order = await TransitionOrderAsync(admin, order, "submit", "Submitted", cancellationToken);
        order = await TransitionOrderAsync(approver, order, "reject", "Draft", cancellationToken);
        _ = await TransitionOrderAsync(admin, order, "cancel", "Cancelled", cancellationToken);

        // Customer document: invalid Settlement/PricingBasis names, invalid RowVersion, CommandConflict, LifecycleConflict, PeriodLocked & NotFound on reverse
        using (var badSettlement = await admin.PostAsJsonAsync("/api/v1/sales/documents", CustomerDocument("SI-ERR-1") with { Settlement = "Barter" }, cancellationToken))
        {
            await AssertProblemAsync(badSettlement, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var badPricing = await admin.PostAsJsonAsync("/api/v1/sales/documents", CustomerDocument("SI-ERR-2") with { PricingBasis = "Dynamic" }, cancellationToken))
        {
            await AssertProblemAsync(badPricing, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        CustomerDocumentResponse document;
        using (var created = await admin.PostAsJsonAsync("/api/v1/sales/documents", CustomerDocument("SI-ERR-3"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            document = await created.Content.ReadFromJsonAsync<CustomerDocumentResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Document response was empty.");
        }

        using (var badPostToken = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/post",
                   new PostCustomerDocumentRequest(Guid.NewGuid(), ReferenceDate, "%%%"),
                   cancellationToken))
        {
            await AssertProblemAsync(badPostToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var postCommandConflict = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/post",
                   new PostCustomerDocumentRequest(TestCustomerDocumentStore.CommandConflictId, ReferenceDate, document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(postCommandConflict, HttpStatusCode.Conflict, "COMMAND_ID_REUSE_MISMATCH", cancellationToken);
        }

        using (var postLifecycleConflict = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/post",
                   new PostCustomerDocumentRequest(TestCustomerDocumentStore.LifecycleConflictId, ReferenceDate, document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(postLifecycleConflict, HttpStatusCode.Conflict, "LIFECYCLE_CONFLICT", cancellationToken);
        }

        using (var badReverseToken = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/reverse",
                   new ReverseCustomerDocumentRequest(Guid.NewGuid(), ReferenceDate, "Correction", "%%%"),
                   cancellationToken))
        {
            await AssertProblemAsync(badReverseToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var missingReverse = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{TestCustomerDocumentStore.MissingDocumentId}/reverse",
                   new ReverseCustomerDocumentRequest(Guid.NewGuid(), ReferenceDate, "Correction", document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(missingReverse, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var lockedReverse = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/reverse",
                   new ReverseCustomerDocumentRequest(Guid.NewGuid(), TestCustomerDocumentStore.LockedPostingDate, "Correction", document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(lockedReverse, (HttpStatusCode)423, "PERIOD_LOCKED", cancellationToken);
        }

        using (var commandConflictReverse = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/documents/{document.Id}/reverse",
                   new ReverseCustomerDocumentRequest(TestCustomerDocumentStore.CommandConflictId, ReferenceDate, "Correction", document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(commandConflictReverse, HttpStatusCode.Conflict, "COMMAND_ID_REUSE_MISMATCH", cancellationToken);
        }

        // Settlement: invalid Base64 RowVersion, ConcurrencyConflict, CommandConflict, release ConcurrencyConflict & ValidationFailed
        using (var badAllocToken = await admin.PostAsJsonAsync(
                   "/api/v1/sales/settlements/allocate",
                   Allocation("ReceiptVoucher", 31, 40m) with { RowVersion = "%%%" },
                   cancellationToken))
        {
            await AssertProblemAsync(badAllocToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var validAllocWithRowVersion = await admin.PostAsJsonAsync(
                   "/api/v1/sales/settlements/allocate",
                   Allocation("ReceiptVoucher", 31, 40m) with { RowVersion = validRowVersion },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, validAllocWithRowVersion.StatusCode);
        }

        using (var concurrencyAlloc = await admin.PostAsJsonAsync(
                   "/api/v1/sales/settlements/allocate",
                   Allocation("ReceiptVoucher", 31, TestCustomerSettlementStore.ConcurrencyConflictAmount),
                   cancellationToken))
        {
            await AssertProblemAsync(concurrencyAlloc, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        using (var commandConflictAlloc = await admin.PostAsJsonAsync(
                   "/api/v1/sales/settlements/allocate",
                   Allocation("ReceiptVoucher", 31, TestCustomerSettlementStore.CommandConflictAmount),
                   cancellationToken))
        {
            await AssertProblemAsync(commandConflictAlloc, HttpStatusCode.Conflict, "COMMAND_ID_REUSE_MISMATCH", cancellationToken);
        }

        using (var staleRelease = await admin.PostAsJsonAsync(
                   $"/api/v1/sales/settlements/{TestCustomerSettlementStore.StaleAllocationId}/release",
                   new ReleaseCustomerSettlementRequest("Cleanup", validRowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(staleRelease, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        using (var blankReleaseReason = await admin.PostAsJsonAsync(
                   "/api/v1/sales/settlements/700/release",
                   new ReleaseCustomerSettlementRequest("  ", validRowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(blankReleaseReason, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        // Aging: default asOfDate
        using (var defaultAsOfDate = await admin.GetAsync("/api/v1/sales/aging?asOfDate=0001-01-01", cancellationToken))
        {
            await AssertProblemAsync(defaultAsOfDate, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }
    }

    private static async Task<SalesQuotationResponse> TransitionQuotationAsync(
        HttpClient client,
        SalesQuotationResponse quotation,
        string segment,
        string expectedStatus,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/sales/quotations/{quotation.Id}/{segment}",
            new SalesDocumentActionRequest(quotation.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var changed = await response.Content.ReadFromJsonAsync<SalesQuotationResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Quotation response was empty.");
        Assert.Equal(expectedStatus, changed.Status);
        return changed;
    }

    private static async Task<SalesOrderResponse> TransitionOrderAsync(
        HttpClient client,
        SalesOrderResponse order,
        string segment,
        string expectedStatus,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/sales/orders/{order.Id}/{segment}",
            new SalesDocumentActionRequest(order.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var changed = await response.Content.ReadFromJsonAsync<SalesOrderResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Order response was empty.");
        Assert.Equal(expectedStatus, changed.Status);
        return changed;
    }

    private static SaveCustomerSalesProfileRequest Profile(string? rowVersion) =>
        new(
            "Local",
            "JOD",
            30,
            5000m,
            "Advisory",
            true,
            rowVersion);

    private static CreateSalesQuotationRequest Quotation(string number) =>
        new(
            number,
            10,
            ReferenceDate,
            ReferenceDate.AddDays(30),
            "Enterprise license",
            [new SalesQuotationLineRequest(1, "Consulting services", 4100, null, 10m, 2.5m)]);

    private static CreateSalesOrderRequest Order(string number, decimal unitPrice = 2.5m) =>
        new(
            number,
            10,
            null,
            ReferenceDate,
            ReferenceDate.AddDays(14),
            "Enterprise order",
            [new SalesOrderLineRequest(1, "Consulting services", 4100, null, 10m, unitPrice)]);

    private static CreateCustomerDocumentRequest CustomerDocument(string number) =>
        new(
            10,
            "Invoice",
            "Credit",
            number,
            ReferenceDate,
            null,
            null,
            1200,
            "Exclusive",
            [new CustomerDocumentLineRequest(1, null, 4100, 1, null, null, 100m, "Consulting services")]);

    private static AllocateCustomerSettlementRequest Allocation(string sourceKind, long sourceId, decimal amount) =>
        new(Guid.NewGuid(), 500, sourceKind, sourceId, amount, ReferenceDate);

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
        SalesTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "SALES-API-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
