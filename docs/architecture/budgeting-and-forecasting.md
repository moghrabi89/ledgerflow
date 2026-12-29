# Budgeting & Forecasting — architecture and governance invariants

Requirement: `ERP-012` Budgeting & Forecasting. Closure condition: Operational budgets, formal budget revisions and transfers, rolling forecasts, and Budget-vs-Actual variance analysis are independently governed non-ledger planning artifacts aligned to `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, and all five `ERP-011` organizational dimensions; approvals flow through centralized `WorkflowApprovalGate` (`ERP-013`, ADR-030) with 8-byte `RowVersion` / SHA-256 payload binding; Budget-vs-Actual `FULL OUTER` actuals reconcile mathematically to Trial Balance and Financial Statement actuals (`ERP-005`, ADR-041) with **zero unexplained difference (`0.000`)**; advisory thresholds never block GL posting; and bilingual `FixedDocument` + raster PDF output (ADR-028) operates end-to-end on the local Windows 11 x64 LAN baseline.

Decision authority: ADR-042, within ADR-003 (API-mediated access), ADR-004 (SQL Server 2025 Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-008 (server-side number allocation), ADR-010 (local auth & policy authorization), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-015 (bilingual collation), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-020 (central financial posting), ADR-024 (bilingual localization), ADR-025 (currency precision & FX), ADR-028 (PDF export renderer), ADR-029 (organizational dimensions), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), ADR-039 (period and year-end closing), and ADR-041 (financial statements derivation and output lineage).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Posted ledger truth & continuous rollover | `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.Account` (`AccountClass`), `acct.FiscalYear`, `acct.AccountingPeriod`, `EfPostedJournalReadStore` (`Status IN (Posted, Reversed)`) | Single source of truth for all Budget-vs-Actual figures and elapsed-period Rolling Forecast actuals; Budgeting never posts to `acct.JournalEntry` |
| Five-dimension organizational taxonomy | `org.Branch`, `org.CostCenter`, `org.Department`, `org.ProfitCenter`, `org.Project` and typed dimension columns on `acct.JournalEntryLine` (`ERP-011`, ADR-029) | Shared dimensional taxonomy enforced via 5 composite tenant-safe FKs and canonical `DimensionKey` (`Latin1_General_100_BIN2`) on budget and revision lines |
| Centralized maker/checker governance | `WorkflowApprovalGate` & `WorkflowPayloadBindingFactory` (`ERP-013`, ADR-030) | Governs `"budget-version-approve"` and `"budget-revision-approve"` with 8-byte `RowVersion` + SHA-256 payload binding and maker/checker segregation of duties |
| Year-end close & statement parity | `JournalType.YearEndClose (19)` (`YEC`), `JournalType.Reversal (5)` (`RX(YEC)`), closed-period boundaries (ADR-039, ADR-041) | Enforces dual `YEC` + `RX(YEC)` exclusion for `0.000` Trial Balance / Financial Statement reconciliation and distinguishes elapsed/closed periods in Rolling Forecasts |
| Bilingual print & deterministic PDF output | `PrintLayoutDocument` -> `FixedDocumentRenderer` -> project-owned raster PDF writer (ADR-028) | Renders budget schedules, revision sheets, rolling forecasts, and variance reports directly from server-approved DTOs without third-party PDF libraries |
| SQL storage-engine immutability | Existing SQL triggers `51002`–`51032` (ADR-032, ADR-039, ADR-040, ADR-041) | Preserved completely unmodified; complemented by Day-1 triggers `51033`–`51036` (including `AFTER INSERT, UPDATE, DELETE` on child tables) |
| Maintenance Mode write protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` (ADR-033) | Fails closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) on all mutating `/api/v1/budgeting/*` endpoints |

## Domain rules and reconciliation invariants

All planned amounts, revision deltas, actuals, variances, and rolling forecasts are computed server-side in `decimal(19,3)` base currency using `CurrencyMath` (`MidpointRounding.ToEven`, ADR-011) with zero competing ledger.

### Non-ledger boundary, lifecycle, and Maker/Checker workflow

- **Non-ledger governance:** Budgets and rolling forecasts are planning artifacts only. They never create `acct.JournalEntry` records, never alter GL balances, and never duplicate actuals in a writable shadow cache.
- **Version lifecycle:** `Draft -> Lines -> Approved -> Locked -> Superseded`.
- **Centralized approval (`WorkflowApprovalGate`, ADR-030):**
  - Policy key **`"budget-version-approve"`** gates `Lines -> Approved` for budget and rolling-forecast versions.
  - Policy key **`"budget-revision-approve"`** gates approval of budget transfers and formal supplementary/reduction revisions.
  - Both gates bind to the persisted **8-byte SQL Server `RowVersion`** and **SHA-256 canonical payload hash** via `WorkflowPayloadBindingFactory`, failing closed on stale payloads or maker self-approval.

### Budget Transfer Conservation Law vs. formal revisions

| Revision Type | Envelope Invariant | Governance Requirement |
|---|---|---|
| **Transfer** (`Transfer`) | **`Sum(DeltaAmount) == 0.000`** (`decimal(19,3)`) across all revision lines; net change to version total must be exact zero | Maker/checker approval via `"budget-revision-approve"` + conservation check at draft, submission, and approval |
| **Supplementary** (`Supplementary`) | Net positive delta (`Sum(DeltaAmount) > 0.000`) expanding the planned envelope | Explicit business justification + maker/checker approval via `"budget-revision-approve"` |
| **Reduction** (`Reduction`) | Net negative delta (`Sum(DeltaAmount) < 0.000`) reducing the planned envelope | Explicit business justification + maker/checker approval via `"budget-revision-approve"` |

### Variance polarity, `FULL OUTER` actuals union, and Reversed YEC exclusion

| Account Class / Line Scope | Variance Formula | Polarity Semantics |
|---|---|---|
| **Revenue** (`AccountClass = Revenue`) | `Actual - Budget` | Positive = **Favorable**; Negative = **Unfavorable** |
| **Expense & CapEx** (`AccountClass = Expense`, CapEx `Asset` lines) | `Budget - Actual` | Positive = **Favorable**; Negative = **Unfavorable** |
| **Liability & Equity** (`AccountClass IN (Liability, Equity)`) | `Actual - Budget` (signed delta) | **`Neutral`** (no favorable/unfavorable classification) |

- **Zero-budget `null` utilization rule:** Utilization percentage (`Actual / Budget * 100`) MUST return **`null`** whenever `Budget == 0.000` (never dividing by zero and never emitting `0%`, `100%`, `Infinity`, or `NaN`).
- **`FULL OUTER` actuals union (`0.000` reconciliation):** Budget-vs-Actual combines effective planned lines (baseline `acct.BudgetLine` + approved `acct.BudgetRevisionLine` deltas) with posted `acct.JournalEntryLine` actuals via a **`FULL OUTER` union**. Actuals with null dimension keys are surfaced explicitly under **`Unassigned`**, and actuals with no matching planned line are surfaced under **`Unbudgeted`** (`Budget = 0.000`, `Utilization = null`). Total reported actuals reconcile to the Trial Balance and Financial Statements (`ERP-005`) with **exact `0.000` difference**.
- **Reversed Year-End Close Exclusion Rule:** Actuals queries maintain `Status IN (Posted, Reversed)` parity with `EfPostedJournalReadStore` while strictly excluding **BOTH** `JournalType.YearEndClose (19)` (`YEC`) **AND** any `JournalType.Reversal (5)` whose `ReversalOfJournalEntryId` references a `YEC (19)` journal (`RX(YEC)`).

### Rolling Forecast semantics and advisory/warning thresholds

- **Rolling Forecast (`Actuals + Reforecast`):** Elapsed/closed accounting periods automatically pull posted GL actuals (applying `Status IN (Posted, Reversed)` and `YEC` + `RX(YEC)` exclusion), while remaining open/future periods use the governed planned/reforecast amounts.
- **Advisory / Warning Threshold Policy:** Configurable warning and critical utilization thresholds evaluate live consumption against effective budgets and surface structured advisory warnings in API responses and Desktop views. Thresholds are strictly **advisory/warning** and MUST NEVER block operational GL posting (`acct.JournalEntry`).

## Persistence schema (4 additive sidecar tables + SQL triggers `51033`–`51036`)

To preserve strict schema isolation (ADR-042), **zero `AddColumn` migrations** are permitted on `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, `org.*`, `core.Company`, or any other pre-existing table. All budgeting persistence resides in **4 dedicated additive sidecar tables** in the `acct` schema with composite `(CompanyId, TargetId)` tenant-safe foreign keys:

| # | Sidecar Table (`acct` schema) | Responsibility | Key Constraints & Immutability |
|---|---|---|---|
| 1 | `acct.BudgetVersion` | Version header (`Budget` / `RollingForecast`), fiscal year reference, bilingual code/name, lifecycle status (`Draft`, `Lines`, `Approved`, `Locked`, `Superseded`), supersession link, advisory threshold policy, workflow approval attribution, and 8-byte `RowVersion` | Composite FKs to `core.Company`, `acct.FiscalYear`, and optional self-FK `SupersedesBudgetVersionId`; unique `(CompanyId, VersionCode)`; protected by **SQL Trigger `51033`** |
| 2 | `acct.BudgetLine` | Baseline planned amounts (`decimal(19,3)`) per `(AccountId, AccountingPeriodId)` and 5 optional `ERP-011` dimensions (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId`) plus server-computed canonical `DimensionKey` (`Latin1_General_100_BIN2`) | Composite FKs to `acct.BudgetVersion`, `acct.Account`, `acct.AccountingPeriod`, and all 5 `org.*` dimension tables; unique `(CompanyId, BudgetVersionId, AccountId, AccountingPeriodId, DimensionKey)`; protected by **SQL Trigger `51034`** (`AFTER INSERT, UPDATE, DELETE`) |
| 3 | `acct.BudgetRevision` | Revision header (`Transfer`, `Supplementary`, `Reduction`), server-allocated revision number, justification, status (`Draft`, `Submitted`, `Approved`, `Rejected`, `Cancelled`), net delta summary, workflow approval attribution, and 8-byte `RowVersion` | Composite FKs to `core.Company` and `acct.BudgetVersion`; unique `(CompanyId, BudgetVersionId, RevisionNumber)`; protected by **SQL Trigger `51035`** |
| 4 | `acct.BudgetRevisionLine` | Per-slice additive delta (`DeltaAmount` in `decimal(19,3)`) targeting `(AccountId, AccountingPeriodId)`, 5 optional `ERP-011` dimensions, and canonical `DimensionKey` (`Latin1_General_100_BIN2`) | Composite FKs to `acct.BudgetRevision`, `acct.Account`, `acct.AccountingPeriod`, and all 5 `org.*` dimension tables; protected by **SQL Trigger `51036`** (`AFTER INSERT, UPDATE, DELETE`) |

### SQL Server immutability triggers (`51033`–`51036`)

- **Trigger `51033` (`acct.BudgetVersion`):** Rejects deletion and unauthorized mutation of `Approved`, `Locked`, and `Superseded` budget versions (allowing only governed lifecycle transitions such as `Approved -> Locked` and `Approved/Locked -> Superseded`).
- **Trigger `51034` (`acct.BudgetLine`, `AFTER INSERT, UPDATE, DELETE`):** Rejects any `INSERT`, `UPDATE`, or `DELETE` on budget lines belonging to an `Approved`, `Locked`, or `Superseded` `acct.BudgetVersion`.
- **Trigger `51035` (`acct.BudgetRevision`):** Rejects unauthorized mutation or deletion of finalized (`Approved`, `Rejected`, `Cancelled`) budget revisions.
- **Trigger `51036` (`acct.BudgetRevisionLine`, `AFTER INSERT, UPDATE, DELETE`):** Rejects any `INSERT`, `UPDATE`, or `DELETE` on revision lines belonging to a finalized (`Approved`, `Rejected`, `Cancelled`) `acct.BudgetRevision`.
- All pre-existing SQL Server immutability triggers (`51002`–`51032`) remain completely untouched.

## API endpoints (`/api/v1/budgeting/*`) and permissions (`Budgeting.*`)

All endpoints enforce company-scoped authorization (ADR-010). Mutating endpoints attach `FinancialWriteMetadata.Instance` (returning HTTP `503` `MAINTENANCE_MODE_ACTIVE` during Maintenance Mode per ADR-033) and enforce idempotency keys (ADR-013):

| Endpoint | Method | Permission | Purpose |
|---|---|---|---|
| `/api/v1/budgeting/versions` | `GET` / `POST` | `Budgeting.Read` / `Budgeting.Manage` | Lists budget/forecast versions or creates a new `Draft` version header (`FinancialWriteMetadata.Instance`) |
| `/api/v1/budgeting/versions/{versionId}` | `GET` / `PUT` | `Budgeting.Read` / `Budgeting.Manage` | Retrieves version details + lines, or updates a `Draft`/`Lines` version header (`RowVersion` concurrency) |
| `/api/v1/budgeting/versions/{versionId}/lines` | `PUT` | `Budgeting.Manage` | Upserts/replaces baseline lines for a `Draft`/`Lines` version, computing canonical `DimensionKey` (`Latin1_General_100_BIN2`) |
| `/api/v1/budgeting/versions/{versionId}/submit` | `POST` | `Budgeting.Manage` | Submits version to `WorkflowApprovalGate` (`"budget-version-approve"`) bound to 8-byte `RowVersion` + SHA-256 payload |
| `/api/v1/budgeting/versions/{versionId}/approve` | `POST` | `Budgeting.Approve` | Completes maker/checker approval via `WorkflowApprovalGate` and transitions version to `Approved` |
| `/api/v1/budgeting/versions/{versionId}/lock` | `POST` | `Budgeting.Lock` | Transitions an `Approved` version to `Locked` |
| `/api/v1/budgeting/versions/{versionId}/supersede` | `POST` | `Budgeting.Lock` | Marks an `Approved`/`Locked` version as `Superseded` by a newer approved version |
| `/api/v1/budgeting/versions/{versionId}/revisions` | `GET` / `POST` | `Budgeting.Read` / `Budgeting.Manage` | Lists revisions or creates a `Transfer` (`Sum(DeltaAmount) == 0.000`), `Supplementary`, or `Reduction` revision |
| `/api/v1/budgeting/revisions/{revisionId}/submit` | `POST` | `Budgeting.Manage` | Submits revision to `WorkflowApprovalGate` (`"budget-revision-approve"`) with `RowVersion` + SHA-256 payload binding |
| `/api/v1/budgeting/revisions/{revisionId}/approve` | `POST` | `Budgeting.Approve` | Completes maker/checker approval via `WorkflowApprovalGate` and finalizes the revision |
| `/api/v1/budgeting/variance` | `GET` | `Budgeting.Read` | Computes Budget-vs-Actual variance with `FULL OUTER` actuals union (`Unassigned`/`Unbudgeted`), polarity rules, `null` zero-budget utilization, `YEC`+`RX(YEC)` exclusion, and advisory threshold alerts |
| `/api/v1/budgeting/rolling-forecast` | `GET` | `Budgeting.Read` | Computes Rolling Forecast combining posted GL actuals for elapsed/closed periods with planned/reforecast amounts for remaining periods |

## WPF Desktop workspace and print/PDF output pipeline

The Desktop Budgeting & Forecasting workspace communicates exclusively through `/api/v1/budgeting/*` over the API boundary (ADR-003) and provides bilingual (English/Arabic, ADR-024) planning and variance workflows:

- **Budget & Forecast Workbench:** Authoring grid for `Draft`/`Lines` versions scoped by `acct.Account`, `acct.AccountingPeriod`, and the five `ERP-011` organizational dimensions, with lifecycle status badges (`Draft -> Lines -> Approved -> Locked -> Superseded`) and workflow submission/approval actions.
- **Revisions & Transfers Console:** Supports creating `Transfer` revisions (displaying a live `Sum(DeltaAmount) == 0.000` conservation indicator) as well as formal `Supplementary` and `Reduction` revisions with justification and maker/checker status tracking.
- **Budget-vs-Actual & Rolling Forecast Explorer:** Interactive variance and rolling-forecast view displaying polarity indicators (Favorable/Unfavorable/Neutral), explicit `Unassigned` and `Unbudgeted` actual rows, `null` (`—`) utilization when budget is `0.000`, advisory threshold warning banners, and `0.000` Trial Balance reconciliation totals.
- **Print & Raster PDF Pipeline (ADR-028):**
  ```text
  server-approved BudgetVersion, BudgetRevision, Variance, or RollingForecast DTO
  -> budgeting template adapter
  -> PrintLayoutDocument
  -> FixedDocumentRenderer (WPF bilingual English/Arabic shaping)
  -> exact FixedPage visuals
  -> project-owned deterministic raster PDF writer (atomic temp-file swap)
  ```
  No third-party PDF packages are used, and the Desktop client performs zero financial recalculation.

## Mandatory verification matrix (acceptance tests)

Every implementation and closure gate for Budgeting & Forecasting (`ERP-012`) must verify all mandatory acceptance scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Mandatory Acceptance Test | Expected Verified Behavior |
|---|---|---|
| 1 | **Non-ledger isolation & `DimensionKey` (`Latin1_General_100_BIN2`) uniqueness** | Creating, approving, revising, and locking budgets produces zero `acct.JournalEntry` records; all 5 composite tenant-safe dimension FKs enforce cross-company isolation; duplicate `(CompanyId, BudgetVersionId, AccountId, AccountingPeriodId, DimensionKey)` rows are rejected cleanly across all null/non-null dimension combinations. |
| 2 | **Centralized `WorkflowApprovalGate` (`RowVersion` + SHA-256) & lifecycle transitions** | `"budget-version-approve"` and `"budget-revision-approve"` enforce maker/checker segregation of duties, fail closed when payload or 8-byte `RowVersion` changes after submission, and enforce valid `Draft -> Lines -> Approved -> Locked -> Superseded` transitions. |
| 3 | **Budget Transfer Conservation Law vs. formal revisions** | `Transfer` revisions with `Sum(DeltaAmount) != 0.000` fail closed; balanced transfers (`Sum(DeltaAmount) == 0.000`) preserve the version total; `Supplementary` and `Reduction` revisions require explicit type, justification, and workflow approval. |
| 4 | **Variance polarity, `null` zero-budget utilization & `FULL OUTER` `0.000` reconciliation** | Revenue (`Actual - Budget`), Expense/CapEx (`Budget - Actual`), and Liability/Equity (`Neutral`) polarities compute accurately; `Budget == 0.000` returns `Utilization = null`; `FULL OUTER` actuals union surfaces both `Unassigned` and `Unbudgeted` actuals and reconciles to Trial Balance / Financial Statements (`ERP-005`) with `0.000` difference. |
| 5 | **Reversed Year-End Close Exclusion Rule (`YEC (19)` + `RX(YEC)`)** | Closing a fiscal year (`YEC (19)`) and reopening it via LIFO reopen (`RX(YEC)`) produces identical Budget-vs-Actual and Rolling Forecast actuals while preserving `Status IN (Posted, Reversed)` parity for operational reversals. |
| 6 | **Rolling Forecast (`Actuals + Reforecast`) & non-blocking advisory thresholds** | Elapsed/closed periods automatically reflect posted GL actuals while remaining open periods reflect planned/reforecast amounts; threshold breaches emit advisory/warning alerts without ever blocking operational `acct.JournalEntry` posting. |
| 7 | **Day-1 SQL immutability (`51033`–`51036`), zero `AddColumn`, Maintenance Mode & ADR-028 PDF** | Schema verification confirms zero `AddColumn` on all pre-existing tables; SQL `INSERT`/`UPDATE`/`DELETE` violations on approved/finalized versions, revisions, and child lines fail with SQL errors `51033`–`51036` (triggers `51002`–`51032` intact); mutating endpoints return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode; bilingual `FixedDocument` + raster PDF export succeeds without client recalculation. |

## Compliance boundaries and local LAN constraints

- **Accounting-truth & non-blocking GL boundary (ADR-005, ADR-020):** Budgeting & Forecasting is strictly a non-ledger management planning and variance governance capability. Advisory threshold warnings never block legal General Ledger posting, and planned figures never enter `acct.JournalEntry`.
- **Jordan PDPL privacy governance (`JO-PDPL-FAQ`, ADR-031):** Creator, submitter, and approver identities recorded on budgeting tables and audit logs respect `[privacy]` classification, retention, and legal-hold controls.
- **Local Windows 11 x64 LAN deployment (ADR-004, ADR-028):** All 4 additive sidecar tables, `Latin1_General_100_BIN2` `DimensionKey` indexes, composite tenant-safe foreign keys, Day-1 SQL Server immutability triggers (`51033`–`51036`), `WorkflowApprovalGate` bindings, `FULL OUTER` variance and rolling-forecast queries, `/api/v1/budgeting/*` endpoints, and WPF `FixedDocument` + project-owned raster PDF rendering operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express. No cloud services, external planning/BI engines, third-party PDF packages, or Windows Server-only components are required.
