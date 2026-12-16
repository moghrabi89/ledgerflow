using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PurchasingEndpointsTests
{
    private static readonly DateOnly ReferenceDate = new(2026, 12, 10);

    [Fact]
    public async Task PurchasingRoutesRequireTheirDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PurchasingTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);
        using var approver = await AuthenticatedAsync(factory, "purchasing-approver", "Purchasing-Approver-2026!", cancellationToken);
        var rowVersion = Convert.ToBase64String(new byte[8]);
        var action = new PurchasingDocumentActionRequest(rowVersion);

        using (var unauthenticated = await anonymous.GetAsync("/api/v1/purchasing/orders/1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }

        var forbidden = new List<HttpResponseMessage>
        {
            await accountant.GetAsync("/api/v1/purchasing/suppliers/10/profile", cancellationToken),
            await accountant.PutAsJsonAsync("/api/v1/purchasing/suppliers/10/profile", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/requisitions", new { }, cancellationToken),
            await accountant.GetAsync("/api/v1/purchasing/requisitions/1", cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/requisitions/1/submit", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/requisitions/1/approve", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/requisitions/1/reject", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/requisitions/1/return-to-draft", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/requisitions/1/cancel", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/orders", new { }, cancellationToken),
            await accountant.GetAsync("/api/v1/purchasing/orders/1", cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/orders/1/submit", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/orders/1/approve", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/orders/1/return-to-draft", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/orders/1/issue", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/orders/1/cancel", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/orders/1/close", action, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/orders/1/receipts", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/supplier-documents", new { }, cancellationToken),
            await accountant.GetAsync("/api/v1/purchasing/supplier-documents/1", cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/supplier-documents/1/post", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/supplier-documents/1/reverse", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/settlements/allocations", new { }, cancellationToken),
            await accountant.PostAsJsonAsync("/api/v1/purchasing/settlements/allocations/1/release", new { }, cancellationToken),
            await accountant.GetAsync("/api/v1/purchasing/payables/aging?asOfDate=2026-12-10", cancellationToken),
            await approver.PostAsJsonAsync("/api/v1/purchasing/orders/1/submit", action, cancellationToken),
            await approver.PostAsJsonAsync("/api/v1/purchasing/requisitions/1/submit", action, cancellationToken),
            await approver.PostAsJsonAsync("/api/v1/purchasing/supplier-documents/1/post", new { }, cancellationToken)
        };

        try
        {
            Assert.All(forbidden, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
            Assert.Empty(factory.OperationsStore.RequisitionActions);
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
    public async Task SupplierProfileRoutesEnforceNamesAndRowVersions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PurchasingTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "purchasing-admin", "Purchasing-Admin-2026!", cancellationToken);

        using (var missing = await client.GetAsync("/api/v1/purchasing/suppliers/10/profile", cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var numericName = await client.PutAsJsonAsync("/api/v1/purchasing/suppliers/10/profile", Profile(null) with { Origin = "1" }, cancellationToken))
        {
            await AssertProblemAsync(numericName, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var badToken = await client.PutAsJsonAsync("/api/v1/purchasing/suppliers/10/profile", Profile("not-base64"), cancellationToken))
        {
            await AssertProblemAsync(badToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        SupplierPurchasingProfileResponse? created;
        using (var first = await client.PutAsJsonAsync("/api/v1/purchasing/suppliers/10/profile", Profile(null), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            created = await first.Content.ReadFromJsonAsync<SupplierPurchasingProfileResponse>(cancellationToken: cancellationToken);
        }

        Assert.NotNull(created);
        Assert.Equal(10, created.PartyId);
        Assert.Equal("Local", created.Origin);
        Assert.Equal("ThreeWay", created.DefaultMatchingMode);

        using (var replay = await client.PutAsJsonAsync("/api/v1/purchasing/suppliers/10/profile", Profile(null), cancellationToken))
        {
            await AssertProblemAsync(replay, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        using (var updated = await client.PutAsJsonAsync("/api/v1/purchasing/suppliers/10/profile", Profile(created.RowVersion) with { PaymentTermsNetDays = 45 }, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            var profile = await updated.Content.ReadFromJsonAsync<SupplierPurchasingProfileResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(profile);
            Assert.Equal(45, profile.PaymentTermsNetDays);
        }

        using (var read = await client.GetAsync("/api/v1/purchasing/suppliers/10/profile", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }
    }

    [Fact]
    public async Task RequisitionRoutesMapLifecycleActionsAndFailClosedResults()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PurchasingTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "purchasing-admin", "Purchasing-Admin-2026!", cancellationToken);

        PurchaseRequisitionResponse? requisition;
        using (var created = await client.PostAsJsonAsync("/api/v1/purchasing/requisitions", Requisition("REQ-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            requisition = await created.Content.ReadFromJsonAsync<PurchaseRequisitionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(requisition);
            Assert.EndsWith($"/api/v1/purchasing/requisitions/{requisition.Id}", created.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal("Draft", requisition.Status);
        Assert.Equal(Line().LineNo, Assert.Single(requisition.Lines).LineNo);

        using (var invalid = await client.PostAsJsonAsync("/api/v1/purchasing/requisitions", Requisition("REQ-2") with { Description = " " }, cancellationToken))
        {
            await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var duplicate = await client.PostAsJsonAsync("/api/v1/purchasing/requisitions", Requisition(TestPurchasingOperationsStore.DuplicateNumber), cancellationToken))
        {
            await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "PURCHASING_DUPLICATE_NUMBER", cancellationToken);
        }

        using (var badToken = await client.PostAsJsonAsync($"/api/v1/purchasing/requisitions/{requisition.Id}/submit", new PurchasingDocumentActionRequest("%%%"), cancellationToken))
        {
            await AssertProblemAsync(badToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var missing = await client.PostAsJsonAsync("/api/v1/purchasing/requisitions/9999/submit", new PurchasingDocumentActionRequest(requisition.RowVersion), cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        var staleToken = requisition.RowVersion;
        var current = requisition;
        foreach (var (segment, expectedStatus) in new[]
                 {
                     ("submit", "PendingApproval"),
                     ("approve", "Approved"),
                     ("return-to-draft", "Draft"),
                     ("cancel", "Cancelled")
                 })
        {
            using var step = await client.PostAsJsonAsync(
                $"/api/v1/purchasing/requisitions/{current.Id}/{segment}",
                new PurchasingDocumentActionRequest(current.RowVersion),
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, step.StatusCode);
            current = await step.Content.ReadFromJsonAsync<PurchaseRequisitionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Requisition response was empty.");
            Assert.Equal(expectedStatus, current.Status);
        }

        Assert.Equal(
            [
                PurchaseRequisitionAction.Submit,
                PurchaseRequisitionAction.Approve,
                PurchaseRequisitionAction.ReturnToDraft,
                PurchaseRequisitionAction.Cancel
            ],
            factory.OperationsStore.RequisitionActions);

        using (var stale = await client.PostAsJsonAsync($"/api/v1/purchasing/requisitions/{current.Id}/reject", new PurchasingDocumentActionRequest(staleToken), cancellationToken))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        using (var read = await client.GetAsync($"/api/v1/purchasing/requisitions/{current.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var body = await read.Content.ReadFromJsonAsync<PurchaseRequisitionResponse>(cancellationToken: cancellationToken);
            Assert.Equal("Cancelled", body?.Status);
        }

        using (var unknown = await client.GetAsync("/api/v1/purchasing/requisitions/9999", cancellationToken))
        {
            await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }
    }

    [Fact]
    public async Task OrderRoutesEnforceSegregationOfDutiesAndRecordReceipts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PurchasingTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "purchasing-admin", "Purchasing-Admin-2026!", cancellationToken);
        using var approver = await AuthenticatedAsync(factory, "purchasing-approver", "Purchasing-Approver-2026!", cancellationToken);

        PurchaseOrderResponse order;
        using (var created = await admin.PostAsJsonAsync("/api/v1/purchasing/orders", Order("PO-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            order = await created.Content.ReadFromJsonAsync<PurchaseOrderResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Order response was empty.");
            Assert.EndsWith($"/api/v1/purchasing/orders/{order.Id}", created.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal("Draft", order.Status);
        Assert.Equal("JOD", order.CurrencyCode);
        Assert.Equal(25.000m, order.TotalAmount);
        Assert.Equal(5m, order.Tolerance.OverReceiptPercent);
        Assert.Equal(25.000m, Assert.Single(order.Lines).Amount);

        using (var duplicate = await admin.PostAsJsonAsync("/api/v1/purchasing/orders", Order(TestPurchasingOperationsStore.DuplicateNumber), cancellationToken))
        {
            await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "PURCHASING_DUPLICATE_NUMBER", cancellationToken);
        }

        using (var negativePrice = await admin.PostAsJsonAsync("/api/v1/purchasing/orders", Order("PO-2", unitPrice: -1m), cancellationToken))
        {
            await AssertProblemAsync(negativePrice, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        order = await ChangeOrderAsync(admin, order, "submit", "PendingApproval", cancellationToken);

        using (var selfApproval = await admin.PostAsJsonAsync($"/api/v1/purchasing/orders/{order.Id}/approve", new PurchasingDocumentActionRequest(order.RowVersion), cancellationToken))
        {
            await AssertProblemAsync(selfApproval, HttpStatusCode.Conflict, "PURCHASING_SEGREGATION_OF_DUTIES", cancellationToken);
        }

        order = await ChangeOrderAsync(approver, order, "approve", "Approved", cancellationToken);
        var beforeIssue = order;
        order = await ChangeOrderAsync(admin, order, "issue", "Issued", cancellationToken);

        using (var stale = await admin.PostAsJsonAsync(
                   $"/api/v1/purchasing/orders/{order.Id}/receipts",
                   Receipt("GR-1", beforeIssue.RowVersion, beforeIssue.Lines[0].Id),
                   cancellationToken))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT", cancellationToken);
        }

        using (var noLines = await admin.PostAsJsonAsync(
                   $"/api/v1/purchasing/orders/{order.Id}/receipts",
                   Receipt("GR-2", order.RowVersion, order.Lines[0].Id) with { Lines = [] },
                   cancellationToken))
        {
            await AssertProblemAsync(noLines, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var receipt = await admin.PostAsJsonAsync(
                   $"/api/v1/purchasing/orders/{order.Id}/receipts",
                   Receipt("GR-3", order.RowVersion, order.Lines[0].Id),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);
            var body = await receipt.Content.ReadFromJsonAsync<GoodsReceiptResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(body);
            Assert.Equal("GR-3", body.ReceiptNo);
            Assert.Equal(order.Id, body.PurchaseOrderId);
            Assert.Equal("PartiallyReceived", body.OrderStatusAfterReceipt);
        }

        order = await ChangeOrderAsync(admin, order, "close", "Closed", cancellationToken);
        Assert.Equal(
            [
                PurchaseOrderAction.Submit,
                PurchaseOrderAction.Approve,
                PurchaseOrderAction.Issue,
                PurchaseOrderAction.Close
            ],
            factory.OperationsStore.OrderActions);

        using (var read = await admin.GetAsync($"/api/v1/purchasing/orders/{order.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        using (var unknown = await admin.GetAsync("/api/v1/purchasing/orders/9999", cancellationToken))
        {
            await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var approverCanRead = await approver.GetAsync($"/api/v1/purchasing/orders/{order.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, approverCanRead.StatusCode);
        }
    }

    [Fact]
    public async Task SupplierDocumentRoutesMapPostingReversalAndFailClosedResults()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PurchasingTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "purchasing-admin", "Purchasing-Admin-2026!", cancellationToken);

        SupplierDocumentResponse? document;
        using (var created = await client.PostAsJsonAsync("/api/v1/purchasing/supplier-documents", SupplierDocument("INV-1"), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            document = await created.Content.ReadFromJsonAsync<SupplierDocumentResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(document);
            Assert.EndsWith($"/api/v1/purchasing/supplier-documents/{document.Id}", created.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal("Draft", document.Status);
        Assert.Equal("Invoice", document.Kind);
        Assert.Equal(100m, document.GrossAmount);

        using (var numericName = await client.PostAsJsonAsync("/api/v1/purchasing/supplier-documents", SupplierDocument("INV-2") with { Kind = "7" }, cancellationToken))
        {
            await AssertProblemAsync(numericName, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var noLines = await client.PostAsJsonAsync("/api/v1/purchasing/supplier-documents", SupplierDocument("INV-3") with { Lines = [] }, cancellationToken))
        {
            await AssertProblemAsync(noLines, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var duplicate = await client.PostAsJsonAsync("/api/v1/purchasing/supplier-documents", SupplierDocument(TestSupplierDocumentStore.DuplicateInvoiceNumber), cancellationToken))
        {
            await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "SUPPLIER_INVOICE_DUPLICATE", cancellationToken);
        }

        using (var missingCommand = await client.PostAsJsonAsync(
                   $"/api/v1/purchasing/supplier-documents/{document.Id}/post",
                   new PostSupplierDocumentRequest(Guid.Empty, ReferenceDate, document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(missingCommand, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var unknown = await client.PostAsJsonAsync(
                   "/api/v1/purchasing/supplier-documents/9999/post",
                   new PostSupplierDocumentRequest(Guid.NewGuid(), ReferenceDate, document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var locked = await client.PostAsJsonAsync(
                   $"/api/v1/purchasing/supplier-documents/{document.Id}/post",
                   new PostSupplierDocumentRequest(Guid.NewGuid(), TestSupplierDocumentStore.LockedPostingDate, document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(locked, (HttpStatusCode)423, "PERIOD_LOCKED", cancellationToken);
        }

        using (var posted = await client.PostAsJsonAsync(
                   $"/api/v1/purchasing/supplier-documents/{document.Id}/post",
                   new PostSupplierDocumentRequest(Guid.NewGuid(), ReferenceDate, document.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            var outcome = await posted.Content.ReadFromJsonAsync<TaxDocumentPostResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(outcome);
            Assert.Equal("PI-2026-000001", outcome.JournalNo);
            Assert.Equal(16.000m, outcome.TaxAmount);
        }

        using (var read = await client.GetAsync($"/api/v1/purchasing/supplier-documents/{document.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var body = await read.Content.ReadFromJsonAsync<SupplierDocumentResponse>(cancellationToken: cancellationToken);
            Assert.Equal("Posted", body?.Status);
            Assert.Equal(9001, body?.JournalEntryId);
        }

        using (var noReason = await client.PostAsJsonAsync(
                   $"/api/v1/purchasing/supplier-documents/{document.Id}/reverse",
                   new ReverseSupplierDocumentRequest(Guid.NewGuid(), ReferenceDate, " ", document.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(noReason, HttpStatusCode.BadRequest, "REVERSAL_REASON_REQUIRED", cancellationToken);
        }

        using (var reversed = await client.PostAsJsonAsync(
                   $"/api/v1/purchasing/supplier-documents/{document.Id}/reverse",
                   new ReverseSupplierDocumentRequest(Guid.NewGuid(), ReferenceDate, " Wrong supplier ", document.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
            var reversal = await reversed.Content.ReadFromJsonAsync<TaxDocumentReversalResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversal);
            Assert.Equal("RX-2026-000001", reversal.ReversalJournalNo);
            Assert.Equal("Wrong supplier", reversal.Reason);
        }

        using (var unknownDocument = await client.GetAsync("/api/v1/purchasing/supplier-documents/9999", cancellationToken))
        {
            await AssertProblemAsync(unknownDocument, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }
    }

    [Fact]
    public async Task SettlementRoutesAllocateReleaseAndReportAging()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PurchasingTestWebApplicationFactory();
        using var client = await AuthenticatedAsync(factory, "purchasing-admin", "Purchasing-Admin-2026!", cancellationToken);

        SupplierAllocationResponse? allocation;
        using (var created = await client.PostAsJsonAsync("/api/v1/purchasing/settlements/allocations", Allocation("Payment", 31, 40m), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            allocation = await created.Content.ReadFromJsonAsync<SupplierAllocationResponse>(cancellationToken: cancellationToken);
        }

        Assert.NotNull(allocation);
        Assert.Equal("Active", allocation.Status);
        Assert.Equal(31, allocation.PaymentVoucherId);
        Assert.Null(allocation.CreditSupplierDocumentId);

        using (var creditNote = await client.PostAsJsonAsync("/api/v1/purchasing/settlements/allocations", Allocation("CreditNote", 600, 10m), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, creditNote.StatusCode);
            var body = await creditNote.Content.ReadFromJsonAsync<SupplierAllocationResponse>(cancellationToken: cancellationToken);
            Assert.Equal(600, body?.CreditSupplierDocumentId);
        }

        using (var numericName = await client.PostAsJsonAsync("/api/v1/purchasing/settlements/allocations", Allocation("9", 31, 40m), cancellationToken))
        {
            await AssertProblemAsync(numericName, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var selfSettlement = await client.PostAsJsonAsync("/api/v1/purchasing/settlements/allocations", Allocation("CreditNote", 500, 10m), cancellationToken))
        {
            await AssertProblemAsync(selfSettlement, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var rejected = await client.PostAsJsonAsync("/api/v1/purchasing/settlements/allocations", Allocation("Payment", 31, TestSupplierSettlementStore.RejectedAmount), cancellationToken))
        {
            await AssertProblemAsync(rejected, HttpStatusCode.Conflict, "SUPPLIER_SETTLEMENT_ALLOCATION_REJECTED", cancellationToken);
        }

        using (var released = await client.PostAsJsonAsync(
                   $"/api/v1/purchasing/settlements/allocations/{allocation.Id}/release",
                   new ReleaseSupplierAllocationRequest(ReferenceDate, allocation.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, released.StatusCode);
            var body = await released.Content.ReadFromJsonAsync<SupplierAllocationResponse>(cancellationToken: cancellationToken);
            Assert.Equal("Released", body?.Status);
            Assert.Equal(ReferenceDate, body?.ReleasedOn);
        }

        using (var missing = await client.PostAsJsonAsync(
                   $"/api/v1/purchasing/settlements/allocations/{TestSupplierSettlementStore.MissingAllocationId}/release",
                   new ReleaseSupplierAllocationRequest(ReferenceDate, allocation.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND", cancellationToken);
        }

        using (var badToken = await client.PostAsJsonAsync(
                   "/api/v1/purchasing/settlements/allocations/700/release",
                   new ReleaseSupplierAllocationRequest(ReferenceDate, "%%%"),
                   cancellationToken))
        {
            await AssertProblemAsync(badToken, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }

        using (var aging = await client.GetAsync("/api/v1/purchasing/payables/aging?asOfDate=2026-12-15", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, aging.StatusCode);
            var report = await aging.Content.ReadFromJsonAsync<PayablesAgingResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(report);
            Assert.True(report.IsReconciled);
            Assert.Equal(100m, report.OpenDocuments.Total);
            var row = Assert.Single(report.Rows);
            Assert.Equal("Overdue1To30", Assert.Single(row.Documents).Bucket);
        }

        using (var supplierScoped = await client.GetAsync("/api/v1/purchasing/payables/aging?asOfDate=2026-12-15&supplierPartyId=77", cancellationToken))
        {
            var report = await supplierScoped.Content.ReadFromJsonAsync<PayablesAgingResponse>(cancellationToken: cancellationToken);
            Assert.Equal(77, Assert.Single(report!.Rows).SupplierPartyId);
        }

        using (var invalidSupplier = await client.GetAsync("/api/v1/purchasing/payables/aging?asOfDate=2026-12-15&supplierPartyId=0", cancellationToken))
        {
            await AssertProblemAsync(invalidSupplier, HttpStatusCode.BadRequest, "VALIDATION_FAILED", cancellationToken);
        }
    }

    private static async Task<PurchaseOrderResponse> ChangeOrderAsync(
        HttpClient client,
        PurchaseOrderResponse order,
        string segment,
        string expectedStatus,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/purchasing/orders/{order.Id}/{segment}",
            new PurchasingDocumentActionRequest(order.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var changed = await response.Content.ReadFromJsonAsync<PurchaseOrderResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Order response was empty.");
        Assert.Equal(expectedStatus, changed.Status);
        return changed;
    }

    private static SaveSupplierPurchasingProfileRequest Profile(string? rowVersion) =>
        new(
            "Local",
            "JOD",
            30,
            5000m,
            "ThreeWay",
            5m,
            5m,
            2m,
            true,
            rowVersion);

    private static PurchaseRequisitionLineContract Line() =>
        new(1, "Printer paper", 5100, 10m, 2.5m);

    private static CreatePurchaseRequisitionRequest Requisition(string number) =>
        new(number, ReferenceDate, "Office supplies", [Line()]);

    private static CreatePurchaseOrderRequest Order(string number, decimal unitPrice = 2.5m) =>
        new(
            number,
            10,
            null,
            ReferenceDate,
            ReferenceDate.AddDays(14),
            [new PurchaseOrderLineRequest(1, "Printer paper", 5100, null, 10m, unitPrice)]);

    private static RecordGoodsReceiptRequest Receipt(string number, string orderRowVersion, long orderLineId) =>
        new(
            number,
            ReferenceDate,
            "Delivered in full",
            [new GoodsReceiptLineContract(orderLineId, 4m)],
            orderRowVersion);

    private static CreateSupplierDocumentRequest SupplierDocument(string number) =>
        new(
            10,
            "Invoice",
            "Credit",
            number,
            ReferenceDate,
            null,
            null,
            2100,
            "Exclusive",
            [new SupplierDocumentLineRequest(1, null, 5100, 1, null, null, 100m, "Printer paper")]);

    private static AllocateSupplierSettlementRequest Allocation(string sourceKind, long sourceId, decimal amount) =>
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
        PurchasingTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "PURCHASING-API-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
