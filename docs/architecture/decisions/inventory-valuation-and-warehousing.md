# Perpetual inventory valuation, costing policy and warehousing subledger boundary

- **ID:** ADR-037
- **Status:** Accepted

## Context

Inventory and Warehousing (`ERP-008`) governs stock items, units of measure, warehouses, effective-dated inventory valuation policy, perpetual stock movements (receipts, issues, inter-warehouse transfers, stock adjustments, physical count variances, and partial sales/purchase returns), FIFO cost layers and Weighted Average Cost (WAC) valuation, real-time stock balances, and inventory-to-GL valuation reconciliation. Its closure guarantee is that inventory subledger valuation and inventory-control general ledger accounts reconcile with zero unexplained difference at all times.

LedgerFlow already provides the accounting, multi-currency, purchasing, sales, tax, approval, document-evidence, privacy, immutability, and operational foundations that Inventory and Warehousing must consume rather than duplicate (ADR-005, ADR-007, ADR-008, ADR-011, ADR-012, ADR-013, ADR-014, ADR-019, ADR-020, ADR-021, ADR-023, ADR-025, ADR-026, ADR-027, ADR-029, ADR-030, ADR-031, ADR-032, ADR-033, ADR-034):

- **Core Accounting & General Ledger** owns `acct.JournalEntry`, `acct.JournalEntryLine`, Chart of Accounts control accounts, server-side document numbering, and SQL Server storage-engine immutability triggers (`51002`–`51013`).
- **Central Financial Posting** (ADR-020) enforces balanced, idempotent, period-checked double-entry posting and governed reversals (`FinancialReversalPersistence`).
- **Multi-Currency & FX** (ADR-025) provides `CurrencyRules`, `CurrencyMath` (`MidpointRounding.ToEven` at currency business scale), and append-only `JournalLineCurrencyFact` persistence.
- **Purchasing & AP / Sales & AR** (ADR-027, ADR-034) own purchase orders, goods receipts, supplier documents, sales orders, and customer documents without embedding inventory costing logic inside commercial source tables.
- **Approval Workflow Engine** (ADR-030) provides `WorkflowApprovalGate` and `WorkflowPayloadBindingFactory` in the `[wf]` schema for maker/checker routing, delegation, and exact payload binding.
- **Organizational Dimensions** (ADR-029) provides branch, cost-center, and project tagging across posted financial lines.
- **Transport Security & Maintenance Mode** (ADR-033) enforces fail-closed write blocking during maintenance windows across financial write endpoints.

Without an explicit valuation policy and subledger boundary, concurrent stock issues could race into negative inventory or deadlock during inter-warehouse transfers, silent valuation method changes could invalidate historical COGS, direct manual journal postings to active Inventory Asset GL accounts could permanently break subledger-to-GL reconciliation, residual rounding fractions could leave phantom monetary balances on zero-quantity items, or altering pre-existing purchasing/sales tables could couple historical modules to inventory schema changes.

## Decision

Inventory and Warehousing is implemented as a dedicated domain and subledger module (`LedgerFlow.Domain.Inventory` and its persistence, application, API, and Desktop adapters) enforcing perpetual inventory accounting through the single governed Financial Command boundary (ADR-020).

### Explicit effective-dated valuation policy (WAC and FIFO)

- **Supported costing methods:** LedgerFlow supports **Weighted Average Cost (WAC)** (perpetual moving weighted average per item and warehouse) and **First-In, First-Out (FIFO)** (explicit append-only receipt cost layers consumed in chronological receipt order per item and warehouse).
- **Effective-dated and configuration-controlled:** Valuation method selection is governed by an explicit, effective-dated, configuration-controlled accounting policy record per company (and policy scope). Every posted stock movement stamps the governing policy version and valuation method used at posting time.
- **No silent retroactive method changes:** Switching valuation methods (for example, between WAC and FIFO) is strictly prohibited from silently mutating or re-costing posted stock ledger history or posted general ledger journals. Any prospective policy change requires explicit effective-dated governance, audit logging, and controlled cutover handling.

### Perpetual inventory accounting effects via the single Financial Command boundary

Every stock movement with financial impact MUST execute atomically through a governed Financial Command routed through the central financial posting boundary (ADR-020) with command idempotency (ADR-013), server-side numbering (ADR-008), and audit logging (ADR-012):

- **Stock Receipt (`GRN`):** Posts **Dr Inventory Asset / Cr GRNI (Goods Received Not Invoiced) or Receipt Offset**, capitalizing eligible landed costs (freight, customs, handling, insurance) into unit/layer inventory cost and converting foreign-currency receipt costs to company base currency (`decimal(19,3)`) via `CurrencyMath` (`MidpointRounding.ToEven`) with append-only `JournalLineCurrencyFact` emission.
- **Stock Issue / COGS (`ISS`):** Posts **Dr Cost of Goods Sold (COGS) / Cr Inventory Asset** using the active valuation method (moving WAC unit cost or chronological FIFO cost-layer depletion).
- **Inter-Warehouse Transfer (`WHT`):** Posts a symmetric warehouse-to-warehouse movement transferring exact quantity and carrying cost out of the source warehouse and into the destination warehouse (preserving unit cost and FIFO layer provenance without recognizing artificial profit or loss; balanced **Dr Destination Inventory Asset / Cr Source Inventory Asset** when warehouses map to distinct Inventory Asset accounts or organizational dimensions).
- **Stock Adjustment & Physical Count Variance (`ADJ`):** Posts **Dr Inventory Asset / Cr Inventory Variance** (surplus) or **Dr Inventory Variance / Cr Inventory Asset** (shortage/write-down), gated through `WorkflowApprovalGate` (ADR-030) using base-currency `decimal(19,3)` threshold conversion, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.
- **Partial Sales Returns and Partial Purchase Returns:**
  - *Partial Sales Return:* Restores returned quantity and exact original/policy-governed unit cost into stock (**Dr Inventory Asset / Cr COGS**), creating a new FIFO return layer or recalculating moving WAC without mutating the original issue document.
  - *Partial Purchase Return:* Reduces available unconsumed stock quantity and carrying value (**Dr GRNI or Supplier Return Clearing / Cr Inventory Asset**) strictly bounded by unconsumed receipt quantity/layers, posting any cost variance explicitly if settlement cost differs from carrying cost.

### Zero-difference reconciliation invariant and last-unit residual rounding absorption

- **Zero-difference reconciliation invariant:** At all times across every company and Inventory Asset control account:
  $$\sum \text{Inventory Subledger Valuation} = \text{Inventory Control GL Account Balance}$$
  with `0.000 JOD` unexplained variance.
- **Last-unit residual rounding absorption:** Monetary calculations use `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`). When a stock issue, transfer-out, adjustment-out, or purchase return depletes an item-warehouse balance (or a FIFO cost layer) to exact zero quantity, the outbound movement absorbs the entire remaining carrying value so that:
  $$\text{QuantityOnHand} = 0 \implies \text{TotalCostValue} = 0.000\text{ JOD}$$
  eliminating residual rounding dust on depleted stock.

### Resolution of the five core architectural invariants

1. **Zero `AddColumn` on pre-existing tables (strict schema isolation):**
   - Inventory persistence MUST NOT execute `AddColumn` or alter pre-existing tables (`Company`, `Party`, `Account`, `PurchaseOrderLine`, `GoodsReceiptLine`, `SalesOrderLine`, `SupplierDocumentLine`, `CustomerDocumentLine`).
   - All links from inventory documents, movements, or cost layers to commercial source documents or master records are stored exclusively as nullable composite foreign keys on the new `acct` inventory tables.

2. **SQL immutability triggers (`51015+`), `rejectInventoryLinkedSource`, and receipt consumption guard:**
   - Dedicated SQL Server storage-engine immutability triggers raising errors `51015+` block `UPDATE` and `DELETE` on append-only stock ledger records and posted inventory documents while leaving all existing `acct` triggers (`51002`–`51013`, ADR-032, ADR-036) completely untouched.
   - `FinancialReversalPersistence` enforces `rejectInventoryLinkedSource`, blocking direct generic journal reversal of any journal linked to an inventory movement or inventory-backed commercial source so subledger quantities, FIFO layers, and GL balances can never diverge.
   - A **receipt consumption guard** prevents reversing or voiding a posted stock receipt whose FIFO cost layers or received quantities have already been partially or fully consumed by subsequent issues, transfers, adjustments, or returns.

3. **Lockstep extension of `FinancialDocumentType`, `JournalType`, and `LedgerReportingService.SourceType`:**
   - `FinancialDocumentType` and `JournalType` are extended in lockstep across integer values `11..14`, accompanied by matching updates to SQL Server `CK_DocumentSequence_Type` and `CK_JournalEntry_Type` CHECK constraints and `LedgerReportingService.SourceType` mappings.
   - Server-side document numbering (ADR-008) uses deterministic, `<= 3`-character ASCII prefixes:
     - `11` / `GRN` — Inventory Stock Receipt
     - `12` / `ISS` — Inventory Stock Issue / COGS
     - `13` / `WHT` — Inter-Warehouse Transfer
     - `14` / `ADJ` — Stock Adjustment & Physical Count Variance

4. **Direct manual journal guard in `EfJournalStore`:**
   - `EfJournalStore` rejects direct manual journal postings targeting any active Inventory Asset GL control account fail-closed.
   - Only governed Inventory Financial Commands (`GRN`, `ISS`, `WHT`, `ADJ`) may post to active Inventory Asset GL accounts, guaranteeing that no unbacked manual journal can break the `Inventory Subledger Valuation == Inventory Control GL Account` invariant.

5. **Concurrency safety (`IsolationLevel.Serializable` + deterministic `UPDLOCK, HOLDLOCK`):**
   - All stock-mutating Financial Commands execute inside `IsolationLevel.Serializable` database transactions and acquire row-level locks on `StockBalance` using `WITH (UPDLOCK, HOLDLOCK)` in deterministic ascending `(WarehouseId, ItemId)` key order.
   - This locking discipline eliminates concurrent negative-stock races (double-issuing the last available units) and prevents cyclic deadlocks on simultaneous opposing inter-warehouse transfers.

## Consequences

- Inventory subledger valuation and Inventory Asset GL control accounts reconcile deterministically to `0.000 JOD` variance, with zero residual value left on zero-quantity items.
- Existing purchasing, sales, accounting, and treasury tables and SQL Server immutability triggers (`51002`–`51013`) remain completely unmodified.
- Concurrent stock issues and opposing inter-warehouse transfers serialize safely without overselling into negative stock or deadlocking.
- Active Inventory Asset GL accounts are protected against unbacked manual journals at the persistence boundary (`EfJournalStore`), and posted stock receipts cannot be reversed after consumption.
- **Local Windows 11 x64 LAN deployment constraints:** All inventory tables, SQL Server immutability triggers (`51015+`), serializable `UPDLOCK, HOLDLOCK` concurrency guards, valuation calculations, reconciliation queries, and API/Desktop workflows operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server Express (ADR-004). No cloud inventory services, external distributed lock managers, message brokers, or Windows Server-only components are required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients manage items, warehouses, valuation policies, stock movements, physical counts, and valuation/reconciliation reports exclusively through REST API endpoints.
- **ADR-004 (SQL Server Express):** All new `acct` inventory tables, composite foreign keys, CHECK constraints, `51015+` triggers, and `UPDLOCK, HOLDLOCK` serializable transactions run natively on SQL Server Express on Windows 11 x64.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** All financial inventory effects post atomically through the central financial posting boundary; subledger valuation reconciles identically to posted `acct.JournalEntryLine` balances on Inventory Asset control accounts.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Append-only stock ledger tables, triggers `51015+`, `rejectInventoryLinkedSource`, the receipt consumption guard, and the `EfJournalStore` manual journal guard preserve end-to-end financial immutability without altering triggers `51002`–`51013`.
- **ADR-008 (Server-side numbering):** Inventory documents allocate sequential numbers server-side using `<= 3`-character ASCII prefixes `GRN`, `ISS`, `WHT`, and `ADJ`.
- **ADR-011 & ADR-025 (Decimal precision & FX):** Quantities, unit costs, landed costs, and carrying values use `decimal` precision (`decimal(19,3)` base currency, `MidpointRounding.ToEven` via `CurrencyMath`), last-unit residual rounding absorption, and append-only `JournalLineCurrencyFact` persistence; floating-point arithmetic is prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Governed Inventory Financial Commands enforce idempotent execution, full audit trails, and permanent retention of posted movement and valuation history.
- **ADR-017 (Responsibility-based naming):** All domain types, tables, endpoints, and permanent documentation use responsibility-based domain names without stage or phase identifiers.
- **ADR-021 & ADR-026 (Regulated rules & tax engine):** Non-recoverable taxes or duties capitalized into landed cost are governed by effective-dated rules (`PR-TAX`) without hard-coding statutory tax rates.
- **ADR-023 & ADR-031 (Document evidence & privacy):** Delivery notes, landed-cost invoices, and physical count sheets attach through hash-verified Document Management and respect `[privacy]` retention and legal-hold controls.
- **ADR-027 & ADR-034 (Purchasing & Sales integration):** Links to purchase orders, goods receipts, supplier documents, sales orders, and customer documents reside strictly as nullable composite FKs on new `acct` inventory tables with zero `AddColumn` on pre-existing tables.
- **ADR-029 (Organizational dimensions):** Inventory movements propagate branch, cost-center, and project dimensions onto posted inventory and COGS journal lines.
- **ADR-030 (Approval workflow):** Stock adjustments and physical count variances delegate maker/checker approval to `WorkflowApprovalGate` with base-currency `decimal(19,3)` thresholds, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.
- **ADR-033 (Maintenance Mode):** All mutating Inventory API endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
