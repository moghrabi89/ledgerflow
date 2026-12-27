# Inventory and Warehousing — architecture and governance

Requirement: `ERP-008` Inventory & Warehousing. Closure condition: Inventory valuation and inventory-control GL accounts reconcile with zero unexplained difference, while every perpetual stock movement posts atomically through governed Financial Commands, preserves SQL Server immutability guards, enforces deterministic concurrency locking, and complies with Maker/Checker approval and Maintenance Mode invariants.

Decision authority: ADR-037, within ADR-003 (API-mediated access), ADR-004 (SQL Server Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-008 (server-side number allocation), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-020 (central financial posting), ADR-021 (effective-dated regulatory rules), ADR-023 (document evidence integrity), ADR-025 (currency precision & FX), ADR-026 (Jordan Tax Engine), ADR-027 (purchasing source lifecycle), ADR-029 (organizational dimensions), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), and ADR-034 (sales source lifecycle).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Atomic double-entry posting & reversals | Central Financial Posting (ADR-020), `FinancialReversalPersistence`, `EfJournalStore` | Posts all perpetual inventory events (`GRN`, `ISS`, `WHT`, `ADJ`), enforces `rejectInventoryLinkedSource`, and guards active Inventory Asset GL accounts against unbacked manual journals |
| Multi-currency rules, math & FX facts | Multi-Currency & FX (`CurrencyRules`, `CurrencyMath`, `JournalLineCurrencyFact`) | Converts foreign-currency stock receipts and landed costs to base currency (`decimal(19,3)`, `MidpointRounding.ToEven`) and persists append-only FX facts |
| Purchasing & Sales source references | Purchasing & AP (ADR-027) and Sales & AR (ADR-034) | Referenced exclusively via nullable composite FKs on new `acct` inventory tables with zero `AddColumn` on pre-existing tables |
| Maker/checker approvals | Approval Workflow Engine (`WorkflowApprovalGate`, `WorkflowPayloadBindingFactory`, `[wf]` schema) | Governs stock adjustments and physical count variances with base-currency `decimal(19,3)` thresholds, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants |
| Organizational dimension tagging | Organizational Dimensions (ADR-029) | Propagates branch, cost-center, and project dimensions onto Inventory Asset, COGS, and Variance journal lines |
| Supporting documentary evidence | Document Management (ADR-023) | Stores hash-verified delivery notes, customs/freight landed-cost invoices, and physical stock-count sheets |
| Conditional tax/duty handling | Jordan Tax Engine (`LedgerFlow.Domain.Taxes`) | Separates recoverable input VAT from non-recoverable customs/duties eligible for landed-cost capitalization under `PR-TAX` governance |
| Posted record immutability | SQL Server storage-engine triggers (`51002`–`51013`) | Preserved unmodified on existing `acct` tables; complemented by triggers `51015+` on append-only stock ledger and posted inventory documents |
| Maintenance Mode protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` | Blocks all mutating Inventory API endpoints with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during maintenance windows |
| Reporting source classification | `LedgerReportingService.SourceType` | Classifies `GRN`, `ISS`, `WHT`, and `ADJ` posted journals in General Journal, General Ledger, and Trial Balance reporting |

## Functional capabilities

Inventory and Warehousing (`ERP-008`) delivers twelve cohesive capabilities within `LedgerFlow.Domain.Inventory` and its persistence, application, API, and Desktop adapters:

| # | Capability | Scope & Governance Rule |
|---|---|---|
| 1 | **Item & unit-of-measure master** | Company-scoped stock item catalog with SKU, bilingual names/descriptions, base and alternate UoM conversion factors, active status, and mapping to Inventory Asset, COGS, GRNI/Offset, and Variance GL accounts. |
| 2 | **Warehouse & location registry** | Company-scoped warehouses with bilingual metadata, optional branch/dimension linkage, active status, and control-account assignment for multi-warehouse stock tracking. |
| 3 | **Effective-dated valuation policy** | Configuration-controlled company valuation policy supporting **Weighted Average Cost (WAC)** and **FIFO**, versioned by effective date and strictly prohibiting silent retroactive method switches. |
| 4 | **Stock receipts (`GRN`) & landed-cost capitalization** | Posts perpetual stock receipts (`Dr Inventory / Cr GRNI or Offset`) with optional nullable composite FK links to purchasing source lines, capitalizing eligible landed costs (freight, customs, insurance, handling) and converting FX amounts via `CurrencyMath` with `JournalLineCurrencyFact`. |
| 5 | **Stock issues & COGS recognition (`ISS`)** | Posts perpetual stock issues (`Dr COGS / Cr Inventory`) using moving WAC or chronological FIFO layer consumption, applying last-unit residual rounding absorption so depleted balances carry exact `0.000 JOD`. |
| 6 | **Inter-warehouse transfers (`WHT`)** | Executes symmetric warehouse-to-warehouse stock transfers preserving exact quantity, carrying cost, and FIFO layer provenance without artificial gain/loss, serialized via deterministic ascending `(WarehouseId, ItemId)` locking. |
| 7 | **Stock adjustments & physical count variance (`ADJ`)** | Records cycle counts, full physical counts, damage write-downs, and surplus/shortage variances (`Dr/Cr Inventory Variance / Inventory`), gated through `WorkflowApprovalGate` before posting. |
| 8 | **Partial sales & purchase returns** | Handles partial customer returns (`Dr Inventory / Cr COGS`) restoring stock and cost layers/WAC, and partial supplier returns (`Dr GRNI or Return Clearing / Cr Inventory`) bounded by unconsumed receipt quantities and protected by the receipt consumption guard. |
| 9 | **Append-only stock ledger & FIFO cost layers** | Maintains an immutable stock movement ledger and chronological FIFO receipt-layer table protected at the SQL Server storage engine by immutability triggers (`51015+`). |
| 10 | **Real-time stock balances & valuation reporting** | Provides per-warehouse and consolidated on-hand quantity, unit cost, FIFO layer breakdown, and total carrying value in base currency (`decimal(19,3)`). |
| 11 | **Inventory-to-GL reconciliation proof** | Reconciles total subledger valuation per Inventory Asset control account directly against posted `acct.JournalEntryLine` balances, proving `0.000 JOD` variance. |
| 12 | **Evidence attachment, audit & governance** | Attaches hash-verified supporting documents (ADR-023), logs immutable audit trails (ADR-012), enforces Maintenance Mode (`FinancialWriteMetadata.Instance`), and respects `[privacy]` retention/legal-hold controls (ADR-031). |

## Effective-dated valuation policy

Inventory valuation is governed by an explicit, effective-dated accounting policy rather than ad-hoc per-transaction flags:

- **Policy authority:** Each company configures an explicit valuation policy declaring its active costing method (**WAC** or **FIFO**), effective start date, policy version, and approval/audit metadata.
- **Immutable historical costing:** Every posted stock movement records the governing policy version and valuation method. Changing the configured valuation method for a future effective date MUST NOT retroactively re-cost posted stock ledger rows, alter closed FIFO layers, or modify posted `acct.JournalEntry` / `acct.JournalEntryLine` records.
- **Auditability for IFRS readiness:** Explicit versioned policy records satisfy the traceability prerequisites for `PR-IFRS` review without claiming statutory IFRS certification prior to external professional sign-off.

## Perpetual costing mechanics and last-unit residual rounding absorption

### Accounting effects through the single Financial Command boundary

Every inventory movement executes atomically with its double-entry general ledger journal through the central financial posting boundary (ADR-020):

| Movement | Type / Prefix | Debit | Credit | Costing & Governance Rule |
|---|---|---|---|---|
| **Stock Receipt** | `11` / `GRN` | Inventory Asset | GRNI or Receipt Offset | Unit cost includes base purchase cost (FX-converted via `CurrencyMath` + `JournalLineCurrencyFact`) plus capitalized landed costs. |
| **Stock Issue / COGS** | `12` / `ISS` | Cost of Goods Sold (COGS) | Inventory Asset | Valued at perpetual moving WAC or oldest open FIFO cost layers; triggers last-unit rounding absorption on depletion. |
| **Inter-Warehouse Transfer** | `13` / `WHT` | Destination Inventory Asset | Source Inventory Asset | Symmetric outbound/inbound movement at exact carrying cost; preserves FIFO layer cost/date provenance without gain/loss. |
| **Stock Adjustment / Physical Count** | `14` / `ADJ` | Inventory Asset (surplus) or Inventory Variance (shortage) | Inventory Variance (surplus) or Inventory Asset (shortage) | Routed through `WorkflowApprovalGate` (`decimal(19,3)` base-currency threshold, 8-byte `RowVersion` binding, `BIN2` constants). |
| **Partial Sales Return** | Governed Inventory Return | Inventory Asset | Cost of Goods Sold (COGS) | Restores returned quantity at exact original/policy-governed unit cost; adds a return cost layer (FIFO) or updates moving WAC. |
| **Partial Purchase Return** | Governed Inventory Return | GRNI or Supplier Return Clearing | Inventory Asset | Strictly bounded by unconsumed receipt quantity/layers; blocked if receipt has already been consumed beyond returnable balance. |

### WAC and FIFO calculation rules

- **Weighted Average Cost (WAC):**
  - On receipt or inbound transfer/return:
    $$\text{NewTotalCost} = \text{PriorTotalCost} + \text{InboundCost}, \quad \text{NewQty} = \text{PriorQty} + \text{InboundQty}$$
    $$\text{UnitCost} = \frac{\text{NewTotalCost}}{\text{NewQty}}$$
  - On issue, outbound transfer, shortage adjustment, or purchase return (when $\text{OutboundQty} < \text{QuantityOnHand}$):
    $$\text{OutboundCost} = \text{CurrencyMath.Round}(\text{OutboundQty} \times \text{UnitCost}, \text{BaseScale}, \text{MidpointRounding.ToEven})$$
- **First-In, First-Out (FIFO):**
  - Each stock receipt creates an append-only cost layer `(ReceiptDate, Sequence, OriginalQty, RemainingQty, UnitCost, RemainingCostValue)`.
  - Outbound movements consume open layers strictly in ascending chronological order. Each partial layer consumption rounds via `CurrencyMath` (`MidpointRounding.ToEven`); full consumption of a layer absorbs that layer's exact `RemainingCostValue`.
- **Last-unit residual rounding absorption:**
  - Whenever an outbound movement reduces `StockBalance.QuantityOnHand` to exact `0` (or depletes a FIFO layer's `RemainingQty` to exact `0`), the movement absorbs the entire remaining monetary balance rather than multiplying `OutboundQty * UnitCost`:
    $$\text{QuantityOnHand} = 0 \implies \text{TotalCostValue} = 0.000\text{ JOD}$$
  - This guarantees that zero-quantity stock never carries phantom rounding dust and preserves the exact zero-difference invariant:
    $$\sum \text{Inventory Subledger Valuation} = \text{Inventory Control GL Account Balance}$$

## Persistence isolation

To uphold ADR-005, ADR-007, ADR-020, ADR-027, ADR-032, and ADR-034, inventory persistence enforces five strict isolation boundaries:

1. **Zero `AddColumn` on pre-existing tables:**
   - No migration adds columns to `Company`, `Party`, `Account`, `PurchaseOrderLine`, `GoodsReceiptLine`, `SalesOrderLine`, `SupplierDocumentLine`, or `CustomerDocumentLine`.
   - All commercial and master-data associations reside strictly as nullable composite foreign keys on the new `acct` inventory tables.
2. **SQL Server immutability triggers (`51015+`):**
   - Append-only stock ledger tables and posted inventory documents are protected by dedicated SQL Server `UPDATE`/`DELETE` immutability triggers raising errors `51015+`.
   - All existing `acct` triggers (`51002`–`51013`) remain untouched and fail-closed.
3. **Reversal guards (`rejectInventoryLinkedSource` & receipt consumption guard):**
   - `FinancialReversalPersistence` enforces `rejectInventoryLinkedSource`, rejecting direct generic journal reversal of any journal linked to an inventory movement or inventory-backed commercial source.
   - Reversing or voiding a posted stock receipt is blocked by the **receipt consumption guard** whenever any portion of that receipt's FIFO layer or received quantity has already been consumed by downstream movements.
4. **Lockstep document/journal type extension and reporting classification:**
   - `FinancialDocumentType` and `JournalType` extend additively across values `11..14` (`GRN`, `ISS`, `WHT`, `ADJ`, each `<= 3` ASCII characters), synchronized with SQL Server `CK_DocumentSequence_Type` and `CK_JournalEntry_Type` CHECK constraints and `LedgerReportingService.SourceType`.
5. **Direct manual journal guard in `EfJournalStore`:**
   - `EfJournalStore` rejects direct manual journal postings targeting any active Inventory Asset GL control account fail-closed, ensuring all Inventory Asset GL movements originate exclusively from governed Inventory Financial Commands.

## Concurrency locking and deadlock prevention

Perpetual inventory mutations under concurrent LAN users require strict serialization on `StockBalance` to prevent negative-stock races and opposing-transfer deadlocks:

```mermaid
flowchart TD
    A["Governed Inventory Financial Command"] --> B["Begin SQL Transaction (IsolationLevel.Serializable)"]
    B --> C["Sort Target Keys Ascending by (WarehouseId, ItemId)"]
    C --> D["Acquire StockBalance Row Locks WITH (UPDLOCK, HOLDLOCK)"]
    D --> E{"Sufficient Stock & Policy Valid?"}
    E -- "No" --> F["Fail Closed & Rollback"]
    E -- "Yes" --> G["Compute WAC/FIFO & Last-Unit Rounding Absorption"]
    G --> H["Append Stock Ledger / Update Layers & StockBalance"]
    H --> I["Post Balanced GL Journal via Central Posting (ADR-020)"]
    I --> J["Commit Atomically"]
```

- **Transaction isolation:** Every stock-mutating command executes within `IsolationLevel.Serializable`.
- **Deterministic lock ordering:** Before reading or mutating balances, the persistence handler collects every affected `(WarehouseId, ItemId)` pair (for example, both source and destination rows in a `WHT` transfer or multi-line `ISS`/`ADJ` document), deduplicates and sorts them in strict ascending `(WarehouseId, ItemId)` order, and acquires `WITH (UPDLOCK, HOLDLOCK)` row locks on `StockBalance`.
- **Guarantees:**
  - Two concurrent stock issues competing for the last available units serialize cleanly; the second sees the updated balance and fails closed rather than creating negative stock.
  - Two concurrent opposing inter-warehouse transfers (`Warehouse A -> Warehouse B` and `Warehouse B -> Warehouse A` for the same item) acquire locks in identical `(WarehouseId, ItemId)` order, eliminating cyclic lock deadlocks.

## Mandatory verification scenarios

Every implementation and closure gate for Inventory and Warehousing must verify all ten scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Verification Scenario | Expected Fail-Closed Behavior |
|---|---|---|
| 1 | **WAC receipt, issue/COGS, and last-unit residual rounding absorption** | Multiple WAC receipts followed by fractional/multi-unit issues compute exact `decimal(19,3)` moving average costs (`MidpointRounding.ToEven`); issuing the final remaining unit absorbs residual rounding dust so `QuantityOnHand == 0 => TotalCostValue == 0.000 JOD` and subledger valuation equals the Inventory Control GL account with `0.000` difference. |
| 2 | **FIFO multi-layer consumption & exact GL reconciliation** | Receipts at distinct unit costs create chronological FIFO layers; issues spanning multiple layers deplete oldest layers first, absorb exact remaining layer cost on layer closure, and reconcile to the Inventory Control GL account with `0.000` difference. |
| 3 | **Effective-dated valuation policy & prohibition of silent retroactive switches** | Valuation policy versions apply strictly by effective date; attempting to retroactively alter the valuation method of posted history or silently switch between WAC and FIFO fails closed without mutating posted stock ledger or GL records. |
| 4 | **Landed-cost capitalization & FX receipt conversion** | Foreign-currency stock receipts with freight/customs landed costs convert via `CurrencyMath` (`MidpointRounding.ToEven`), emit append-only `JournalLineCurrencyFact` rows, capitalize landed cost into unit/FIFO layer value, and post balanced `GRN` journals (`Dr Inventory / Cr GRNI or Offset`). |
| 5 | **Inter-warehouse transfer symmetry & deadlock-free concurrency** | Concurrent opposing transfers (`WHT`) between warehouses acquire `StockBalance` locks in deterministic ascending `(WarehouseId, ItemId)` order under `IsolationLevel.Serializable` with `UPDLOCK, HOLDLOCK`, completing without deadlock and preserving exact carrying cost and FIFO provenance. |
| 6 | **Concurrent negative-stock race prevention** | Concurrent stock issues (`ISS`) targeting the same `(WarehouseId, ItemId)` for more than available stock serialize under `IsolationLevel.Serializable` + `UPDLOCK, HOLDLOCK`; the winner posts cleanly and the loser fails closed without allowing negative stock. |
| 7 | **Stock adjustment & physical count variance via `WorkflowApprovalGate`** | Adjustments and physical count variances (`ADJ`) route through `WorkflowApprovalGate` using base-currency `decimal(19,3)` threshold conversion and centralized `BIN2` constants; tampering with a draft after approval invalidates its 8-byte `RowVersion` payload binding and blocks posting fail-closed. |
| 8 | **Partial sales/purchase returns & receipt consumption guard** | Partial sales returns restore stock and cost (`Dr Inventory / Cr COGS`); partial purchase returns deduct unconsumed stock (`Dr GRNI or Return Clearing / Cr Inventory`); attempting to reverse or return against a receipt whose layers/quantities have already been consumed fails closed via the receipt consumption guard. |
| 9 | **SQL immutability triggers (`51015+`), `rejectInventoryLinkedSource`, and `EfJournalStore` manual journal guard** | Direct SQL `UPDATE`/`DELETE` on append-only stock ledger or posted inventory documents fails with error `51015+` (while triggers `51002`–`51013` remain intact); generic reversal of an inventory-linked journal fails closed in `FinancialReversalPersistence` (`rejectInventoryLinkedSource`); direct manual journal posting to an active Inventory Asset GL account is rejected fail-closed in `EfJournalStore`. |
| 10 | **Maintenance Mode, lockstep `11..14` type mapping, and zero `AddColumn` schema isolation** | All mutating Inventory API endpoints attach `FinancialWriteMetadata.Instance` and return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode; `FinancialDocumentType`/`JournalType` (`11..14`: `GRN`, `ISS`, `WHT`, `ADJ`) align with SQL CHECK constraints and `LedgerReportingService.SourceType`; schema verification confirms zero `AddColumn` on pre-existing tables (`Company`, `Party`, `Account`, `PurchaseOrderLine`, `GoodsReceiptLine`, `SalesOrderLine`, `SupplierDocumentLine`, `CustomerDocumentLine`). |

## Performance baseline (`inventory valuation`)

Consistent with LedgerFlow's declared-workload performance measurement policy (`docs/06_testing/report-performance-baseline.md`), inventory valuation read models are measured against a representative SQL Server Express workload rather than arbitrary latency targets:

- **Workload scope:** Measures the `inventory valuation` and inventory-to-GL reconciliation query paths on SQL Server Express under representative multi-warehouse, multi-SKU, multi-layer stock ledger volume (one warm-up execution followed by three measured executions).
- **Correctness invariants under load:** Every measured run must complete without error and verify exact `0.000 JOD` reconciliation between subledger valuation and posted Inventory Asset GL control accounts (`QuantityOnHand == 0 => TotalCostValue == 0.000 JOD`).
- **CI evidence:** Automated SQL Server integration runs capture min/median/max timings and cached SQL Server execution plans (`.sqlplan` and JSON timing records) tied to the commit SHA so future regressions are evaluated against measured evidence rather than uncalibrated thresholds.

## Compliance boundary and local LAN constraints

- **IFRS accounting policy review (`PR-IFRS`, ADR-021):** LedgerFlow implements explicit, effective-dated WAC and FIFO perpetual valuation, landed-cost capitalization, and inventory-to-GL reconciliation in technical alignment with IAS 2 principles. However, technical implementation alone does not constitute statutory IFRS certification; any production or market-facing IFRS compliance claim requires completion of the `PR-IFRS` external professional review checkpoint.
- **Tax and landed-cost governance (`PR-TAX`, ADR-021, ADR-026):** Separation of recoverable input VAT from non-recoverable customs duties or taxes capitalized into inventory landed cost relies on effective-dated tax configuration in the Jordan Tax Engine and remains subject to `PR-TAX` professional review before statutory production activation.
- **Market-ready release claim control (`PR-MARKET`):** End-to-end Jordan market-ready product claims combining Inventory, Purchasing, Sales, Tax, Treasury, and Financial Reporting remain gated by the integrated `PR-MARKET` checkpoint.
- **Jordan PDPL privacy governance (`JO-PDPL-FAQ`, ADR-031):** Warehouse custodian identities, physical count approvers, and attached delivery/customs evidence respect `[privacy]` classification, retention (`EligibleForDispositionReview` without auto-deleting immutable posted history), and active legal-hold controls.
- **Local Windows 11 x64 LAN deployment (ADR-004):** All inventory persistence, SQL Server triggers (`51015+`), serializable `UPDLOCK, HOLDLOCK` concurrency control, valuation calculations, reconciliation queries, Document Management storage, and API/WPF Desktop workflows operate entirely on-premises on Windows 11 x64 with SQL Server Express. No cloud services, external lock coordinators, or Windows Server-only components are required.
