using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Inventory;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Inventory;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class InventoryEndpointsTests
{
    [Fact]
    public async Task InventoryRoutesRequireAuthenticationAndDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new InventoryTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);

        var unauthenticatedResponses = new List<HttpResponseMessage>
        {
            await anonymous.GetAsync("/api/v1/inventory/items", cancellationToken),
            await anonymous.GetAsync("/api/v1/inventory/warehouses", cancellationToken),
            await anonymous.GetAsync("/api/v1/inventory/valuation-policy?asOfDate=2026-12-31", cancellationToken),
            await anonymous.GetAsync("/api/v1/inventory/valuation-report?asOfDate=2026-12-31", cancellationToken),
            await anonymous.PostAsJsonAsync(
                "/api/v1/inventory/warehouses",
                new CreateWarehouseRequest("WH-ANON", "Anonymous Warehouse", null, null),
                cancellationToken)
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
            await accountant.GetAsync("/api/v1/inventory/items", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/items",
                new CreateInventoryItemRequest(
                    "SKU-001",
                    "Widget A",
                    "GENERAL",
                    "EA",
                    true,
                    "None",
                    1310,
                    5110,
                    5120,
                    2130,
                    10m,
                    50m,
                    90,
                    180),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/items/1/uom-conversions",
                new AddUomConversionRequest("BOX", 10m),
                cancellationToken),
            await accountant.GetAsync("/api/v1/inventory/warehouses", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/warehouses",
                new CreateWarehouseRequest("WH-MAIN", "Main Warehouse", null, null),
                cancellationToken),
            await accountant.GetAsync("/api/v1/inventory/valuation-policy?asOfDate=2026-12-31", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/valuation-policy",
                new SetValuationPolicyRequest(new DateOnly(2026, 1, 1), "WeightedAverage", false, "Initial policy"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/movements/receipts",
                new PostStockReceiptRequest(
                    Guid.NewGuid(),
                    1,
                    1,
                    new DateOnly(2026, 12, 10),
                    10m,
                    "EA",
                    5.000m,
                    "JOD",
                    1m,
                    0m,
                    2130,
                    null,
                    null,
                    null,
                    null,
                    "Initial receipt"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/movements/issues",
                new PostStockIssueRequest(
                    Guid.NewGuid(),
                    1,
                    1,
                    new DateOnly(2026, 12, 11),
                    2m,
                    "EA",
                    null,
                    null,
                    "Sales issue"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/movements/transfers",
                new PostStockTransferRequest(
                    Guid.NewGuid(),
                    1,
                    2,
                    1,
                    new DateOnly(2026, 12, 12),
                    2m,
                    "EA",
                    "Inter-warehouse transfer"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/movements/adjustments",
                new PostStockAdjustmentRequest(
                    Guid.NewGuid(),
                    1,
                    1,
                    new DateOnly(2026, 12, 13),
                    1m,
                    "EA",
                    5.000m,
                    "Cycle adjustment"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/movements/returns",
                new PostPartialReturnRequest(
                    Guid.NewGuid(),
                    "SalesReturn",
                    1,
                    1,
                    new DateOnly(2026, 12, 14),
                    1m,
                    "EA",
                    5.000m,
                    5110,
                    null,
                    "Customer return"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/movements/1/reverse",
                new ReverseStockMovementRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 12, 15),
                    "Correction",
                    rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/inventory/physical-counts",
                new RecordPhysicalCountRequest(
                    Guid.NewGuid(),
                    1,
                    1,
                    new DateOnly(2026, 12, 20),
                    8m,
                    "Year-end count"),
                cancellationToken),
            await accountant.GetAsync("/api/v1/inventory/valuation-report?asOfDate=2026-12-31", cancellationToken)
        };

        try
        {
            Assert.Equal(15, forbidden.Count);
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
    public async Task DomainValidationConflictAndNotFoundErrorsReturnRfc9457ProblemDetails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new InventoryTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "inventory-admin", "Inventory-Admin-2026!", cancellationToken);

        // 404 when no valuation policy is configured
        using (var noPolicy = await admin.GetAsync("/api/v1/inventory/valuation-policy?asOfDate=2026-12-31", cancellationToken))
        {
            await AssertProblemAsync(noPolicy, HttpStatusCode.NotFound, "INV_VALUATION_POLICY_NOT_FOUND", cancellationToken);
        }

        // 400 for invalid enum values
        using (var badTracking = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/items",
                   new CreateInventoryItemRequest(
                       "SKU-BAD",
                       "Bad Tracking",
                       null,
                       "EA",
                       true,
                       "RfidTag",
                       1310,
                       5110,
                       5120,
                       2130,
                       0m,
                       0m,
                       90,
                       180),
                   cancellationToken))
        {
            await AssertProblemAsync(badTracking, HttpStatusCode.BadRequest, "INV_INVALID_TRACKING_MODE", cancellationToken);
        }

        using (var badMethod = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/valuation-policy",
                   new SetValuationPolicyRequest(new DateOnly(2026, 1, 1), "Lifo", false, null),
                   cancellationToken))
        {
            await AssertProblemAsync(badMethod, HttpStatusCode.BadRequest, "INV_INVALID_VALUATION_METHOD", cancellationToken);
        }

        using (var badReturnKind = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/returns",
                   new PostPartialReturnRequest(
                       Guid.NewGuid(),
                       "UnknownReturn",
                       1,
                       1,
                       new DateOnly(2026, 12, 14),
                       1m,
                       "EA",
                       5.000m,
                       5110,
                       null,
                       "Invalid return kind"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                badReturnKind,
                HttpStatusCode.BadRequest,
                InventoryService.InvalidReturnKindErrorCode,
                cancellationToken);
        }

        // 422 for missing GL account
        using (var missingGl = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/items",
                   new CreateInventoryItemRequest(
                       "SKU-MISSING-GL",
                       "Missing GL Item",
                       null,
                       "EA",
                       true,
                       "None",
                       9999,
                       5110,
                       5120,
                       2130,
                       0m,
                       0m,
                       90,
                       180),
                   cancellationToken))
        {
            await AssertProblemAsync(
                missingGl,
                HttpStatusCode.UnprocessableEntity,
                InventoryService.GlAccountNotFoundErrorCode,
                cancellationToken);
        }

        // Create item, warehouse, and policy so we can test 409 conflict scenarios
        InventoryItemResponse item;
        using (var createdItem = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/items",
                   new CreateInventoryItemRequest(
                       "SKU-100",
                       "Industrial Bolt",
                       "HARDWARE",
                       "EA",
                       true,
                       "None",
                       1310,
                       5110,
                       5120,
                       2130,
                       10m,
                       50m,
                       90,
                       180),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createdItem.StatusCode);
            item = await createdItem.Content.ReadFromJsonAsync<InventoryItemResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Item response was empty.");
        }

        // 409 for duplicate SKU
        using (var duplicateSku = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/items",
                   new CreateInventoryItemRequest(
                       "SKU-100",
                       "Duplicate Bolt",
                       "HARDWARE",
                       "EA",
                       true,
                       "None",
                       1310,
                       5110,
                       5120,
                       2130,
                       10m,
                       50m,
                       90,
                       180),
                   cancellationToken))
        {
            await AssertProblemAsync(duplicateSku, HttpStatusCode.Conflict, "INV_DUPLICATE_SKU", cancellationToken);
        }

        WarehouseResponse warehouse;
        using (var createdWarehouse = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/warehouses",
                   new CreateWarehouseRequest("WH-01", "Central Warehouse", null, null),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createdWarehouse.StatusCode);
            warehouse = await createdWarehouse.Content.ReadFromJsonAsync<WarehouseResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Warehouse response was empty.");
        }

        using (var setPolicy = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/valuation-policy",
                   new SetValuationPolicyRequest(new DateOnly(2026, 1, 1), "WeightedAverage", false, "Default WAC"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, setPolicy.StatusCode);
        }

        // 409 for negative stock blocked
        using (var negativeIssue = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/issues",
                   new PostStockIssueRequest(
                       Guid.NewGuid(),
                       warehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 10),
                       5m,
                       "EA",
                       null,
                       null,
                       "Issue without stock"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                negativeIssue,
                HttpStatusCode.Conflict,
                InventoryCostingEngine.NegativeStockBlockedErrorCode,
                cancellationToken);
        }

        // 404 from KeyNotFoundException path when store throws KeyNotFoundException
        factory.InventoryStore.ThrowKeyNotFoundOnNextReverse = true;
        using (var postedReceipt = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/receipts",
                   new PostStockReceiptRequest(
                       Guid.NewGuid(),
                       warehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 10),
                       10m,
                       "EA",
                       5.000m,
                       "JOD",
                       1m,
                       0m,
                       2130,
                       null,
                       null,
                       null,
                       null,
                       "Seed receipt"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, postedReceipt.StatusCode);
            var entry = await postedReceipt.Content.ReadFromJsonAsync<StockLedgerEntryResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Receipt response was empty.");

            using var notFoundReverse = await admin.PostAsJsonAsync(
                $"/api/v1/inventory/movements/{entry.Id}/reverse",
                new ReverseStockMovementRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 12, 11),
                    "Test not found mapping",
                    entry.RowVersion),
                cancellationToken);
            await AssertProblemAsync(
                notFoundReverse,
                HttpStatusCode.NotFound,
                "INV_RESOURCE_NOT_FOUND",
                cancellationToken);
        }

        // 409 for retroactive valuation policy change after posted movement
        using (var retroactivePolicy = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/valuation-policy",
                   new SetValuationPolicyRequest(new DateOnly(2026, 12, 10), "Fifo", false, "Retroactive switch"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                retroactivePolicy,
                HttpStatusCode.Conflict,
                ValuationPolicyRules.RetroactivePolicyChangeBlockedErrorCode,
                cancellationToken);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksMutatingInventoryRoutesWith503()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new InventoryTestWebApplicationFactory(maintenanceModeEnabled: true);
        using var admin = await AuthenticatedAsync(factory, "inventory-admin", "Inventory-Admin-2026!", cancellationToken);

        using (var createItem = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/items",
                   new CreateInventoryItemRequest(
                       "SKU-MAINT",
                       "Blocked Item",
                       null,
                       "EA",
                       true,
                       "None",
                       1310,
                       5110,
                       5120,
                       2130,
                       0m,
                       0m,
                       90,
                       180),
                   cancellationToken))
        {
            await AssertProblemAsync(
                createItem,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        using (var postReceipt = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/receipts",
                   new PostStockReceiptRequest(
                       Guid.NewGuid(),
                       1,
                       1,
                       new DateOnly(2026, 12, 20),
                       10m,
                       "EA",
                       5.000m,
                       "JOD",
                       1m,
                       0m,
                       2130,
                       null,
                       null,
                       null,
                       null,
                       "Blocked receipt"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                postReceipt,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        using (var physicalCount = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/physical-counts",
                   new RecordPhysicalCountRequest(
                       Guid.NewGuid(),
                       1,
                       1,
                       new DateOnly(2026, 12, 20),
                       5m,
                       "Blocked count"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                physicalCount,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        using (var listItems = await admin.GetAsync("/api/v1/inventory/items", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listItems.StatusCode);
        }
    }

    [Fact]
    public async Task InventoryEndToEndMasterMovementsCountReversalAndValuationReportWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new InventoryTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "inventory-admin", "Inventory-Admin-2026!", cancellationToken);

        // 1. Create item & list items
        InventoryItemResponse item;
        using (var createItem = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/items",
                   new CreateInventoryItemRequest(
                       "SKU-E2E-01",
                       "Copper Valve",
                       "PLUMBING",
                       "EA",
                       true,
                       "None",
                       1310,
                       5110,
                       5120,
                       2130,
                       20m,
                       100m,
                       90,
                       180),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createItem.StatusCode);
            item = await createItem.Content.ReadFromJsonAsync<InventoryItemResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Item response was empty.");
        }

        Assert.Equal("SKU-E2E-01", item.Sku);
        Assert.Equal("EA", item.BaseUomCode);

        using (var listItems = await admin.GetAsync("/api/v1/inventory/items", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listItems.StatusCode);
            var items = await listItems.Content.ReadFromJsonAsync<InventoryItemResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(items);
            Assert.Single(items);
        }

        // 2. Add UOM conversion (1 BOX = 10 EA)
        using (var addUom = await admin.PostAsJsonAsync(
                   $"/api/v1/inventory/items/{item.Id}/uom-conversions",
                   new AddUomConversionRequest("BOX", 10m),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, addUom.StatusCode);
            var uom = await addUom.Content.ReadFromJsonAsync<UomConversionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(uom);
            Assert.Equal("BOX", uom.UomCode);
            Assert.Equal(10m, uom.ConversionFactor);
        }

        // 3. Create two warehouses & list warehouses
        WarehouseResponse mainWarehouse;
        using (var createWh1 = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/warehouses",
                   new CreateWarehouseRequest("WH-MAIN", "Main Depot", null, null),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createWh1.StatusCode);
            mainWarehouse = await createWh1.Content.ReadFromJsonAsync<WarehouseResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Main warehouse response was empty.");
        }

        WarehouseResponse branchWarehouse;
        using (var createWh2 = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/warehouses",
                   new CreateWarehouseRequest("WH-BRANCH", "Branch Depot", null, null),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createWh2.StatusCode);
            branchWarehouse = await createWh2.Content.ReadFromJsonAsync<WarehouseResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Branch warehouse response was empty.");
        }

        using (var listWh = await admin.GetAsync("/api/v1/inventory/warehouses", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listWh.StatusCode);
            var warehouses = await listWh.Content.ReadFromJsonAsync<WarehouseResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(warehouses);
            Assert.Equal(2, warehouses.Length);
        }

        // 4. Set & get valuation policy
        using (var setPolicy = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/valuation-policy",
                   new SetValuationPolicyRequest(new DateOnly(2026, 1, 1), "WeightedAverage", false, "FY2026 WAC"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, setPolicy.StatusCode);
            var policy = await setPolicy.Content.ReadFromJsonAsync<ValuationPolicyResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(policy);
            Assert.Equal("WeightedAverage", policy.ValuationMethod);
        }

        using (var getPolicy = await admin.GetAsync("/api/v1/inventory/valuation-policy?asOfDate=2026-12-31", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getPolicy.StatusCode);
            var activePolicy = await getPolicy.Content.ReadFromJsonAsync<ValuationPolicyResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(activePolicy);
            Assert.Equal("WeightedAverage", activePolicy.ValuationMethod);
        }

        // 5. Post receipt: 5 BOX (= 50 EA) @ 10.000 JOD/EA + 50.000 landed cost -> 550.000 JOD (avg 11.000/EA)
        StockLedgerEntryResponse receiptEntry;
        using (var receiptResp = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/receipts",
                   new PostStockReceiptRequest(
                       Guid.NewGuid(),
                       mainWarehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 1),
                       5m,
                       "BOX",
                       10.000m,
                       "JOD",
                       1m,
                       50.000m,
                       2130,
                       null,
                       null,
                       null,
                       null,
                       "Initial stock receipt"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, receiptResp.StatusCode);
            receiptEntry = await receiptResp.Content.ReadFromJsonAsync<StockLedgerEntryResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Receipt entry was empty.");
        }

        Assert.Equal("Receipt", receiptEntry.MovementType);
        Assert.Equal(50m, receiptEntry.QuantityBaseUom);
        Assert.Equal(550.000m, receiptEntry.TotalCostBase);
        Assert.Equal("Posted", receiptEntry.Status);

        // 6. Post issue: 10 EA from WH-MAIN -> remaining 40 EA @ 440.000 JOD
        using (var issueResp = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/issues",
                   new PostStockIssueRequest(
                       Guid.NewGuid(),
                       mainWarehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 5),
                       10m,
                       "EA",
                       null,
                       null,
                       "Customer shipment"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, issueResp.StatusCode);
            var issue = await issueResp.Content.ReadFromJsonAsync<StockLedgerEntryResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(issue);
            Assert.Equal("Issue", issue.MovementType);
            Assert.Equal(110.000m, issue.TotalCostBase);
        }

        // 7. Post transfer: 10 EA from WH-MAIN to WH-BRANCH -> WH-MAIN 30 EA (330.000), WH-BRANCH 10 EA (110.000)
        using (var transferResp = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/transfers",
                   new PostStockTransferRequest(
                       Guid.NewGuid(),
                       mainWarehouse.Id,
                       branchWarehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 8),
                       10m,
                       "EA",
                       "Replenish branch depot"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, transferResp.StatusCode);
            var transfer = await transferResp.Content.ReadFromJsonAsync<StockTransferResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(transfer);
            Assert.Equal("TransferOut", transfer.TransferOut.MovementType);
            Assert.Equal("TransferIn", transfer.TransferIn.MovementType);
            Assert.Equal(110.000m, transfer.TransferOut.TotalCostBase);
            Assert.Equal(110.000m, transfer.TransferIn.TotalCostBase);
        }

        // 8. Post adjustment: +5 EA to WH-MAIN @ 11.000 -> WH-MAIN 35 EA (385.000)
        StockLedgerEntryResponse adjustmentEntry;
        using (var adjResp = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/adjustments",
                   new PostStockAdjustmentRequest(
                       Guid.NewGuid(),
                       mainWarehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 10),
                       5m,
                       "EA",
                       11.000m,
                       "Found extra stock"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, adjResp.StatusCode);
            adjustmentEntry = await adjResp.Content.ReadFromJsonAsync<StockLedgerEntryResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Adjustment entry was empty.");
        }

        Assert.Equal("AdjustmentIncrease", adjustmentEntry.MovementType);
        Assert.Equal(55.000m, adjustmentEntry.TotalCostBase);

        // 9. Post partial returns: SalesReturn +2 EA to WH-MAIN -> 37 EA (407.000), PurchaseReturn -2 EA -> 35 EA (385.000)
        using (var salesReturnResp = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/returns",
                   new PostPartialReturnRequest(
                       Guid.NewGuid(),
                       "SalesReturn",
                       mainWarehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 12),
                       2m,
                       "EA",
                       11.000m,
                       5110,
                       null,
                       "Customer partial return"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, salesReturnResp.StatusCode);
            var salesReturn = await salesReturnResp.Content.ReadFromJsonAsync<StockLedgerEntryResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(salesReturn);
            Assert.Equal("SalesReturn", salesReturn.MovementType);
        }

        using (var purchaseReturnResp = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/movements/returns",
                   new PostPartialReturnRequest(
                       Guid.NewGuid(),
                       "PurchaseReturn",
                       mainWarehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 13),
                       2m,
                       "EA",
                       11.000m,
                       2130,
                       null,
                       "Vendor defective return"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, purchaseReturnResp.StatusCode);
            var purchaseReturn = await purchaseReturnResp.Content.ReadFromJsonAsync<StockLedgerEntryResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(purchaseReturn);
            Assert.Equal("PurchaseReturn", purchaseReturn.MovementType);
        }

        // 10. Record physical count on WH-MAIN: system 35 EA, counted 30 EA -> variance -5 EA (-55.000)
        using (var countResp = await admin.PostAsJsonAsync(
                   "/api/v1/inventory/physical-counts",
                   new RecordPhysicalCountRequest(
                       Guid.NewGuid(),
                       mainWarehouse.Id,
                       item.Id,
                       new DateOnly(2026, 12, 20),
                       30m,
                       "Annual physical count"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, countResp.StatusCode);
            var count = await countResp.Content.ReadFromJsonAsync<PhysicalCountResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(count);
            Assert.Equal(35m, count.SystemQuantity);
            Assert.Equal(30m, count.CountedQuantity);
            Assert.Equal(-5m, count.VarianceQuantity);
            Assert.Equal(-55.000m, count.VarianceValueBase);
            Assert.Equal("Posted", count.Status);
        }

        // 11. Reverse the +5 EA adjustment entry -> WH-MAIN 25 EA (275.000)
        using (var reverseResp = await admin.PostAsJsonAsync(
                   $"/api/v1/inventory/movements/{adjustmentEntry.Id}/reverse",
                   new ReverseStockMovementRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 12, 21),
                       "Duplicate stock count adjustment",
                       adjustmentEntry.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reverseResp.StatusCode);
            var reversed = await reverseResp.Content.ReadFromJsonAsync<StockLedgerEntryResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversed);
            Assert.Equal("Reversed", reversed.Status);
        }

        // 12. Get valuation report: WH-MAIN 25 EA (275.000) + WH-BRANCH 10 EA (110.000) = 385.000 JOD, reconciled with GL
        using (var reportResp = await admin.GetAsync("/api/v1/inventory/valuation-report?asOfDate=2026-12-31", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reportResp.StatusCode);
            var report = await reportResp.Content.ReadFromJsonAsync<InventoryValuationReportResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(report);
            Assert.Equal("JOD", report.BaseCurrencyCode);
            Assert.Equal("WeightedAverage", report.ActiveValuationMethod);
            Assert.Equal(385.000m, report.TotalSubledgerValuation);
            Assert.Equal(385.000m, report.GlInventoryControlBalance);
            Assert.Equal(0m, report.ReconciliationDifference);
            Assert.True(report.IsReconciled);
            Assert.Equal(2, report.Items.Count);
        }
    }

    private static async Task<HttpClient> AuthenticatedAsync(
        InventoryTestWebApplicationFactory factory,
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

    private sealed class InventoryTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;

        public InventoryTestWebApplicationFactory(bool maintenanceModeEnabled = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            var passwordHasher = new AspNetPasswordHashService();
            IdentityStore = new InventoryTestSecurityIdentityStore(Store, passwordHasher);
        }

        public InventoryTestSecurityIdentityStore IdentityStore { get; }

        public InMemoryInventoryStore InventoryStore { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserIdentityStore>();
                services.AddSingleton<IUserIdentityStore>(IdentityStore);
                services.RemoveAll<IInventoryStore>();
                services.AddSingleton<IInventoryStore>(InventoryStore);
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

    private sealed class InventoryTestSecurityIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public InventoryTestSecurityIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [401] = new(
                    401,
                    1,
                    "inventory-admin",
                    "Inventory Administrator",
                    passwordHasher.HashPassword("Inventory-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.InventoryView,
                        PermissionKeys.InventoryManage,
                        PermissionKeys.InventoryTransact,
                        PermissionKeys.InventoryAdjust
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

    private sealed class InMemoryInventoryStore : IInventoryStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<long, InventoryGlAccountInfo> _glAccounts = new()
        {
            [1310] = new(1310, "1310", "Inventory Asset", true, true, false, false),
            [2130] = new(2130, "2130", "GRNI Clearing", true, true, false, false),
            [5110] = new(5110, "5110", "Cost of Goods Sold", true, true, false, false),
            [5120] = new(5120, "5120", "Inventory Variance", true, true, false, false)
        };
        private readonly Dictionary<long, InventoryItemRecord> _items = [];
        private readonly List<InventoryUomConversionRecord> _uomConversions = [];
        private readonly Dictionary<long, WarehouseRecord> _warehouses = [];
        private readonly List<InventoryValuationPolicyRecord> _policies = [];
        private readonly Dictionary<(long WarehouseId, long ItemId), StockBalanceRecord> _balances = [];
        private readonly Dictionary<long, StockLedgerEntryRecord> _ledgerEntries = [];
        private readonly Dictionary<long, PhysicalInventoryCountRecord> _physicalCounts = [];

        private long _nextItemId = 10;
        private long _nextUomId = 100;
        private long _nextWarehouseId = 200;
        private long _nextPolicyId = 300;
        private long _nextBalanceId = 400;
        private long _nextEntryId = 500;
        private long _nextCountId = 600;
        private long _nextJournalId = 9000;
        private long _rowVersionCounter = 1;

        public bool ThrowKeyNotFoundOnNextReverse { get; set; }

        public Task<InventoryCompanyContext?> GetCompanyContextAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<InventoryCompanyContext?>(
                companyId == 1 ? new InventoryCompanyContext(1, "JOD", 3) : null);

        public Task<InventoryCurrencyInfo?> GetCurrencyAsync(
            long companyId,
            string currencyCode,
            CancellationToken cancellationToken)
        {
            if (companyId != 1)
            {
                return Task.FromResult<InventoryCurrencyInfo?>(null);
            }

            return currencyCode.ToUpperInvariant() switch
            {
                "JOD" => Task.FromResult<InventoryCurrencyInfo?>(new InventoryCurrencyInfo("JOD", 3, true)),
                "USD" => Task.FromResult<InventoryCurrencyInfo?>(new InventoryCurrencyInfo("USD", 2, true)),
                _ => Task.FromResult<InventoryCurrencyInfo?>(null)
            };
        }

        public Task<decimal?> GetActiveExchangeRateAsync(
            long companyId,
            string transactionCurrencyCode,
            string baseCurrencyCode,
            DateOnly effectiveDate,
            CancellationToken cancellationToken) =>
            Task.FromResult<decimal?>(null);

        public Task<InventoryGlAccountInfo?> GetGlAccountAsync(
            long companyId,
            long glAccountId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(companyId == 1 ? _glAccounts.GetValueOrDefault(glAccountId) : null);
            }
        }

        public Task<InventoryItemRecord?> GetItemByIdAsync(
            long companyId,
            long itemId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _items.TryGetValue(itemId, out var item) && item.CompanyId == companyId ? item : null);
            }
        }

        public Task<IReadOnlyList<InventoryItemRecord>> ListItemsAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<InventoryItemRecord> result = _items.Values
                    .Where(i => i.CompanyId == companyId)
                    .OrderBy(i => i.Id)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<InventoryItemRecord> CreateItemAsync(
            InventoryItemRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_items.Values.Any(i =>
                        i.CompanyId == record.CompanyId &&
                        string.Equals(i.Sku, record.Sku, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InventoryDomainException(
                        "INV_DUPLICATE_SKU",
                        $"An inventory item with SKU '{record.Sku}' already exists.");
                }

                record.Id = ++_nextItemId;
                record.RowVersion = NextRowVersion();
                _items[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<InventoryUomConversionRecord?> GetUomConversionAsync(
            long companyId,
            long itemId,
            string uomCode,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var found = _uomConversions.SingleOrDefault(u =>
                    u.CompanyId == companyId &&
                    u.ItemId == itemId &&
                    string.Equals(u.UomCode, uomCode, StringComparison.OrdinalIgnoreCase));
                return Task.FromResult(found);
            }
        }

        public Task<InventoryUomConversionRecord> AddUomConversionAsync(
            InventoryUomConversionRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = ++_nextUomId;
                record.RowVersion = NextRowVersion();
                _uomConversions.Add(record);
                return Task.FromResult(record);
            }
        }

        public Task<WarehouseRecord?> GetWarehouseByIdAsync(
            long companyId,
            long warehouseId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _warehouses.TryGetValue(warehouseId, out var wh) && wh.CompanyId == companyId ? wh : null);
            }
        }

        public Task<IReadOnlyList<WarehouseRecord>> ListWarehousesAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<WarehouseRecord> result = _warehouses.Values
                    .Where(w => w.CompanyId == companyId)
                    .OrderBy(w => w.Id)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<WarehouseRecord> CreateWarehouseAsync(
            WarehouseRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = ++_nextWarehouseId;
                record.RowVersion = NextRowVersion();
                _warehouses[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<IReadOnlyList<InventoryValuationPolicyRecord>> ListValuationPoliciesAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<InventoryValuationPolicyRecord> result = _policies
                    .Where(p => p.CompanyId == companyId)
                    .OrderBy(p => p.EffectiveFromDate)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<DateOnly?> GetLastPostedMovementDateAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var last = _ledgerEntries.Values
                    .Where(e => e.CompanyId == companyId && e.Status == (int)InventoryDocumentStatus.Posted)
                    .Select(e => e.MovementDate)
                    .OrderDescending()
                    .FirstOrDefault();
                return Task.FromResult<DateOnly?>(last == default ? null : last);
            }
        }

        public Task<InventoryValuationPolicyRecord> SetValuationPolicyAsync(
            InventoryValuationPolicyRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = ++_nextPolicyId;
                record.RowVersion = NextRowVersion();
                _policies.Add(record);
                return Task.FromResult(record);
            }
        }

        public Task<StockLedgerEntryRecord?> GetLedgerEntryByIdAsync(
            long companyId,
            long entryId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _ledgerEntries.TryGetValue(entryId, out var entry) && entry.CompanyId == companyId
                        ? entry
                        : null);
            }
        }

        public Task<StockBalanceRecord?> GetStockBalanceAsync(
            long companyId,
            long warehouseId,
            long itemId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_balances.GetValueOrDefault((warehouseId, itemId)));
            }
        }

        public Task<StockLedgerEntryRecord> PostReceiptAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            DateOnly movementDate,
            decimal quantityBaseUom,
            decimal enteredQuantity,
            string enteredUomCode,
            decimal unitCostInTxCurrency,
            string currencyCode,
            decimal exchangeRate,
            decimal landedCostBase,
            long offsetAccountId,
            string? batchOrSerialNumber,
            DateOnly? expiryDate,
            long? goodsReceiptLineId,
            long? supplierDocumentLineId,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var balance = GetOrCreateBalance(companyId, warehouse.Id, item.Id, occurredAtUtc);
                var result = InventoryCostingEngine.ApplyReceipt(
                    balance.QuantityOnHand,
                    balance.TotalCostValue,
                    quantityBaseUom,
                    unitCostInTxCurrency,
                    exchangeRate,
                    landedCostBase,
                    baseCurrencyScale);

                balance.QuantityOnHand = result.QuantityOnHand;
                balance.TotalCostValue = result.TotalCostValue;
                balance.AverageUnitCost = result.AverageUnitCost;
                balance.LastMovementAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                var id = ++_nextEntryId;
                var entry = new StockLedgerEntryRecord
                {
                    Id = id,
                    CompanyId = companyId,
                    DocumentNumber = string.Create(CultureInfo.InvariantCulture, $"RCP-{id:D6}"),
                    MovementType = (int)StockMovementType.Receipt,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    MovementDate = movementDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = result.TotalReceiptCostBase / quantityBaseUom,
                    TotalCostBase = result.TotalReceiptCostBase,
                    CurrencyCode = currencyCode,
                    ExchangeRate = exchangeRate,
                    LandedCostBase = result.LandedCostBase,
                    BatchOrSerialNumber = batchOrSerialNumber,
                    JournalEntryId = ++_nextJournalId,
                    GoodsReceiptLineId = goodsReceiptLineId,
                    SupplierDocumentLineId = supplierDocumentLineId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[id] = entry;
                return Task.FromResult(entry);
            }
        }

        public Task<StockLedgerEntryRecord> PostIssueAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly movementDate,
            decimal quantityBaseUom,
            decimal enteredQuantity,
            string enteredUomCode,
            long? customerDocumentLineId,
            string? batchOrSerialNumber,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var balance = GetOrCreateBalance(companyId, warehouse.Id, item.Id, occurredAtUtc);
                var result = InventoryCostingEngine.ApplyIssue(
                    balance.QuantityOnHand,
                    balance.TotalCostValue,
                    quantityBaseUom,
                    effectivePolicy.AllowNegativeStock,
                    baseCurrencyScale);

                balance.QuantityOnHand = result.QuantityOnHand;
                balance.TotalCostValue = result.TotalCostValue;
                balance.AverageUnitCost = result.AverageUnitCost;
                balance.LastMovementAtUtc = occurredAtUtc;
                balance.LastIssueAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                var id = ++_nextEntryId;
                var entry = new StockLedgerEntryRecord
                {
                    Id = id,
                    CompanyId = companyId,
                    DocumentNumber = string.Create(CultureInfo.InvariantCulture, $"ISS-{id:D6}"),
                    MovementType = (int)StockMovementType.Issue,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    MovementDate = movementDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = result.EffectiveUnitCostBase,
                    TotalCostBase = result.IssueTotalCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    BatchOrSerialNumber = batchOrSerialNumber,
                    JournalEntryId = ++_nextJournalId,
                    CustomerDocumentLineId = customerDocumentLineId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[id] = entry;
                return Task.FromResult(entry);
            }
        }

        public Task<(StockLedgerEntryRecord TransferOut, StockLedgerEntryRecord TransferIn)> PostTransferAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord sourceWarehouse,
            WarehouseRecord destinationWarehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly transferDate,
            decimal quantityBaseUom,
            decimal enteredQuantity,
            string enteredUomCode,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var sourceBalance = GetOrCreateBalance(companyId, sourceWarehouse.Id, item.Id, occurredAtUtc);
                var issueResult = InventoryCostingEngine.ApplyIssue(
                    sourceBalance.QuantityOnHand,
                    sourceBalance.TotalCostValue,
                    quantityBaseUom,
                    effectivePolicy.AllowNegativeStock,
                    baseCurrencyScale);

                sourceBalance.QuantityOnHand = issueResult.QuantityOnHand;
                sourceBalance.TotalCostValue = issueResult.TotalCostValue;
                sourceBalance.AverageUnitCost = issueResult.AverageUnitCost;
                sourceBalance.LastMovementAtUtc = occurredAtUtc;
                sourceBalance.UpdatedAtUtc = occurredAtUtc;
                sourceBalance.RowVersion = NextRowVersion();

                var destBalance = GetOrCreateBalance(companyId, destinationWarehouse.Id, item.Id, occurredAtUtc);
                var receiptResult = InventoryCostingEngine.ApplyReceipt(
                    destBalance.QuantityOnHand,
                    destBalance.TotalCostValue,
                    quantityBaseUom,
                    issueResult.EffectiveUnitCostBase,
                    1m,
                    0m,
                    baseCurrencyScale);

                destBalance.QuantityOnHand = receiptResult.QuantityOnHand;
                destBalance.TotalCostValue = receiptResult.TotalCostValue;
                destBalance.AverageUnitCost = receiptResult.AverageUnitCost;
                destBalance.LastMovementAtUtc = occurredAtUtc;
                destBalance.UpdatedAtUtc = occurredAtUtc;
                destBalance.RowVersion = NextRowVersion();

                var journalId = ++_nextJournalId;
                var outId = ++_nextEntryId;
                var transferOut = new StockLedgerEntryRecord
                {
                    Id = outId,
                    CompanyId = companyId,
                    DocumentNumber = string.Create(CultureInfo.InvariantCulture, $"TRO-{outId:D6}"),
                    MovementType = (int)StockMovementType.TransferOut,
                    WarehouseId = sourceWarehouse.Id,
                    ItemId = item.Id,
                    MovementDate = transferDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = issueResult.EffectiveUnitCostBase,
                    TotalCostBase = issueResult.IssueTotalCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    JournalEntryId = journalId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[outId] = transferOut;

                var inId = ++_nextEntryId;
                var transferIn = new StockLedgerEntryRecord
                {
                    Id = inId,
                    CompanyId = companyId,
                    DocumentNumber = string.Create(CultureInfo.InvariantCulture, $"TRI-{inId:D6}"),
                    MovementType = (int)StockMovementType.TransferIn,
                    WarehouseId = destinationWarehouse.Id,
                    ItemId = item.Id,
                    MovementDate = transferDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = issueResult.EffectiveUnitCostBase,
                    TotalCostBase = receiptResult.TotalReceiptCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    JournalEntryId = journalId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[inId] = transferIn;

                return Task.FromResult((transferOut, transferIn));
            }
        }

        public Task<StockLedgerEntryRecord> PostAdjustmentAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly adjustmentDate,
            decimal quantityDeltaBaseUom,
            decimal enteredQuantityDelta,
            string enteredUomCode,
            decimal? unitCostBaseIfIncrease,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var balance = GetOrCreateBalance(companyId, warehouse.Id, item.Id, occurredAtUtc);
                decimal totalCostBase;
                decimal unitCostBase;
                StockMovementType movementType;

                if (quantityDeltaBaseUom > 0m)
                {
                    var effectiveUnitCost = unitCostBaseIfIncrease ?? balance.AverageUnitCost;
                    var result = InventoryCostingEngine.ApplyReceipt(
                        balance.QuantityOnHand,
                        balance.TotalCostValue,
                        quantityDeltaBaseUom,
                        effectiveUnitCost,
                        1m,
                        0m,
                        baseCurrencyScale);

                    balance.QuantityOnHand = result.QuantityOnHand;
                    balance.TotalCostValue = result.TotalCostValue;
                    balance.AverageUnitCost = result.AverageUnitCost;
                    totalCostBase = result.TotalReceiptCostBase;
                    unitCostBase = effectiveUnitCost;
                    movementType = StockMovementType.AdjustmentIncrease;
                }
                else
                {
                    var result = InventoryCostingEngine.ApplyIssue(
                        balance.QuantityOnHand,
                        balance.TotalCostValue,
                        -quantityDeltaBaseUom,
                        effectivePolicy.AllowNegativeStock,
                        baseCurrencyScale);

                    balance.QuantityOnHand = result.QuantityOnHand;
                    balance.TotalCostValue = result.TotalCostValue;
                    balance.AverageUnitCost = result.AverageUnitCost;
                    totalCostBase = result.IssueTotalCostBase;
                    unitCostBase = result.EffectiveUnitCostBase;
                    movementType = StockMovementType.AdjustmentDecrease;
                }

                balance.LastMovementAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                var id = ++_nextEntryId;
                var entry = new StockLedgerEntryRecord
                {
                    Id = id,
                    CompanyId = companyId,
                    DocumentNumber = string.Create(CultureInfo.InvariantCulture, $"ADJ-{id:D6}"),
                    MovementType = (int)movementType,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    MovementDate = adjustmentDate,
                    QuantityBaseUom = Math.Abs(quantityDeltaBaseUom),
                    EnteredQuantity = enteredQuantityDelta,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = unitCostBase,
                    TotalCostBase = totalCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    JournalEntryId = ++_nextJournalId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[id] = entry;
                return Task.FromResult(entry);
            }
        }

        public Task<StockLedgerEntryRecord> PostPartialReturnAsync(
            long companyId,
            Guid commandId,
            StockMovementType returnKind,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly returnDate,
            decimal quantityBaseUom,
            decimal enteredQuantity,
            string enteredUomCode,
            decimal originalUnitCostBase,
            long offsetAccountId,
            long? referenceDocumentLineId,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var balance = GetOrCreateBalance(companyId, warehouse.Id, item.Id, occurredAtUtc);
                decimal totalCostBase;
                if (returnKind == StockMovementType.SalesReturn)
                {
                    var result = InventoryCostingEngine.EvaluateSalesReturn(
                        balance.QuantityOnHand,
                        balance.TotalCostValue,
                        quantityBaseUom,
                        originalUnitCostBase,
                        baseCurrencyScale);

                    balance.QuantityOnHand = result.NewQuantityOnHand;
                    balance.TotalCostValue = result.NewTotalCostValue;
                    balance.AverageUnitCost = result.NewAverageUnitCost;
                    totalCostBase = result.RestoredInventoryValueBase;
                }
                else
                {
                    var result = InventoryCostingEngine.EvaluatePurchaseReturn(
                        balance.QuantityOnHand,
                        balance.TotalCostValue,
                        quantityBaseUom,
                        originalUnitCostBase,
                        baseCurrencyScale);

                    balance.QuantityOnHand = result.NewQuantityOnHand;
                    balance.TotalCostValue = result.NewTotalCostValue;
                    balance.AverageUnitCost = result.NewAverageUnitCost;
                    totalCostBase = result.InventoryCreditBase;
                }

                balance.LastMovementAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                var id = ++_nextEntryId;
                var entry = new StockLedgerEntryRecord
                {
                    Id = id,
                    CompanyId = companyId,
                    DocumentNumber = string.Create(CultureInfo.InvariantCulture, $"RET-{id:D6}"),
                    MovementType = (int)returnKind,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    MovementDate = returnDate,
                    QuantityBaseUom = quantityBaseUom,
                    EnteredQuantity = enteredQuantity,
                    EnteredUomCode = enteredUomCode,
                    UnitCostBase = originalUnitCostBase,
                    TotalCostBase = totalCostBase,
                    CurrencyCode = baseCurrencyCode,
                    ExchangeRate = 1m,
                    LandedCostBase = 0m,
                    JournalEntryId = ++_nextJournalId,
                    Status = (int)InventoryDocumentStatus.Posted,
                    Description = description,
                    CreatedAtUtc = occurredAtUtc,
                    CreatedByUserId = userId,
                    RowVersion = NextRowVersion()
                };
                _ledgerEntries[id] = entry;
                return Task.FromResult(entry);
            }
        }

        public Task<PhysicalInventoryCountRecord> RecordPhysicalCountAsync(
            long companyId,
            Guid commandId,
            WarehouseRecord warehouse,
            InventoryItemRecord item,
            ValuationPolicyDefinition effectivePolicy,
            DateOnly countDate,
            decimal countedQuantity,
            string baseCurrencyCode,
            byte baseCurrencyScale,
            string? notes,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var balance = GetOrCreateBalance(companyId, warehouse.Id, item.Id, occurredAtUtc);
                var variance = InventoryCostingEngine.EvaluateCountVariance(
                    balance.QuantityOnHand,
                    countedQuantity,
                    balance.TotalCostValue,
                    baseCurrencyScale);

                balance.QuantityOnHand = variance.NewQuantityOnHand;
                balance.TotalCostValue = variance.NewTotalCostValue;
                balance.AverageUnitCost = variance.NewAverageUnitCost;
                balance.LastMovementAtUtc = occurredAtUtc;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                long? adjEntryId = null;
                long? journalId = null;
                if (variance.AdjustmentMovementType.HasValue)
                {
                    journalId = ++_nextJournalId;
                    adjEntryId = ++_nextEntryId;
                    _ledgerEntries[adjEntryId.Value] = new StockLedgerEntryRecord
                    {
                        Id = adjEntryId.Value,
                        CompanyId = companyId,
                        DocumentNumber = string.Create(CultureInfo.InvariantCulture, $"CADJ-{adjEntryId.Value:D6}"),
                        MovementType = (int)variance.AdjustmentMovementType.Value,
                        WarehouseId = warehouse.Id,
                        ItemId = item.Id,
                        MovementDate = countDate,
                        QuantityBaseUom = Math.Abs(variance.VarianceQuantity),
                        EnteredQuantity = variance.VarianceQuantity,
                        EnteredUomCode = item.BaseUomCode,
                        UnitCostBase = Math.Abs(variance.VarianceQuantity) > 0m
                            ? variance.AbsoluteVarianceValueBase / Math.Abs(variance.VarianceQuantity)
                            : 0m,
                        TotalCostBase = variance.AbsoluteVarianceValueBase,
                        CurrencyCode = baseCurrencyCode,
                        ExchangeRate = 1m,
                        LandedCostBase = 0m,
                        JournalEntryId = journalId,
                        Status = (int)InventoryDocumentStatus.Posted,
                        Description = notes ?? "Physical count variance",
                        CreatedAtUtc = occurredAtUtc,
                        CreatedByUserId = userId,
                        RowVersion = NextRowVersion()
                    };
                }

                var countId = ++_nextCountId;
                var countRecord = new PhysicalInventoryCountRecord
                {
                    Id = countId,
                    CompanyId = companyId,
                    CountNumber = string.Create(CultureInfo.InvariantCulture, $"CNT-{countId:D6}"),
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    CountDate = countDate,
                    SystemQuantity = variance.SystemQuantity,
                    CountedQuantity = variance.CountedQuantity,
                    VarianceQuantity = variance.VarianceQuantity,
                    VarianceValueBase = variance.SignedVarianceValueBase,
                    AdjustmentLedgerEntryId = adjEntryId,
                    JournalEntryId = journalId,
                    Status = (int)PhysicalCountStatus.Posted,
                    Notes = notes,
                    CreatedAtUtc = occurredAtUtc,
                    PostedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _physicalCounts[countId] = countRecord;
                return Task.FromResult(countRecord);
            }
        }

        public Task<StockLedgerEntryRecord> ReverseMovementAsync(
            long companyId,
            long entryId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            byte baseCurrencyScale,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (ThrowKeyNotFoundOnNextReverse)
                {
                    ThrowKeyNotFoundOnNextReverse = false;
                    throw new KeyNotFoundException($"Stock ledger entry {entryId} was not found.");
                }

                if (!_ledgerEntries.TryGetValue(entryId, out var entry) || entry.CompanyId != companyId)
                {
                    throw new KeyNotFoundException($"Stock ledger entry {entryId} was not found.");
                }

                var balance = GetOrCreateBalance(companyId, entry.WarehouseId, entry.ItemId, occurredAtUtc);
                var movementType = (StockMovementType)entry.MovementType;
                if (movementType is StockMovementType.Receipt
                    or StockMovementType.TransferIn
                    or StockMovementType.AdjustmentIncrease
                    or StockMovementType.SalesReturn)
                {
                    balance.QuantityOnHand -= entry.QuantityBaseUom;
                    balance.TotalCostValue -= entry.TotalCostBase;
                }
                else
                {
                    balance.QuantityOnHand += entry.QuantityBaseUom;
                    balance.TotalCostValue += entry.TotalCostBase;
                }

                balance.AverageUnitCost = balance.QuantityOnHand != 0m
                    ? decimal.Round(balance.TotalCostValue / balance.QuantityOnHand, 6, MidpointRounding.AwayFromZero)
                    : 0m;
                balance.UpdatedAtUtc = occurredAtUtc;
                balance.RowVersion = NextRowVersion();

                entry.Status = (int)InventoryDocumentStatus.Reversed;
                entry.RowVersion = NextRowVersion();
                return Task.FromResult(entry);
            }
        }

        public Task<InventoryValuationReportData?> LoadValuationReportDataAsync(
            long companyId,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != 1)
                {
                    return Task.FromResult<InventoryValuationReportData?>(null);
                }

                var activePolicy = _policies
                    .Where(p => p.CompanyId == companyId && p.EffectiveFromDate <= asOfDate)
                    .OrderByDescending(p => p.EffectiveFromDate)
                    .FirstOrDefault();

                var rows = _balances.Values
                    .Where(b => b.CompanyId == companyId)
                    .OrderBy(b => b.WarehouseId)
                    .ThenBy(b => b.ItemId)
                    .Select(b =>
                    {
                        var firstReceipt = _ledgerEntries.Values
                            .Where(e => e.WarehouseId == b.WarehouseId && e.ItemId == b.ItemId)
                            .Select(e => e.MovementDate)
                            .Order()
                            .FirstOrDefault();
                        return new InventoryValuationBalanceRow(
                            b,
                            _warehouses[b.WarehouseId],
                            _items[b.ItemId],
                            firstReceipt == default ? null : firstReceipt);
                    })
                    .ToArray();

                var totalGl = rows.Sum(r => r.Balance.TotalCostValue);

                return Task.FromResult<InventoryValuationReportData?>(
                    new InventoryValuationReportData(
                        new InventoryCompanyContext(1, "JOD", 3),
                        activePolicy,
                        rows,
                        totalGl));
            }
        }

        private StockBalanceRecord GetOrCreateBalance(
            long companyId,
            long warehouseId,
            long itemId,
            DateTimeOffset now)
        {
            if (!_balances.TryGetValue((warehouseId, itemId), out var balance))
            {
                balance = new StockBalanceRecord
                {
                    Id = ++_nextBalanceId,
                    CompanyId = companyId,
                    WarehouseId = warehouseId,
                    ItemId = itemId,
                    QuantityOnHand = 0m,
                    TotalCostValue = 0m,
                    AverageUnitCost = 0m,
                    UpdatedAtUtc = now,
                    RowVersion = NextRowVersion()
                };
                _balances[(warehouseId, itemId)] = balance;
            }

            return balance;
        }

        private byte[] NextRowVersion() => BitConverter.GetBytes(++_rowVersionCounter);
    }
}
