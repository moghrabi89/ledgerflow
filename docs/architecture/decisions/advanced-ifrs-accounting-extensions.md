# Advanced IFRS accounting extensions (IAS 2 NRV/LCM, IAS 16 Revaluation/OCI, IAS 36 Impairment Reversal, IAS 21 Overdrawn & General Monetary FX, and IFRS 15 Deferred Revenue Schedules)

- **ID:** ADR-047
- **Status:** Accepted

## Context

LedgerFlow's initial operational subledgers and IFRS Accounting Readiness baseline (`ADR-025`, `ADR-034`, `ADR-036`, `ADR-037`, `ADR-038`, `ADR-040`) deliberately scoped financial measurement strictly to the capabilities actually implemented in code so that documented accounting policies remained truthful to subledger behavior:

- **Inventory (`ADR-037`):** Perpetual Weighted Average Cost (WAC) and FIFO valuation without Lower of Cost or Net Realizable Value (NRV / LCM) write-down and reversal automation.
- **Fixed Assets (`ADR-038`):** Cost Model with depreciation and impairment loss posting without IAS 16 Revaluation Model (OCI surplus/deficit routing) or IAS 36 capped impairment loss reversals.
- **Foreign Exchange (`ADR-025`, `ADR-036`):** Monetary FX revaluation to Profit & Loss for standard AR/AP and positive cash/bank balances without explicit handling for overdrawn foreign-currency bank facilities or general monetary balance-sheet accounts.
- **Sales & Receivables (`ADR-034`):** Point-in-time invoice revenue posting without structured IFRS 15 contract-liability (deferred revenue) recognition schedules across periods or milestones.

As Jordan entities prepare for full IFRS financial reporting and the `2027-01-01` IFRS 18 transition boundary (`JO-JSC-IFRS18`, `ADR-040`), four recurring advanced IFRS accounting requirements must be supported natively in the domain and central posting pipeline without weakening existing ledger invariants (`ADR-005`, `ADR-007`, `ADR-011`, `ADR-020`, `ADR-032`), introducing unapproved synthetic journal types, mutating posted history, or bypassing the fail-closed `PR-IFRS` external professional review boundary.

## Decision

Advanced IFRS accounting capabilities are implemented as pure, deterministic domain engines integrated with LedgerFlow's existing central posting pipeline (`ADR-020`) and additive sidecar persistence discipline (`ADR-032`, `ADR-040`), covering four standards: **IAS 2**, **IAS 16 / IAS 36**, **IAS 21**, and **IFRS 15**.

### 1. IAS 2 Inventory Lower of Cost or Net Realizable Value (NRV / LCM) & Reversal

1. **Deterministic LCM measurement:**
   - Inventory carrying cost (WAC or FIFO per `ADR-037`) is evaluated against Net Realizable Value (`NRV = EstimatedSellingPrice - EstimatedCompletionAndSellingCosts`) at the governed currency scale (`decimal(19,3)` base JOD, `ADR-011`).
   - When `NRV < CarryingCost`, the required write-down equals `CarryingCost - NRV` (Debit Inventory Write-Down Expense / COGS, Credit Inventory / NRV Allowance).
2. **Capped NRV reversal:**
   - When subsequent evidence increases NRV above current carrying amount, any write-down reversal is strictly capped at the cumulative prior NRV write-down balance so that carrying value **never exceeds original historical cost**.
3. **Governed `JournalType` reuse:**
   - IAS 2 NRV write-downs and reversals post exclusively through existing `JournalType.InventoryAdjustment (14)` (`ADR-020`, `ADR-037`), preserving full compatibility with `EfPostedJournalReadStore`, inventory subledger reconciliation, and `ADR-041` statement derivation.

### 2. IAS 16 Revaluation Model (OCI) & IAS 36 Impairment Loss Reversal

1. **IAS 16 Revaluation Model with OCI surplus/deficit ordering:**
   - Asset classes opted into the Revaluation Model evaluate fair value against current carrying amount with deterministic OCI/P&L split:
     - **Upward revaluation:** First reverses any prior P&L revaluation decrease previously recognized on the same asset; any remaining upward increment credits **Revaluation Surplus (Equity / OCI)**.
     - **Downward revaluation:** First debits any existing **Revaluation Surplus (OCI)** balance accumulated for that asset; any excess downward deficit is recognized in **Profit & Loss**.
2. **IAS 36 Capped Impairment Loss Reversal:**
   - Prior impairment losses on depreciable assets may be reversed only when recoverable amount increases, strictly capped so the post-reversal carrying amount **never exceeds the deemed historical carrying amount** (the carrying amount, net of depreciation, that would have been determined had no impairment loss been recognized in prior periods).
   - Reversals credit P&L (or OCI for revalued assets consistent with IAS 16/IAS 36 interaction) without altering prior posted depreciation or impairment journals (`ADR-007`).
3. **Governed `JournalType` reuse:**
   - IAS 16 revaluations and IAS 36 impairment reversals post exclusively through existing `JournalType.FixedAssetAdjustment (18)` (`ADR-020`, `ADR-038`).

### 3. IAS 21 Overdrawn Foreign-Currency Bank Balances & General Monetary FX Revaluation

1. **Overdrawn FX bank & liability-polarity treatment:**
   - Foreign-currency bank accounts in an overdrawn state (credit carrying balance) are classified as monetary liabilities rather than monetary assets during closing-rate revaluation, reversing gain/loss polarity (`PriorBaseCarryingAmount - RevaluedBaseAmount`) so strengthening foreign currencies accurately produce FX losses and weakening currencies produce FX gains.
2. **General monetary account coverage:**
   - Period-end monetary FX revaluation extends beyond AR/AP and positive bank balances to cover general foreign-currency monetary assets and liabilities (e.g., loans, deposits, accrued monetary obligations) translated at the governed closing spot rate (`ADR-025`) to Profit & Loss.
3. **Governed `JournalType` reuse:**
   - All monetary FX revaluation entries post exclusively through existing `JournalType.FxRevaluation (6)` (`ADR-020`, `ADR-025`).

### 4. IFRS 15 Deferred Revenue & Contract Liability Schedules

1. **Pure-domain schedule engine (`LedgerFlow.Domain.Sales.DeferredRevenueScheduleEngine`):**
   - Models contract-liability recognition schedules across three deterministic methods (`DeferredRevenueRecognitionMethod`):
     - **`StraightLineMonthly (1)`:** Splits `[StartDate, EndDate]` into calendar-month slices, allocates `Round(TotalAmount / N, CurrencyScale)` (`MidpointRounding.ToEven`, `ADR-011`, `ADR-025`) per period, and places the exact residual (`TotalAmount - AllocatedSum`) on the final period.
     - **`ExactDaysProRata (2)`:** Splits `[StartDate, EndDate]` into calendar-month slices (respecting leap-year month lengths), weights each slice by inclusive days `(SliceEnd - SliceStart + 1) / TotalInclusiveDays`, and places the exact residual on the final slice.
     - **`MilestoneManual (3)`:** Validates non-empty milestones with every `RecognitionDate` within `[StartDate, EndDate]`, every milestone `Amount > 0` within `CurrencyScale`, and `Sum(Milestones) == TotalAmount`.
2. **Zero rounding drift invariant:**
   - For every valid schedule across supported currency scales (`0..4`, including JOD 3-decimal `decimal(19,3)` indivisible amounts such as `100.000 / 3 -> 33.333, 33.333, 33.334`), `Sum(Allocation.Amount) == Request.TotalAmount` holds with **exact zero rounding drift**, and no schedule line may carry a negative amount.
3. **Fail-closed contract cancellation:**
   - `DeferredRevenueScheduleEngine.ValidateCancellation(totalAmount, recognizedAmount)` returns the exact remaining unrecognized contract liability (`totalAmount - recognizedAmount`) and fails closed whenever `recognizedAmount >= totalAmount`, `totalAmount <= 0`, or `recognizedAmount < 0`.
4. **Governed `JournalType` reuse:**
   - Contract-liability recognition and cancellation/reversal journals post through existing governed `JournalType.General (1)` and `JournalType.Reversal (5)` (`ADR-020`, `ADR-034`), maintaining full auditability and zero synthetic ledger paths.

### 5. Reuse of Existing Governed `JournalType`s & Additive Persistence Discipline

- None of the four advanced IFRS extensions introduce new `JournalType` enum values or alter pre-existing ledger tables (`acct.JournalEntry`, `acct.JournalEntryLine`, `acct.Account`, `acct.FiscalYear`).
- Reusing `JournalType.InventoryAdjustment (14)`, `JournalType.FixedAssetAdjustment (18)`, `JournalType.FxRevaluation (6)`, `JournalType.General (1)`, and `JournalType.Reversal (5)` guarantees seamless continuity with `EfPostedJournalReadStore`, closed-year `JournalType.YearEndClose (19)` exclusion (`ADR-039`, `ADR-040`), Trial Balance / AR / AP reconciliation, and `ADR-041` financial statement derivation.
- Any persisted schedule, revaluation, or NRV tracking tables follow the additive sidecar pattern with SQL Server storage-engine immutability guards (`ADR-032`) without modifying existing triggers `51001`–`51051`.

### 6. Fail-Closed `PR-IFRS` Professional Review Boundary

- Expanding subledger engines to support IAS 2 NRV/LCM, IAS 16 Revaluation/OCI, IAS 36 Impairment Reversal, IAS 21 Overdrawn/General Monetary FX, and IFRS 15 Deferred Revenue Schedules keeps `ADR-040`'s policy truthfulness invariant intact as each engine is delivered.
- However, software implementation **never** replaces external professional accounting sign-off. The fail-closed **`PR-IFRS`** (and **`PR-MARKET`**) activation gates and authority-refresh checks (`IFRS-2026`, `IFRS-JORDAN`, `JO-JSC-IFRS18`) defined in `ADR-040` remain strictly mandatory before any entity may assert statutory IFRS compliance.

## Invariants

- **Zero rounding drift (IFRS 15):** Every schedule produced by `DeferredRevenueScheduleEngine.BuildSchedule` satisfies `Sum(Amount) == TotalAmount` at the requested currency scale (`0..4`, `MidpointRounding.ToEven`) with no negative allocations.
- **Fail-closed cancellation (IFRS 15):** `ValidateCancellation` returns exact `totalAmount - recognizedAmount` and rejects cancellation if `recognizedAmount >= totalAmount`.
- **Cost & deemed-carrying caps (IAS 2 & IAS 36):** NRV reversals never exceed original inventory cost; IAS 36 impairment reversals never exceed deemed historical carrying amount net of depreciation.
- **OCI-first revaluation ordering (IAS 16):** Upward revaluations reverse prior P&L decreases before crediting OCI; downward revaluations consume existing asset OCI surplus before charging P&L.
- **Polarity-accurate monetary FX (IAS 21):** Overdrawn FX bank accounts and general monetary liabilities reverse gain/loss polarity relative to monetary assets.
- **Governed `JournalType` reuse & immutability:** All postings flow through existing governed `JournalType`s (`1`, `5`, `6`, `14`, `18`) without mutating posted journals or weakening SQL immutability triggers (`ADR-007`, `ADR-032`).
- **Fail-closed `PR-IFRS` boundary:** External `PR-IFRS` and `PR-MARKET` checkpoints remain mandatory and unbypassable (`ADR-040`).

## Consequences

- LedgerFlow supports advanced IFRS measurement and recognition workflows (IAS 2, IAS 16, IAS 36, IAS 21, IFRS 15) with pure, unit-tested domain math and exact JOD 3-decimal precision (`ADR-011`).
- Reusing existing governed `JournalType`s avoids breaking downstream reporting, year-end closing (`ADR-039`), or report-mapping completeness gates (`ADR-040`, `ADR-041`).
- Entities can adopt deferred-revenue scheduling, NRV/LCM adjustments, asset revaluations, impairment reversals, and full monetary FX revaluation while preserving strict historical immutability and honest `PR-IFRS` claim boundaries.
- **Local Windows 11 x64 LAN deployment constraints:** All advanced IFRS domain engines, additive sidecar persistence, central posting adapters, and API/Desktop workflows execute entirely on-premises on Windows 11 x64 LAN hosts with SQL Server 2025 Express (`ADR-004`), with zero cloud dependencies or third-party valuation services.

## Compliance with platform invariants

- **ADR-005 & ADR-020 (Ledger truth & central posting):** Every financial effect posts balanced entries to `acct.JournalEntry` / `acct.JournalEntryLine` using existing governed `JournalType`s (`1`, `5`, `6`, `14`, `18`).
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Revaluations, reversals, NRV adjustments, and deferred-revenue recognitions post forward-dated or reversal journals; posted history is never mutated.
- **ADR-011 & ADR-025 (JOD precision & FX):** All calculations enforce `MidpointRounding.ToEven`, `decimal(19,3)` base JOD precision, and exact zero rounding drift on schedules.
- **ADR-013 & ADR-014 (Idempotency & retention):** Posting commands enforce idempotency and retain full historical audit lineage.
- **ADR-017 (Responsibility-based naming):** All engines, types, and documentation use responsibility-based accounting names without planning-stage identifiers.
- **ADR-021 & ADR-040 (Regulated rules & `PR-IFRS` gate):** Policies remain truthfully aligned with implemented subledger capabilities, and external `PR-IFRS` / `PR-MARKET` sign-off remains fail-closed.
- **ADR-033 (Maintenance Mode):** All mutating endpoints fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
- **ADR-037, ADR-038, ADR-034 & ADR-036 (Operational subledgers):** Extensions compose cleanly with Inventory, Fixed Assets, Sales, and Treasury subledgers without breaking existing invariants.

## Related requirements

- `ERP-005` (Financial Statements), `ERP-006` (Inventory & Warehousing), `ERP-007` (Fixed Assets), `ERP-009` (Sales & Receivables), `ERP-010` (Cash, Banking & Treasury), `ERP-015` (IFRS Accounting Readiness)
- `ADR-004`, `ADR-005`, `ADR-007`, `ADR-011`, `ADR-013`, `ADR-014`, `ADR-017`, `ADR-020`, `ADR-021`, `ADR-025`, `ADR-032`, `ADR-033`, `ADR-034`, `ADR-036`, `ADR-037`, `ADR-038`, `ADR-039`, `ADR-040`, `ADR-041`
- Professional review checkpoints: `PR-IFRS`, `PR-MARKET`

## Verification

Automated domain, persistence, and API tests must verify:

1. `DeferredRevenueScheduleEngine.BuildSchedule` produces exact zero-drift schedules (`Sum == TotalAmount`) for `StraightLineMonthly` (including JOD 3-decimal indivisible amounts such as `100.000 / 3 -> 33.333, 33.333, 33.334`), `ExactDaysProRata` (including leap years and partial months), and `MilestoneManual`, while rejecting invalid inputs fail-closed.
2. `DeferredRevenueScheduleEngine.ValidateCancellation` returns exact unrecognized residual balances and rejects cancellation once `recognizedAmount >= totalAmount`.
3. IAS 2 NRV write-downs and reversals cap reversals at original cost and post via `JournalType.InventoryAdjustment (14)`.
4. IAS 16 revaluations enforce OCI/P&L ordering, IAS 36 impairment reversals cap at deemed historical carrying amount, and both post via `JournalType.FixedAssetAdjustment (18)`.
5. IAS 21 overdrawn FX bank accounts and general monetary accounts apply exact asset/liability polarity and post via `JournalType.FxRevaluation (6)`.
6. Governance validation (`tools/validate_governance.py`) passes with `ADR-047` registered and accepted, while `PR-IFRS` remains fail-closed.
