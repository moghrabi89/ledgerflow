# Non-ledger budgeting, rolling forecasting, and variance governance

- **ID:** ADR-042
- **Status:** Accepted

## Context

Budgeting & Forecasting (`ERP-012`) delivers governed operational and capital budgets, formal budget revisions and reallocations, rolling forecasts, and Budget-vs-Actual variance analysis reconciled to the exact same Chart of Accounts (`acct.Account`), fiscal calendar (`acct.FiscalYear`, `acct.AccountingPeriod`), and five-dimension organizational taxonomy (`ERP-011`) used by posted General Ledger actuals. Its core closure guarantee is that budgets and forecasts are **independently governed planning artifacts** that reconcile mathematically to Trial Balance and Financial Statement actuals (`ERP-005`) with **zero unexplained difference (`0.000`)**, without ever posting to `acct.JournalEntry` or creating a competing ledger.

LedgerFlow already provides the accounting, continuous-ledger reporting, organizational dimension, approval workflow, closing, financial statement, output rendering, privacy, immutability, and operational foundations that Budgeting & Forecasting must consume rather than duplicate (ADR-003, ADR-004, ADR-005, ADR-007, ADR-008, ADR-010, ADR-011, ADR-012, ADR-013, ADR-014, ADR-015, ADR-017, ADR-019, ADR-020, ADR-024, ADR-025, ADR-028, ADR-029, ADR-030, ADR-031, ADR-032, ADR-033, ADR-039, ADR-041):

- **Core Accounting & General Ledger (`acct`)** owns `acct.Account` (`AccountClass`: `Asset = 1`, `Liability = 2`, `Equity = 3`, `Revenue = 4`, `Expense = 5`), `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, `EfPostedJournalReadStore` (`Status IN (Posted, Reversed)`), and SQL Server storage-engine immutability triggers (`51002`–`51032`).
- **Organizational Dimensions (`ERP-011`, ADR-029)** owns the five company-scoped organizational dimensions (`Branch`, `CostCenter`, `Department`, `ProfitCenter`, `Project`) and their typed foreign-key columns (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId`) on `acct.JournalEntryLine`.
- **Approval Workflow Engine (`ERP-013`, ADR-030)** provides centralized maker/checker orchestration through `WorkflowApprovalGate` and `WorkflowPayloadBindingFactory` (8-byte SQL Server `RowVersion` + SHA-256 canonical payload binding), role-based step permissions, delegation, and append-only decision audit.
- **Period and Year-End Closing (ADR-039) & Financial Statements (`ERP-005`, ADR-041)** define `JournalType.YearEndClose (19)` (`YEC`), governed LIFO Fiscal Year Reopen via `JournalType.Reversal (5)` (`ReversalOfJournalEntryId -> YEC`, denoted `RX(YEC)`), and the Reversed Year-End Close Exclusion Rule for P&L and variance parity.
- **Output Rendering & PDF Export (ADR-028)** establishes WPF `FixedDocument` plus the project-owned deterministic raster PDF writer as the sole presentation and PDF output pipeline without third-party PDF packages.
- **Transport Security & Maintenance Mode (ADR-033)** enforces fail-closed write blocking (`FinancialWriteMetadata.Instance`) during maintenance windows.

Implementing budgeting naively introduces four structural failure modes that threaten ledger integrity and reporting accuracy:

1. **Competing ledger pollution:** Posting planned or forecast amounts into `acct.JournalEntry` (or maintaining a writable shadow actuals cache) blurs the boundary between legal accounting truth and management planning, risking Trial Balance and Financial Statement contamination.
2. **SQL Server nullable unique-index pitfalls:** A budget line may target any subset of the five optional organizational dimensions (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId`). Standard SQL Server unique indexes treat `NULL` values as equal, while filtered indexes cannot cleanly cover all `2^5 = 32` null/non-null combinations—creating either duplicate budget lines for the same `(Account, Period, DimensionSlice)` or broken uniqueness constraints.
3. **Silent reconciliation drift & unbudgeted actuals omission:** Performing a `LEFT JOIN` from budget lines to posted actuals silently drops posted actuals on accounts or dimension slices that have no planned budget line (or carry null dimensions), causing reported actuals in Budget-vs-Actual views to disagree with the Trial Balance and Financial Statements (`ERP-005`).
4. **Hard-blocking operational GL posting:** Treating budget limits as hard posting locks inside the central posting engine (`acct.JournalEntry`) would block legitimate, legally binding accounting entries (such as statutory payroll, tax accruals, supplier invoices, or bank charges) and compromise ledger completeness.

## Decision

Budgeting & Forecasting (`ERP-012`) is implemented as a dedicated non-ledger planning, governance, rolling-forecast, and variance-analysis domain (`LedgerFlow.Domain.Budgeting` and its persistence, application, API, and Desktop adapters) operating strictly alongside posted ledger truth.

### Non-ledger governance and zero competing ledger

1. **Strict separation from `acct.JournalEntry`:**
   - Budgets, budget revisions, budget transfers, and rolling forecasts are governed planning artifacts. They MUST NEVER post to `acct.JournalEntry` or `acct.JournalEntryLine`, MUST NEVER mutate General Ledger balances, and MUST NEVER maintain a competing summary ledger or shadow actuals table.
2. **Single source of actuals truth:**
   - All actual figures in Budget-vs-Actual variance analysis and Rolling Forecasts are derived live on the server from posted `acct.JournalEntryLine` rows using `decimal(19,3)` base currency and `CurrencyMath` (`MidpointRounding.ToEven`, ADR-011), with zero client-side financial calculation.

### Shared account and five-dimension taxonomy alignment (`DimensionKey` pattern)

1. **Canonical taxonomy alignment:**
   - Every planned line references the company's authoritative `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, and any combination of the five `ERP-011` organizational dimensions (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId`).
2. **Composite tenant-safe FKs + binary `DimensionKey`:**
   - To avoid SQL Server nullable unique-index pitfalls across five optional dimension columns while preserving strict relational referential integrity, `acct.BudgetLine` and `acct.BudgetRevisionLine` store:
     - All **5 nullable dimension columns** (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId`), each constrained by a composite tenant-safe foreign key `(CompanyId, <Dimension>Id)` to the corresponding `org.*` table; **and**
     - A deterministic, server-computed canonical **`DimensionKey`** column collated with **`Latin1_General_100_BIN2`** (encoding all five dimension slots in fixed canonical order with an explicit sentinel for `NULL` slots).
   - Uniqueness per budget version is enforced deterministically via a single unique index on `(CompanyId, BudgetVersionId, AccountId, AccountingPeriodId, DimensionKey)`, guaranteeing exact one-to-one dimensional identity across all `32` null/non-null dimension combinations without SQL Server nullable-index ambiguity.

### Lifecycle and centralized Maker/Checker workflow governance (`WorkflowApprovalGate`)

1. **Governed version lifecycle:**
   - Every budget or rolling-forecast version follows a strict, forward-governed lifecycle:
     - **`Draft -> Lines -> Approved -> Locked -> Superseded`**
   - A `Draft` header transitions through line authoring and validation (`Lines`), requires centralized approval to become `Approved`, can be frozen as `Locked` to prevent further baseline revisions, and transitions to `Superseded` when replaced by a newer approved baseline or reforecast version.
2. **Centralized `WorkflowApprovalGate` integration (ADR-030):**
   - Budgeting MUST NOT invent a parallel approval state machine. All approval decisions flow through LedgerFlow's centralized `WorkflowApprovalGate` using two dedicated policy keys:
     - **`"budget-version-approve"`** for approving a budget or rolling-forecast version;
     - **`"budget-revision-approve"`** for approving a budget transfer or formal supplementary/reduction revision.
3. **8-byte `RowVersion` and SHA-256 payload binding:**
   - Both approval gates bind strictly through `WorkflowPayloadBindingFactory` (ADR-030) using the persisted **8-byte SQL Server `RowVersion`** and a **lowercase SHA-256 hash** over the canonicalized material payload (header metadata plus ordered lines).
   - Any edit to the version header or its lines after submission invalidates the binding and fails closed, enforcing maker/checker segregation of duties so the creator cannot approve their own submission.

### Budget Transfer Conservation Law vs. formal revisions

1. **Budget Transfer Conservation Law (`Sum(DeltaAmount) == 0.000`):**
   - A **Budget Transfer** reallocates planned funds across accounts, periods, or organizational dimension slices within an approved budget version without changing the total planned envelope.
   - Server-side domain and application invariants MUST enforce **`Sum(DeltaAmount) == 0.000`** (`decimal(19,3)`) across all lines of a transfer revision before submission and before approval/application. Any non-zero net transfer fails closed.
2. **Formal Supplementary and Reduction Revisions:**
   - Changes that intentionally increase (`Supplementary`) or decrease (`Reduction`) the total planned budget envelope MUST be created as explicitly typed formal revisions (never disguised as transfers), carry documented business justification, pass through `"budget-revision-approve"` maker/checker governance, and preserve full additive lineage from the original approved baseline.

### Budget-vs-Actual variance polarity, `FULL OUTER` reconciliation, and Reversed YEC exclusion

1. **Variance polarity rules:**
   - Variance sign conventions are strictly deterministic by `acct.Account.AccountClass` and line purpose so positive variances consistently represent **Favorable** performance and negative variances represent **Unfavorable** performance:
     - **Revenue (`AccountClass = Revenue`):** `Variance = Actual - Budget` (actual exceeding budget is favorable).
     - **Expense & CapEx (`AccountClass = Expense`, and capital-expenditure `Asset` budget lines):** `Variance = Budget - Actual` (actual below budget is favorable).
     - **Liability & Equity (`AccountClass IN (Liability, Equity)`):** **`Neutral`** polarity (signed difference is reported without favorable/unfavorable classification).
2. **Zero-budget `null` utilization rule:**
   - Budget utilization (`Actual / Budget * 100`) MUST return **`null`** whenever `Budget == 0.000` (including all `Unbudgeted` actual rows), never dividing by zero and never emitting synthetic `0%`, `100%`, `Infinity`, or `NaN` values.
3. **`FULL OUTER` actuals union & zero-difference (`0.000`) reconciliation:**
   - Budget-vs-Actual queries execute a **`FULL OUTER` union** between effective planned lines (baseline `acct.BudgetLine` plus approved `acct.BudgetRevisionLine` deltas) and posted `acct.JournalEntryLine` actuals across the requested `(Account, Period, 5 Dimensions)` scope:
     - Posted actuals carrying `NULL` organizational dimension values are explicitly grouped and surfaced under **`Unassigned`**.
     - Posted actuals on accounts or dimension combinations with no planned budget line are explicitly surfaced as **`Unbudgeted`** (`Budget = 0.000`, `Utilization = null`).
   - Because no posted actual row within the reporting scope is dropped, total reported actuals reconcile mathematically to the Trial Balance and Financial Statements (`ERP-005`, ADR-041) with **exact `0.000` unexplained difference**.
4. **Reversed Year-End Close Exclusion Rule (`YEC (19)` + `RX(YEC)`):**
   - Actuals aggregation preserves `Status IN (Posted, Reversed)` parity with `EfPostedJournalReadStore` while strictly excluding **BOTH**:
     1. `JournalType.YearEndClose (19)` (`YEC`), **AND**
     2. Any `JournalType.Reversal (5)` journal whose `ReversalOfJournalEntryId` references a `JournalType.YearEndClose (19)` journal (`RX(YEC)`).
   - Operational reversals (`JournalType.Reversal (5)` targeting non-`YEC` entries) remain included so reversed operational transactions net cleanly to `0.000`, ensuring identical actuals across open, closed, and reopened fiscal years (ADR-039, ADR-041).

### Rolling forecast semantics and advisory/warning threshold policy

1. **Rolling Forecast (`Actuals + Reforecast`):**
   - A rolling forecast evaluates each period in the forecast horizon deterministically against period close state:
     - **Elapsed / closed periods** automatically source posted GL actuals (governed by `Status IN (Posted, Reversed)` and the `YEC (19)` + `RX(YEC)` exclusion rule).
     - **Remaining open / future periods** source the governed planned or reforecast amounts from the active forecast version and its approved revisions.
   - Total Full-Year / Horizon Forecast equals `Sum(ElapsedPeriodActuals) + Sum(RemainingPeriodForecast)` with exact `decimal(19,3)` precision.
2. **Advisory / Warning Threshold Policy (non-blocking GL):**
   - Budget versions and organizational scopes support configurable warning and critical utilization thresholds (e.g., warning at 80%, critical at 100%).
   - Exceeding a threshold surfaces structured **Advisory / Warning** indicators across variance APIs, Desktop workbenches, and audit telemetry.
   - Threshold policies are strictly **advisory/warning** and MUST NEVER block operational GL posting (`acct.JournalEntry`) across V1 or ERP modules, preserving legal accounting completeness and regulatory posting continuity.

### Additive sidecar persistence (4 tables) and Day-1 SQL immutability triggers (`51033`–`51036`)

1. **Zero `AddColumn` on pre-existing tables:**
   - Budgeting & Forecasting persistence MUST NOT execute `AddColumn` or alter `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, `org.*`, `core.Company`, or any other pre-existing table.
   - All planning and revision state resides in **4 dedicated additive sidecar tables** in the `acct` schema linked via composite `(CompanyId, TargetId)` tenant-safe foreign keys:
     1. **`acct.BudgetVersion`**: company-scoped version header (`Budget` or `RollingForecast`), fiscal year reference, version code/name (bilingual En/Ar), status (`Draft`, `Lines`, `Approved`, `Locked`, `Superseded`), supersession lineage (`SupersedesBudgetVersionId`), threshold policy settings, workflow approval metadata, and 8-byte SQL Server `RowVersion`.
     2. **`acct.BudgetLine`**: baseline planned amounts (`decimal(19,3)`) per `(AccountId, AccountingPeriodId, BranchId, CostCenterId, DepartmentId, ProfitCenterId, ProjectId)` with canonical `DimensionKey` (`Latin1_General_100_BIN2`), 5 composite tenant-safe dimension FKs, and unique index `(CompanyId, BudgetVersionId, AccountId, AccountingPeriodId, DimensionKey)`.
     3. **`acct.BudgetRevision`**: revision header (`Transfer`, `Supplementary`, `Reduction`) linked to `acct.BudgetVersion`, revision number, business justification, status (`Draft`, `Submitted`, `Approved`, `Rejected`, `Cancelled`), net delta summary, workflow approval metadata, and 8-byte SQL Server `RowVersion`.
     4. **`acct.BudgetRevisionLine`**: per-slice revision delta (`DeltaAmount` in `decimal(19,3)`) with `(AccountId, AccountingPeriodId)`, 5 composite tenant-safe dimension FKs, and canonical `DimensionKey` (`Latin1_General_100_BIN2`).
2. **Day-1 SQL Server immutability triggers (`51033`–`51036`):**
   - Storage-engine immutability is enforced from Day 1 via four dedicated SQL Server triggers, explicitly covering **`AFTER INSERT, UPDATE, DELETE`** on both child tables so rows cannot be injected into, modified in, or removed from approved/locked/superseded parents:
     - **Trigger `51033` (`acct.BudgetVersion`):** Protects `Approved`, `Locked`, and `Superseded` headers against deletion and unauthorized modification (permitting only governed status transitions such as `Approved -> Locked` and `Approved/Locked -> Superseded`).
     - **Trigger `51034` (`acct.BudgetLine`, `AFTER INSERT, UPDATE, DELETE`):** Rejects any `INSERT`, `UPDATE`, or `DELETE` when the parent `acct.BudgetVersion` is in `Approved`, `Locked`, or `Superseded` status.
     - **Trigger `51035` (`acct.BudgetRevision`):** Protects finalized (`Approved`, `Rejected`, `Cancelled`) revision headers against unauthorized modification or deletion.
     - **Trigger `51036` (`acct.BudgetRevisionLine`, `AFTER INSERT, UPDATE, DELETE`):** Rejects any `INSERT`, `UPDATE`, or `DELETE` when the parent `acct.BudgetRevision` is no longer mutable (`Approved`, `Rejected`, or `Cancelled`).
   - All pre-existing SQL Server immutability triggers (`51002`–`51032`) remain completely unmodified.

### Output rendering (`FixedDocument` + raster PDF per ADR-028)

- Budget schedules, revision/transfer audit sheets, rolling forecasts, and Budget-vs-Actual variance reports render exclusively through LedgerFlow's established `PrintLayoutDocument -> FixedDocumentRenderer -> project-owned deterministic raster PDF writer` pipeline (ADR-028), supporting bilingual English/Arabic output (ADR-024) with zero third-party PDF packages and zero client-side financial recalculation.

## Consequences

- Budgets, revisions, and rolling forecasts remain strictly governed planning artifacts that never pollute `acct.JournalEntry` or introduce a competing ledger.
- The canonical `DimensionKey` (`Latin1_General_100_BIN2`) paired with five composite tenant-safe dimension FKs eliminates SQL Server nullable unique-index pitfalls while preserving relational integrity across all `ERP-011` dimensions.
- Reusing `WorkflowApprovalGate` (`"budget-version-approve"` and `"budget-revision-approve"`) with 8-byte `RowVersion` + SHA-256 payload binding enforces uniform maker/checker governance without duplicating workflow machinery.
- The Budget Transfer Conservation Law (`Sum(DeltaAmount) == 0.000`) guarantees reallocations never silently expand the planned envelope, while formal Supplementary/Reduction revisions preserve explicit approval lineage.
- `FULL OUTER` actuals union (surfacing `Unassigned` and `Unbudgeted` actuals) combined with strict `YEC (19)` + `RX(YEC)` exclusion guarantees `0.000` reconciliation difference against the Trial Balance and Financial Statements (`ERP-005`).
- Advisory/warning thresholds provide proactive budget control visibility without risking operational GL posting deadlocks.
- Day-1 SQL Server immutability triggers (`51033`–`51036`, including `AFTER INSERT, UPDATE, DELETE` on child tables) protect approved baselines and revisions at the storage engine with zero schema alterations to pre-existing tables.
- **Local Windows 11 x64 LAN deployment constraints:** All budgeting persistence (4 additive sidecar tables, canonical `DimensionKey` `Latin1_General_100_BIN2`, composite tenant-safe FKs, SQL triggers `51033`–`51036`), `WorkflowApprovalGate` payload binding, `FULL OUTER` Budget-vs-Actual and Rolling Forecast queries, `/api/v1/budgeting/*` endpoints, and WPF `FixedDocument` + raster PDF rendering (ADR-028) operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express (ADR-004). No cloud services, external planning/BI servers, third-party PDF packages, or Windows Server-only components are required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients manage budget versions, lines, revisions, transfers, variance reports, and rolling forecasts exclusively through `/api/v1/budgeting/*` REST endpoints.
- **ADR-004 (SQL Server 2025 Express):** All 4 sidecar `acct` tables, `Latin1_General_100_BIN2` `DimensionKey` indexes, composite `(CompanyId, TargetId)` foreign keys, CHECK constraints, and triggers `51033`–`51036` run natively on SQL Server 2025 Express on Windows 11 x64.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** Budgeting never posts to `acct.JournalEntry`, never creates a competing ledger, and never blocks operational GL posting via advisory threshold policies.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Approved/locked/superseded versions, baseline lines, and finalized revisions are protected at the storage engine by triggers `51033`–`51036` (including `AFTER INSERT, UPDATE, DELETE` on child tables), leaving triggers `51002`–`51032` completely unmodified.
- **ADR-008 (Server-side number allocation):** Version codes and revision numbers are allocated and validated server-side per company.
- **ADR-010 (Policy authorization):** All budgeting read, authoring, approval, and locking operations are gated by granular `Budgeting.*` company-scoped permissions.
- **ADR-011 & ADR-025 (Decimal precision & FX):** All planned amounts, transfer deltas (`Sum(DeltaAmount) == 0.000`), actuals, variances, and forecasts use `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`); floating-point arithmetic is prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Mutating budgeting commands enforce idempotency keys, full audit attribution, and permanent retention of approved/superseded baselines and revisions.
- **ADR-015 & ADR-024 (Bilingual collation & localization):** Version labels, revision justifications, variance polarity indicators, `Unassigned`/`Unbudgeted` labels, threshold warnings, and WPF print/PDF layouts support English and Arabic natively (while `DimensionKey` uses deterministic `Latin1_General_100_BIN2`).
- **ADR-017 (Responsibility-based naming):** All domain types, sidecar tables, API routes, permissions, and permanent documentation use responsibility-based domain names without stage or phase identifiers.
- **ADR-028 (PDF export renderer):** Print preview and PDF export use the existing WPF `FixedDocument` + project-owned deterministic raster PDF writer with zero third-party PDF packages and zero client-side recalculation.
- **ADR-029 (Organizational dimensions):** All five `ERP-011` dimensions are enforced via composite tenant-safe foreign keys and canonical `DimensionKey` uniqueness, matching `acct.JournalEntryLine` slicing and surfacing `Unassigned` actuals.
- **ADR-030 (Approval workflow engine):** Version and revision approvals reuse `WorkflowApprovalGate` (`"budget-version-approve"` and `"budget-revision-approve"`) with 8-byte `RowVersion` + SHA-256 payload binding and maker/checker separation.
- **ADR-031 (Privacy & data governance):** Creator, submitter, and approver identities recorded on budgeting records and audit logs respect `[privacy]` classification, retention, and legal-hold controls.
- **ADR-033 (Maintenance Mode):** All mutating `/api/v1/budgeting/*` endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
- **ADR-039 & ADR-041 (Period/Year-End Closing & Financial Statements):** Variance and rolling forecast actuals enforce `Status IN (Posted, Reversed)` parity, exclude both `YEC (19)` and `RX(YEC)`, use closed-period boundaries for rolling forecasts, and reconcile to Trial Balance and Financial Statements with `0.000` difference.
