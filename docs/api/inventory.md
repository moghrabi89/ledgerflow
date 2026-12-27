# Inventory & Warehousing API

## Purpose

The Inventory & Warehousing surface exposes stockable and non-stockable item master administration, unit-of-measure (UOM) conversion management, multi-warehouse setup with optional branch and cost-center dimensions, effective-dated valuation policy governance (`WeightedAverage` and `Fifo`), perpetual stock ledger movements (receipts with multi-currency FX conversion and landed cost capitalization, issues with automatic COGS recognition, inter-warehouse transfers, stock adjustments, purchase and sales partial returns), physical stock counts with variance reconciliation, atomic movement reversals, real-time stock balances with reorder and slow/non-moving classification, and Inventory-to-GL valuation reconciliation reporting.

All double-entry inventory and COGS journal postings, costing calculations (WAC / FIFO), UOM conversions, currency precision checks, FX conversions, negative-stock enforcement, and Inventory-to-GL reconciliation proofs execute exclusively on the server through governed Financial Commands.

## Authorization

Dedicated `Inventory.*` permissions govern every route. Every route requires an authenticated user scoped to a company; an unauthenticated request returns `401` and a missing permission returns `403`.

| Permission | Routes |
| --- | --- |
| `Inventory.View` | `GET /items`, `GET /items/{id}`, `GET /items/{id}/uom-conversions`, `GET /warehouses`, `GET /warehouses/{id}`, `GET /valuation-policies`, `GET /movements`, `GET /movements/{id}`, `GET /physical-counts`, `GET /physical-counts/{id}`, `GET /balances`, `GET /valuation-report` |
| `Inventory.Items.Manage` | `POST /items`, `POST /items/{id}/uom-conversions` |
| `Inventory.Warehouses.Manage` | `POST /warehouses` |
| `Inventory.Policy.Manage` | `POST /valuation-policies` |
| `Inventory.Movements.Post` | `POST /movements/receipt`, `POST /movements/issue`, `POST /movements/return` |
| `Inventory.Transfers.Post` | `POST /movements/transfer` |
| `Inventory.Adjustments.Post` | `POST /movements/adjustment` |
| `Inventory.Counts.Manage` | `POST /physical-counts` |
| `Inventory.Reverse` | `POST /movements/{id}/reverse` |

## Routes

```text
GET    /api/v1/inventory/items
GET    /api/v1/inventory/items/{id}
POST   /api/v1/inventory/items
GET    /api/v1/inventory/items/{id}/uom-conversions
POST   /api/v1/inventory/items/{id}/uom-conversions

GET    /api/v1/inventory/warehouses
GET    /api/v1/inventory/warehouses/{id}
POST   /api/v1/inventory/warehouses

GET    /api/v1/inventory/valuation-policies
POST   /api/v1/inventory/valuation-policies

GET    /api/v1/inventory/movements[?warehouseId=N][&itemId=N][&movementType=...]
GET    /api/v1/inventory/movements/{id}
POST   /api/v1/inventory/movements/receipt
POST   /api/v1/inventory/movements/issue
POST   /api/v1/inventory/movements/transfer
POST   /api/v1/inventory/movements/adjustment
POST   /api/v1/inventory/movements/return
POST   /api/v1/inventory/movements/{id}/reverse

GET    /api/v1/inventory/physical-counts[?warehouseId=N][&itemId=N]
GET    /api/v1/inventory/physical-counts/{id}
POST   /api/v1/inventory/physical-counts

GET    /api/v1/inventory/balances[?warehouseId=N][&itemId=N][&asOfDate=YYYY-MM-DD]
GET    /api/v1/inventory/valuation-report[?asOfDate=YYYY-MM-DD]
```

## Maintenance Mode Metadata

Every mutating Inventory endpoint (`POST`) attaches `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses all mutating Inventory routes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. Read-only `GET` queries (items, UOM conversions, warehouses, valuation policies, stock movements, physical counts, stock balances, and valuation reports) remain available.

## Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`InventoryContracts.cs`) and published via OpenAPI 3.2.
- `RowVersion` is a Base64-encoded 8-byte SQL Server concurrency token returned on items, UOM conversions, warehouses, valuation policies, stock ledger entries, and physical counts, and required on concurrency-sensitive reversals (`ReverseStockMovementRequest`).
- Financial posting and reversal commands (`PostStockReceiptRequest`, `PostStockIssueRequest`, `PostStockTransferRequest`, `PostStockAdjustmentRequest`, `PostPartialReturnRequest`, `RecordPhysicalCountRequest`, `ReverseStockMovementRequest`) accept a client-supplied `Guid CommandId` for idempotent Financial Command execution (ADR-013).
- Monetary amounts follow currency-specific decimal precision (`JOD` = 3 decimal places, `MidpointRounding.ToEven`), base UOM quantities are rounded to 4 decimal places (`MidpointRounding.ToEven`), and weighted-average unit costs are computed to 6 decimal places (`MidpointRounding.ToEven`).
- Item tracking modes are `None`, `BatchLot`, and `Serial`. Non-stockable items must use `None`.
- Slow-moving classification evaluates days since last issue (or first receipt when never issued) against item-configured thresholds (`SlowMovingDays`, `NonMovingDays`), classifying stock as `Active`, `SlowMoving`, or `NonMoving`.

## Valuation Policy Non-Retroactivity

1. **Supported Valuation Methods:** Companies configure effective-dated inventory valuation policies using `WeightedAverage` (perpetual weighted-average cost) or `Fifo` (first-in, first-out cost layers ordered deterministically by `(ReceivedAtUtc, LayerId)`).
2. **Fail-Closed Negative Stock Default:** `AllowNegativeStock` defaults to `false`. Issuing or consuming stock beyond available on-hand quantity fails closed with `409 INV_NEGATIVE_STOCK_BLOCKED` unless explicitly permitted by the active valuation policy.
3. **Strict Non-Retroactivity:** A valuation policy change (`POST /api/v1/inventory/valuation-policies`) is strictly prospective. If any posted stock movement exists for the company, `EffectiveFromDate` must be strictly greater than the latest posted movement date (`EffectiveFromDate > lastPostedMovementDate`). Attempting to set a policy effective on or before the latest posted movement date fails closed with `409 INV_RETROACTIVE_POLICY_CHANGE_BLOCKED`.
4. **No Historical Restatement:** Existing posted stock ledger entries, consumed FIFO layers, and posted GL journals are never retroactively recalculated or modified when a prospective policy takes effect.

## Inventory-to-GL Reconciliation Invariants

1. **Validated GL Account Bindings:** Every stockable inventory item must bind to active, posting GL accounts for Inventory Asset (`InventoryAssetAccountId`), Cost of Goods Sold (`CogsAccountId`), Adjustment/Variance (`VarianceAccountId`), and Goods Received Not Invoiced (`GrniAccountId`).
2. **Atomic Subledger and GL Posting:** Every posted stock movement (`Receipt`, `Issue`, `TransferOut`/`TransferIn`, `AdjustmentIncrease`/`AdjustmentDecrease`, `SalesReturn`, `PurchaseReturn`) and physical count variance adjustment posts its stock ledger entry and balanced double-entry GL journal atomically within the same transaction.
3. **Last-Unit Residual Absorption:** Under Weighted Average Cost, issuing or adjusting out the final remaining units (`issueQtyBaseUom == currentQty`) absorbs the entire remaining carrying value (`TotalCostValue`) so zero quantity on hand always carries an exact `0.000` balance with zero residual fils. Under FIFO, depleting a layer absorbs the layer's exact `RemainingValueBase`.
4. **Purchase Return Variance Separation:** Partial returns to vendors (`ReturnKind = PurchaseReturn`) credit Inventory at current carrying cost and debit the offset/vendor account at original receipt cost, automatically isolating any price variance to the item's `VarianceAccountId` so `VendorCreditBase = InventoryCreditBase + PriceVarianceBase`.
5. **Dual Reversal Protection:** Direct generic journal reversal of an inventory-owned journal is blocked fail-closed (`409 INV_DIRECT_JOURNAL_REVERSAL_BLOCKED`). Reversals must execute through `POST /api/v1/inventory/movements/{id}/reverse` so stock ledger entries, cost layers, balances, and GL journals reverse atomically.
6. **Exact Subledger-to-GL Reconciliation Proof:** `GET /api/v1/inventory/valuation-report` compares the sum of all warehouse/item subledger valuations against the posted GL Inventory control account balances:
   $$\text{ReconciliationDifference} = \text{TotalSubledgerValuation} - \text{GlInventoryControlBalance} = 0$$
   `IsReconciled` is `true` if and only if `ReconciliationDifference == 0m`.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, `correlationId`, and `errors` where applicable.

| Condition | Status | `code` |
| --- | --- | --- |
| Validation failure or malformed request payload | 400 | `VALIDATION_FAILED` |
| Invalid item master setup, missing GL binding, inactive/non-posting GL account, or tracking on non-stockable item | 400 | `INV_INVALID_ITEM_SETUP` |
| Invalid warehouse code, name, or dimension IDs | 400 | `INV_INVALID_WAREHOUSE_SETUP` |
| Invalid UOM conversion code, non-positive factor, or non-unit identity factor | 400 | `INV_INVALID_UOM_CONVERSION` |
| Negative reorder point or reorder quantity | 400 | `INV_INVALID_REORDER_RULE` |
| Invalid slow/non-moving threshold configuration | 400 | `INV_INVALID_SLOW_MOVING_INPUT` |
| Invalid valuation policy date, unsupported method, duplicate effective date, or no effective policy for date | 400 | `INV_INVALID_VALUATION_POLICY` |
| Non-positive movement quantity, negative cost/landed cost, invalid currency scale, or arithmetic overflow | 400 | `INV_INVALID_COSTING_INPUT` |
| Invalid FX conversion on foreign-currency stock receipt | 400 | `INV_INVALID_CURRENCY_CONVERSION` |
| Item, UOM conversion, warehouse, movement, or physical count not found | 404 | `RESOURCE_NOT_FOUND` |
| Issue, transfer, adjustment decrease, or FIFO consumption exceeds on-hand stock when negative stock is disallowed | 409 | `INV_NEGATIVE_STOCK_BLOCKED` |
| Purchase return quantity exceeds on-hand stock | 409 | `INV_RETURN_EXCEEDS_ON_HAND` |
| Valuation policy change attempted on or before the latest posted stock movement date | 409 | `INV_RETROACTIVE_POLICY_CHANGE_BLOCKED` |
| Reversal attempted on an already-reversed stock movement | 409 | `INV_MOVEMENT_ALREADY_REVERSED` |
| Direct generic journal reversal attempted on an inventory-owned journal | 409 | `INV_DIRECT_JOURNAL_REVERSAL_BLOCKED` |
| Stale `RowVersion` concurrency token | 409 | `CONCURRENCY_CONFLICT` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
