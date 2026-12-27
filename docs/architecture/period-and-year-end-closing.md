# Period and Year-End Closing — architecture and governance

Requirement: `ERP-006` Period / Year-End Closing. Closure condition: Accounting periods transition through controlled Soft Close and Hard Close gates backed by zero-difference cross-module reconciliations; closed periods reject unauthorized financial postings fail-closed; Year-End Close posts a balanced Profit & Loss closing journal (`YEC`) into Retained Earnings without duplicating Balance Sheet carry-forward balances; fiscal rollover seals an immutable SHA-256 Opening Balance Snapshot; and Hard Close / Year-End reopen is strictly LIFO and Maker/Checker workflow-governed under SQL Server immutability and Maintenance Mode invariants.

Decision authority: ADR-039, within ADR-003 (API-mediated access), ADR-004 (SQL Server 2025 Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-008 (server-side number allocation), ADR-010 (local auth & policy authorization), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-020 (central financial posting), ADR-021 (effective-dated regulatory rules), ADR-023 (document evidence integrity), ADR-025 (currency precision & FX), ADR-026 (Jordan Tax Engine), ADR-027 (purchasing source lifecycle), ADR-029 (organizational dimensions), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), ADR-034 (sales source lifecycle), ADR-035 (JoFotara e-invoicing), ADR-036 (cash & treasury), ADR-037 (inventory & warehousing), and ADR-038 (fixed assets).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Continuous-ledger opening balance reporting | `EfPostedJournalReadStore` (`LedgerFlow.Reporting.TrialBalance.Opening`, `GetAccountOpening`) | Sums all prior posted/reversed `acct.JournalEntryLine` rows where `PostingDate < fromDate`, enabling natural Balance Sheet rollover without synthetic opening-balance journals |
| Fiscal calendar & period status baseline | `acct.FiscalYear` (`Open = 0`, `Closed = 1`), `acct.AccountingPeriod` (`Open = 0`, `SoftClosed = 1`, `Locked = 2`) | Preserved with zero `AddColumn` schema mutations; closing state transitions update existing status/lock fields atomically alongside sidecar close records |
| Atomic double-entry posting & reversals | Central Financial Posting (ADR-020), `FinancialReversalPersistence`, `EfJournalStore` | Posts `YEC` (`JournalType.YearEndClose = 19`) closing journals, protects `CK_JournalEntry_PostedBalance` (`TotalDebit > 0`), and enforces `rejectYearEndCloseLinkedSource` |
| Maker/checker reopen approvals | Approval Workflow Engine (`WorkflowApprovalGate`, `WorkflowPayloadBindingFactory`, `[wf]` schema, ADR-030) | Governs Hard Close (`Locked`) period reopen and `Closed` fiscal year reopen with mandatory justification, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants |
| Cross-module subledger reconciliations | AR (ADR-034), AP (ADR-027), Treasury (ADR-036), Inventory (ADR-037), Fixed Assets (ADR-038), Tax (ADR-026), E-Invoicing (ADR-035) | Evaluated deterministically as fail-closed reconciliation blockers before Hard Close and Year-End Close |
| Posted record immutability | SQL Server storage-engine triggers (`51002`–`51019`) | Preserved unmodified on existing `acct` tables; complemented by triggers `51020`–`51021` on sidecar closing run and Opening Balance Snapshot tables |
| Maintenance Mode protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` (ADR-033) | Blocks all mutating `/api/v1/closing/*` endpoints with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during maintenance windows |
| Reporting source classification | `LedgerReportingService.SourceType` | Classifies `YEC` (`19`) posted journals in General Journal, General Ledger, and Trial Balance reporting |

## Domain rules and Continuous-Ledger Year-End Closing Architecture

### Why Balance Sheet accounts roll forward naturally

`EfPostedJournalReadStore` computes opening balances for any reporting window `[fromDate, toDate]` by summing all posted and reversed `acct.JournalEntryLine` rows whose parent `acct.JournalEntry` has `PostingDate < fromDate`. Consequently:

- Every **Balance Sheet** posting account (`AccountClass.Asset = 1`, `AccountClass.Liability = 2`, `AccountClass.Equity = 3`) automatically carries its exact cumulative ending balance from Fiscal Year $N$ as its Day 1 opening balance in Fiscal Year $N + 1$.
- Posting a synthetic Balance Sheet opening-balance journal on Day 1 of Fiscal Year $N + 1$ would add the entire prior balance a second time (**2x double-counting**) and break AR/AP, Treasury, Inventory, and Fixed Assets subledger-to-GL reconciliations.
- Therefore, Year-End Close posts **ONLY** a Profit & Loss closing journal (`YEC`) dated at Fiscal Year $N$'s `EndDate`, clearing `Revenue` (`4`) and `Expense` (`5`) accounts to `0.000` and transferring Net Income (or Net Loss) to the designated **Retained Earnings** equity account (`AccountClass.Equity = 3`, active posting account, non-control).

### Year-End Close (`YEC`) accounting rules and edge cases

| Scenario | P&L Activity | `YEC` Journal (`JournalType = 19`) | `ClosingJournalEntryId` | Retained Earnings Line | `CK_JournalEntry_PostedBalance` Compliance |
|---|---|---|---|---|---|
| **Profit Year** ($\text{NetIncome} > 0.000$) | Non-zero Revenue/Expense | Dr Revenue accounts (credit balances), Cr Expense accounts (debit balances), **Cr Retained Earnings** for $\text{NetIncome}$ | Populated (non-null) | Emitted (Credit) | $\text{TotalDebit} = \text{TotalCredit} > 0$ |
| **Loss Year** ($\text{NetIncome} < 0.000$) | Non-zero Revenue/Expense | Dr Revenue accounts, Cr Expense accounts, **Dr Retained Earnings** for $|\text{NetIncome}|$ | Populated (non-null) | Emitted (Debit) | $\text{TotalDebit} = \text{TotalCredit} > 0$ |
| **Break-Even Year** ($\text{NetIncome} == 0.000$) | Non-zero Revenue and Expense netting to `0.000` | Dr Revenue accounts, Cr Expense accounts (balanced directly) | Populated (non-null) | **Omitted** (no zero-amount line) | $\text{TotalDebit} = \text{TotalCredit} > 0$ |
| **Zero-P&L Year** (no P&L balances) | All Revenue/Expense accounts net to `0.000` | **None posted** | `NULL` | None | No empty journal created |

All monetary calculations use `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`).

### Immutable Opening Balance Snapshot (`acct.FiscalYearOpeningBalanceSnapshot`)

At the moment of Year-End Close (including Zero-P&L and Break-Even years), the closing engine atomically persists an immutable **Opening Balance Snapshot** capturing every non-zero Balance Sheet carry-forward account balance as of the fiscal year end (and verifying that post-closing Revenue and Expense net balances equal `0.000`):

- **Deterministic SHA-256 sealing:** The snapshot header stores a lowercase hexadecimal SHA-256 hash (`SnapshotHashSha256`) computed over a canonical UTF-8 representation of `(CompanyId, FiscalYearId, FiscalYearEndDate, ClosingJournalEntryId, NetIncomeAmount, TotalDebit, TotalCredit)` followed by all snapshot lines sorted strictly by ascending `AccountCode` with fixed 3-decimal `decimal(19,3)` formatting.
- **Audit and reporting role:** Provides tamper-evident rollover evidence for auditors and a fast, verifiable opening-balance baseline for downstream Financial Statements (`ERP-005`) while `acct.JournalEntryLine` remains the sole financial source of truth (ADR-005).

## State transitions: Soft Close -> Hard Close -> Year-End Close -> Strict LIFO Reopen

```mermaid
stateDiagram-v2
    [*] --> Open : Fiscal Year & 12 Periods Created
    Open --> SoftClosed : Soft Close Period (Closing.Period.SoftClose)
    SoftClosed --> Open : Direct Reopen (LIFO check, Closing.Period.Reopen)
    SoftClosed --> Locked : Hard Close Period (Prior periods Locked + Zero Blockers)
    Locked --> SoftClosed : Workflow-Governed LIFO Reopen (WorkflowApprovalGate)
    Locked --> FiscalYearClosed : Year-End Close (All 12 Periods Locked + Zero Blockers -> YEC + SHA-256 Snapshot)
    FiscalYearClosed --> Locked : Workflow-Governed LIFO Year Reopen (Reverses YEC + Supersedes Snapshot)
```

### Transition invariants

1. **Sequential Hard Close:** Accounting period $k$ ($k > 1$) cannot transition to `Locked` (Hard Closed) until period $k - 1$ is already `Locked`.
2. **Posting enforcement by status:**
   - `Open (0)`: Normal operational and manual postings allowed (subject to module/control-account guards).
   - `SoftClosed (1)`: Routine operational subledger postings are blocked; only authorized closing/adjusting postings (`Closing.Period.PostAdjustment`) are permitted while reconciliations are completed.
   - `Locked (2)`: All financial postings (operational, manual, and adjusting) targeting dates in the period are rejected fail-closed.
3. **Year-End Close prerequisites:** All 12 periods of the fiscal year must be `Locked`; all cross-module close gates must pass with zero unresolved blockers; a valid active `AccountClass.Equity` Retained Earnings posting account must be designated; and the `YEC` journal (if non-zero P&L) plus Opening Balance Snapshot commit atomically.
4. **Strict LIFO Reopen:**
   - Reopening period $k$ fails closed if period $k + 1$ is `SoftClosed` or `Locked`, or if the parent `FiscalYear` is `Closed`.
   - Reopening Fiscal Year $Y$ fails closed if Fiscal Year $Y + 1$ is `Closed` or has an active closing run.
   - Reopening a `Locked` period or a `Closed` fiscal year requires Maker/Checker approval via `WorkflowApprovalGate` (ADR-030) with mandatory business justification, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.
   - Reopening a `Closed` fiscal year atomically executes a governed reversal of its `YEC` journal (if `ClosingJournalEntryId IS NOT NULL`), transitions the fiscal year back to `Open`, and marks the associated `FiscalYearOpeningBalanceSnapshot` as `Superseded` without deleting immutable rows.

## Cross-module close gates and reconciliation blockers

Every Hard Close and Year-End Close command runs the full cross-module reconciliation gate suite inside a consistent snapshot read; any failing gate produces a structured blocker code and blocks closure fail-closed:

| # | Module / Gate | Verification Rule | Blocker Condition |
|---|---|---|---|
| 1 | **Trial Balance & GL** | Posted Trial Balance balances (`TotalDebit == TotalCredit`); zero unposted draft journals in period/year | Unbalanced Trial Balance or unposted `JournalStatus.Draft` entries in target window |
| 2 | **Accounts Receivable (AR)** | Customer open-item subledger reconciles to AR control GL accounts (`0.000` variance); zero draft customer documents in period | Non-zero AR control variance or unposted customer invoices/credit notes/receipts |
| 3 | **Accounts Payable (AP)** | Supplier open-item subledger reconciles to AP control GL accounts (`0.000` variance); zero draft supplier documents in period | Non-zero AP control variance or unposted supplier bills/debit notes/payments |
| 4 | **Cash, Banking & Treasury** | Cash/Bank subledger balances reconcile to Cash/Bank GL accounts (`0.000` variance); zero unposted treasury drafts or blocking pending clearing items | Non-zero treasury variance or unposted transfers/adjustments/cheque clearings |
| 5 | **Inventory & Warehousing** | Perpetual inventory subledger valuation reconciles to Inventory Asset GL control accounts (`0.000` variance); zero draft stock documents in period | Non-zero inventory valuation variance or unposted `GRN`/`ISS`/`WHT`/`ADJ` drafts |
| 6 | **Fixed Assets** | Period batch depreciation (`FAD`) posted for the period (or zero eligible depreciable assets verified); asset register Cost, Accumulated Depreciation, and NBV reconcile to GL control accounts (`0.000` variance) | Missing period depreciation run for eligible assets, unposted draft FA events, or non-zero FA-to-GL variance |
| 7 | **Jordan Tax / VAT-GST Engine** | Tax ledger reconciles to tax control GL accounts (`0.000` variance); zero unposted tax adjustments in period | Non-zero tax control variance or unposted tax documents |
| 8 | **Jordan E-Invoicing (JoFotara)** | When e-invoicing enforcement is active, zero unsubmitted or failed mandatory e-invoice queue items in the closing period | Pending/failed mandatory JoFotara submissions in target period |

## Persistence schema (5 sidecar tables + SQL triggers `51020`–`51021`)

To uphold strict schema isolation (ADR-039), **zero `AddColumn` migrations** are permitted on `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.Account`, or any other pre-existing table. All closing state, audit evidence, and rollover snapshots reside in **5 dedicated sidecar tables** in the `acct` schema with composite `(CompanyId, TargetId)` tenant-safe foreign keys:

| # | Sidecar Table (`acct` schema) | Responsibility | Key Constraints & Immutability |
|---|---|---|---|
| 1 | `acct.PeriodCloseChecklistItem` | Company-scoped period close checklist items tracking task status, owner, completion timestamp, and optional evidence reference per `(CompanyId, AccountingPeriodId)` | Composite FK `(CompanyId, AccountingPeriodId)` to `acct.AccountingPeriod`; `RowVersion` concurrency token |
| 2 | `acct.PeriodCloseRun` | Append-only governance log of every period Soft Close, Hard Close, and Reopen execution, capturing gate evaluation snapshot, actor, workflow approval request ID (for reopen), and justification | Composite FK `(CompanyId, AccountingPeriodId)`; protected against `UPDATE`/`DELETE` by **SQL Trigger `51020`** |
| 3 | `acct.FiscalYearCloseRun` | Append-only record of every Fiscal Year-End Close and LIFO Year Reopen execution, storing `RetainedEarningsAccountId`, nullable `ClosingJournalEntryId` (`NULL` for Zero-P&L years), `ReversalJournalEntryId`, `NetIncomeAmount`, and workflow approval reference | Composite FKs to `acct.FiscalYear`, `acct.Account`, and nullable `acct.JournalEntry`; filtered unique active-close index `WHERE [Status] = 1`; protected by **SQL Trigger `51020`** (allowing only governed `Active -> Reopened` status transition) |
| 4 | `acct.FiscalYearOpeningBalanceSnapshot` | Immutable header of the rollover snapshot sealed with deterministic `SnapshotHashSha256`, `FiscalYearCloseRunId`, `TotalDebit`, `TotalCredit`, `AccountCount`, and `Status` (`Active` / `Superseded`) | Composite FK to `acct.FiscalYear` and `acct.FiscalYearCloseRun`; protected by **SQL Trigger `51021`** (allowing only governed `Active -> Superseded` transition on LIFO year reopen; all monetary/hash columns immutable, `DELETE` blocked) |
| 5 | `acct.FiscalYearOpeningBalanceSnapshotLine` | Append-only per-account carry-forward balance lines (`AccountId`, `AccountCode`, `AccountClass`, `DebitBalance`, `CreditBalance`, `NetBalance`) forming the canonical SHA-256 payload | Composite FKs to `acct.FiscalYearOpeningBalanceSnapshot` and `acct.Account`; strictly immutable under **SQL Trigger `51021`** (all `UPDATE` and `DELETE` blocked) |

### Reversal guard and lockstep type extension

- **`rejectYearEndCloseLinkedSource` (`FinancialReversalPersistence`):** Blocks direct generic journal reversal of any journal linked to `acct.FiscalYearCloseRun.ClosingJournalEntryId` (`JournalType.YearEndClose = 19`), guaranteeing that `YEC` journals can only be reversed atomically via the governed LIFO Fiscal Year Reopen command.
- **Lockstep `19` / `YEC` mapping:** `FinancialDocumentType.YearEndClose = 19` and `JournalType.YearEndClose = 19` (`"YEC"`) are registered in lockstep with `CK_DocumentSequence_Type`, `CK_JournalEntry_Type`, and `LedgerReportingService.SourceType`.
- **SQL Triggers `51020`–`51021`:** Installed additively without touching any pre-existing SQL Server immutability triggers (`51002`–`51019`).

## API endpoints (`/api/v1/closing/*`) and permissions (`Closing.*`)

All mutating endpoints attach `FinancialWriteMetadata.Instance` (returning HTTP `503` `MAINTENANCE_MODE_ACTIVE` during Maintenance Mode per ADR-033), require idempotency keys where financial writes occur (ADR-013), and enforce company-scoped authorization (ADR-010):

| Endpoint | Method | Permission | Purpose |
|---|---|---|---|
| `/api/v1/closing/periods/{periodId}/readiness` | `GET` | `Closing.Read` | Evaluates checklist completion and all 8 cross-module reconciliation gates for the target period |
| `/api/v1/closing/periods/{periodId}/checklist` | `GET` / `PUT` | `Closing.Read` / `Closing.Checklist.Manage` | Reads or updates period close checklist items |
| `/api/v1/closing/periods/{periodId}/soft-close` | `POST` | `Closing.Period.SoftClose` | Transitions an `Open` period to `SoftClosed` and records a `PeriodCloseRun` |
| `/api/v1/closing/periods/{periodId}/hard-close` | `POST` | `Closing.Period.HardClose` | Validates sequential prior-period `Locked` state and zero blockers; locks the period (`Locked`) |
| `/api/v1/closing/periods/{periodId}/reopen` | `POST` | `Closing.Period.Reopen` | Executes strict LIFO reopen (`SoftClosed -> Open` directly; `Locked -> SoftClosed` via `WorkflowApprovalGate`) |
| `/api/v1/closing/fiscal-years/{fiscalYearId}/readiness` | `GET` | `Closing.Read` | Evaluates all 12 periods `Locked`, cross-module gates, P&L closing preview (Profit/Loss/Break-Even/Zero-P&L), and Retained Earnings validation |
| `/api/v1/closing/fiscal-years/{fiscalYearId}/year-end-close` | `POST` | `Closing.YearEnd.Execute` | Atomically closes the fiscal year, posts `YEC` journal (unless Zero-P&L), and seals the SHA-256 Opening Balance Snapshot |
| `/api/v1/closing/fiscal-years/{fiscalYearId}/reopen` | `POST` | `Closing.YearEnd.Reopen` | Executes workflow-governed strict LIFO fiscal year reopen, reversing `YEC` (if posted) and superseding the snapshot |
| `/api/v1/closing/fiscal-years/{fiscalYearId}/opening-snapshot` | `GET` | `Closing.Read` | Retrieves the immutable Opening Balance Snapshot, per-account lines, and SHA-256 verification status |

## WPF Desktop workspace

The Desktop closing workspace communicates exclusively with `/api/v1/closing/*` over the API boundary (ADR-003) and provides bilingual (English/Arabic, ADR-024) operational views:

- **Closing Cockpit:** Displays the active fiscal year timeline across all 12 periods (`Open`, `SoftClosed`, `Locked`), highlighting the next chronological closeable period and the sole LIFO-reopenable period.
- **Checklist & Cross-Module Gate Panel:** Shows live pass/fail status across all 8 reconciliation gates (Trial Balance, AR, AP, Banking/Treasury, Inventory, Fixed Assets, Tax, E-Invoicing) with drill-down blocker details and checklist sign-off.
- **Period Action Controls:** Role-gated actions for Soft Close, Hard Close, and Reopen (launching the `WorkflowApprovalGate` justification modal when reopening a `Locked` period).
- **Year-End Close Preview & Execution:** Displays P&L account closing totals, computed Net Income/Loss (explicitly indicating Break-Even or Zero-P&L status), target Retained Earnings equity account selector, and atomic Year-End Close confirmation.
- **Opening Balance Snapshot Inspector:** Displays the sealed `FiscalYearOpeningBalanceSnapshot` lines, carry-forward totals, `YEC` journal link (or `NULL` indicator for Zero-P&L years), and SHA-256 integrity hash verification.

## Mandatory verification matrix (6 mandatory close tests)

Every implementation and closure gate for Period and Year-End Closing (`ERP-006`) must verify all six mandatory test scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Mandatory Verification Test | Expected Fail-Closed Behavior |
|---|---|---|
| 1 | **Continuous-ledger Year-End Close (`YEC`) & zero Balance Sheet double-counting** | Closing a fiscal year with Revenue and Expense activity posts a single balanced `YEC` (`JournalType = 19`) journal dated at fiscal year end transferring Net Income/Loss to Retained Earnings (`AccountClass.Equity`), zeroes all P&L accounts, seals a deterministic SHA-256 `FiscalYearOpeningBalanceSnapshot`, and verifies that `EfPostedJournalReadStore` reports exact 1x Balance Sheet opening balances on Day 1 of the next fiscal year with `0.000` AR/AP/subledger variance. |
| 2 | **Zero-P&L Year & Break-Even Year (`NetIncome == 0.000`) `CK_JournalEntry_PostedBalance` compliance** | Closing a fiscal year with zero P&L activity succeeds cleanly with `ClosingJournalEntryId = NULL` and a valid SHA-256 Opening Balance Snapshot; closing a Break-Even year (`TotalRevenue == TotalExpense > 0`) posts a balanced `YEC` journal that zeroes P&L accounts while omitting any zero-amount Retained Earnings line, satisfying `CK_JournalEntry_PostedBalance` (`TotalDebit > 0`) in both cases. |
| 3 | **Soft Close -> Hard Close sequential enforcement & closed-period posting rejection** | Soft Close blocks routine operational postings while allowing authorized closing adjustments; Hard Close rejects out-of-order period closure when a prior period is not `Locked`; once `Locked`, any attempt to post a journal or subledger document into that period fails closed. |
| 4 | **Cross-module reconciliation blocker enforcement** | Hard Close and Year-End Close fail closed with explicit blocker diagnostics whenever any of the 8 reconciliation gates (Trial Balance/draft journals, AR, AP, Banking/Treasury, Inventory, Fixed Assets missing `FAD` or GL variance, Tax, or active E-Invoicing pending queue) has an unresolved discrepancy, and succeed cleanly once all blockers clear. |
| 5 | **Strict LIFO reopen & workflow-governed Maker/Checker approval** | Out-of-order reopen of an earlier period or fiscal year fails closed; reopening a `Locked` period or `Closed` fiscal year requires Maker/Checker approval through `WorkflowApprovalGate` (invalidating approval on `RowVersion` tamper); reopening a `Closed` fiscal year atomically reverses its `YEC` journal and marks its `FiscalYearOpeningBalanceSnapshot` as `Superseded` without deleting immutable rows. |
| 6 | **Sidecar schema isolation, SQL triggers `51020`–`51021`, `rejectYearEndCloseLinkedSource` & Maintenance Mode** | Schema verification confirms zero `AddColumn` on `acct.FiscalYear`, `acct.AccountingPeriod`, and all pre-existing tables; direct SQL `UPDATE`/`DELETE` on append-only closing run and snapshot tables fails with SQL errors `51020`–`51021` (while triggers `51002`–`51019` remain intact); generic reversal of a `YEC` journal fails closed in `FinancialReversalPersistence` (`rejectYearEndCloseLinkedSource`); and all mutating `/api/v1/closing/*` endpoints return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode. |

## Compliance boundaries and local LAN constraints

- **IFRS closing-readiness boundary (`PR-IFRS`, ADR-021):** LedgerFlow implements controlled period locking, cross-module close gates, continuous-ledger P&L closing into Retained Earnings, and immutable SHA-256 opening-balance snapshots as **IFRS-readiness closing controls**. Technical implementation alone makes **no final IFRS legal-compliance or statutory audit certification claim**; any production or market-facing IFRS compliance claim requires formal completion of the `PR-IFRS` external professional review gate.
- **Market-ready release claim control (`PR-MARKET`):** Integrated Jordan market-ready product claims across Accounting, Subledgers, Tax, E-Invoicing, Closing, and Financial Reporting remain gated by the `PR-MARKET` professional review checkpoint.
- **Jordan PDPL privacy governance (`JO-PDPL-FAQ`, ADR-031):** Operator, checklist owner, and workflow approver identities recorded in closing runs and audit logs respect `[privacy]` classification, retention (`EligibleForDispositionReview` without auto-deleting immutable posted history), and active legal-hold controls.
- **Local Windows 11 x64 LAN deployment (ADR-004):** All closing orchestration, 5 sidecar tables, composite tenant-safe foreign keys, SQL Server immutability triggers (`51020`–`51021`), SHA-256 snapshot sealing, cross-module reconciliation queries, and API/WPF Desktop workflows operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express. No cloud services, external schedulers, or Windows Server-only components are required.
