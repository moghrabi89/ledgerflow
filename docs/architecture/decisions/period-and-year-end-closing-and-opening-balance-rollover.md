# Period and year-end closing, continuous-ledger rollover and opening balance snapshots

- **ID:** ADR-039
- **Status:** Accepted

## Context

Period and Year-End Closing (`ERP-006`) governs controlled monthly/periodic soft close and hard close transitions, cross-module reconciliation close gates, fiscal year-end Profit & Loss closing into Retained Earnings, immutable opening-balance rollover evidence, and workflow-governed Last-In, First-Out (LIFO) reopen controls. Its closure guarantee is that closed periods reject unauthorized financial postings, fiscal year-end closing zeroes out Profit & Loss accounts cleanly into Retained Earnings without double-counting Balance Sheet carry-forward balances, and every close and reopen event is backed by immutable SQL-guarded audit evidence.

LedgerFlow already provides the accounting, reporting, subledger, workflow, document-evidence, privacy, immutability, and operational foundations that Period and Year-End Closing must consume rather than duplicate (ADR-005, ADR-007, ADR-008, ADR-011, ADR-012, ADR-013, ADR-014, ADR-019, ADR-020, ADR-021, ADR-023, ADR-025, ADR-026, ADR-027, ADR-029, ADR-030, ADR-031, ADR-032, ADR-033, ADR-034, ADR-035, ADR-036, ADR-037, ADR-038):

- **Core Accounting & General Ledger** owns `acct.FiscalYear` (`Status IN (0, 1)` — `Open`, `Closed`), `acct.AccountingPeriod` (`Status IN (0, 1, 2)` — `Open`, `SoftClosed`, `Locked`), `acct.Account` (`AccountClass`: `Asset = 1`, `Liability = 2`, `Equity = 3`, `Revenue = 4`, `Expense = 5`), `acct.JournalEntry`, `acct.JournalEntryLine`, `CK_JournalEntry_PostedBalance` (`TotalDebit = TotalCredit AND TotalDebit > 0`), and SQL Server storage-engine immutability triggers (`51002`–`51019`).
- **Continuous-Ledger Reporting (`EfPostedJournalReadStore`)** computes Trial Balance opening balances (`LedgerFlow.Reporting.TrialBalance.Opening`) and General Ledger account opening balances (`LedgerFlow.Reporting.GetAccountOpening`) continuously across all prior posted and reversed journals where `PostingDate < fromDate` (historically termed `EntryDate < fromDate` in reporting specifications).
- **Central Financial Posting** (ADR-020) enforces balanced, idempotent, period-checked double-entry posting and governed reversals (`FinancialReversalPersistence`).
- **Operational Subledgers** (AR/Sales ADR-034, AP/Purchasing ADR-027, Cash/Banking/Treasury ADR-036, Inventory & Warehousing ADR-037, Fixed Assets ADR-038, Jordan Tax Engine ADR-026, and JoFotara E-Invoicing ADR-035) maintain control-account reconciliation invariants against posted `acct.JournalEntryLine` balances.
- **Approval Workflow Engine** (ADR-030) provides `WorkflowApprovalGate` and `WorkflowPayloadBindingFactory` in the `[wf]` schema for maker/checker routing, delegation, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.
- **Transport Security & Maintenance Mode** (ADR-033) enforces fail-closed write blocking (`FinancialWriteMetadata.Instance`) during maintenance windows across financial write endpoints.

Because `EfPostedJournalReadStore` computes opening balances continuously across all posted journals prior to `fromDate`, posting a synthetic Balance Sheet opening-balance journal on Day 1 of the new fiscal year would cause **2x double-counting** of every Asset, Liability, and Equity account and permanently break AR/AP subledger-to-GL reconciliations and control-account invariants. Equally, closing periods via an unchecked status toggle without cross-module reconciliation gates, strict LIFO reopen ordering, workflow-governed reopen approval, SQL immutability guards, or sidecar persistence isolation would allow silent history tampering, premature period closure, or schema coupling onto pre-existing `acct.FiscalYear` and `acct.AccountingPeriod` tables.

## Decision

Period and Year-End Closing is implemented as a dedicated domain and orchestration module (`LedgerFlow.Domain.Closing` and its persistence, application, API, and Desktop adapters) enforcing a **Continuous-Ledger Year-End Closing Architecture** through the single governed Financial Command boundary (ADR-020).

### Continuous-Ledger Year-End Closing Architecture

1. **Profit & Loss-only closing journal (`JournalType.YearEndClose = 19`, prefix `"YEC"`):**
   - Year-End Close posts **ONLY** a balanced Profit & Loss closing journal dated at the fiscal year's `EndDate` (`FinancialDocumentType.YearEndClose = 19`, `JournalType.YearEndClose = 19`, server-side sequential numbering prefix `"YEC"`, `<= 3` ASCII characters per ADR-008).
   - Every posting account in `AccountClass.Revenue` (`4`) and `AccountClass.Expense` (`5`) with a non-zero net fiscal-year balance is zeroed out (debiting net-credit Revenue accounts and crediting net-debit Expense accounts, or vice versa for contra/debit-balance Revenue or credit-balance Expense accounts).
   - The resulting net income (or net loss) is transferred in the same balanced journal entry to the company's designated **Retained Earnings** equity account (`AccountClass.Equity = 3`, active posting account, non-control).
2. **Natural Balance Sheet rollover (zero synthetic opening-balance journals):**
   - Balance Sheet accounts (`AccountClass.Asset = 1`, `AccountClass.Liability = 2`, `AccountClass.Equity = 3`) roll forward naturally across the fiscal year boundary in `EfPostedJournalReadStore` because all prior posted journals (`PostingDate < newFiscalYearStartDate`) already accumulate into opening balances.
   - Year-End Close MUST NEVER post a synthetic Balance Sheet opening-balance journal (`OpeningBalance` carry-forward entry), eliminating 2x double-counting and preserving exact AR, AP, Cash/Bank, Inventory, and Fixed Assets subledger-to-GL reconciliations.
3. **Zero-P&L Year edge case (`ClosingJournalEntryId = NULL`):**
   - When a fiscal year has zero net activity across all `Revenue` and `Expense` posting accounts (every P&L account nets to `0.000` base currency), Year-End Close succeeds cleanly **without** posting a closing journal (`ClosingJournalEntryId = NULL`).
   - This preserves `CK_JournalEntry_PostedBalance` (`TotalDebit > 0`) while still completing the fiscal year close transition and recording the immutable Opening Balance Snapshot.
4. **Break-Even Year edge case (`NetIncome == 0.000`):**
   - When Revenue and Expense accounts carry non-zero balances whose net income equals exact `0.000` base currency (`TotalRevenue == TotalExpense`), the `YEC` closing journal emits the balancing Revenue and Expense zeroing lines and **omits the zero-amount Retained Earnings line**.
   - This satisfies `CK_JournalEntry_PostedBalance` (`TotalDebit = TotalCredit AND TotalDebit > 0`) and `JournalRules` (no zero-amount journal lines) while still zeroing all P&L accounts.

### Immutable Opening Balance Snapshot (`acct.FiscalYearOpeningBalanceSnapshot`)

- Upon completing Year-End Close (including Zero-P&L and Break-Even years), the closing engine atomically captures an immutable, append-only **Opening Balance Snapshot** (`acct.FiscalYearOpeningBalanceSnapshot` and its per-account line table `acct.FiscalYearOpeningBalanceSnapshotLine`).
- Each snapshot records the exact post-closing Balance Sheet carry-forward debit/credit/net balances per active posting account (plus verification that post-close P&L net balances equal `0.000`) as of the fiscal year end, sealed with a deterministic **SHA-256 hash** computed over the canonicalized, account-code-ordered snapshot payload (`decimal(19,3)` base currency).
- The snapshot serves as the verifiable, tamper-evident rollover artifact for external auditors and downstream Financial Statements (`ERP-005`) without duplicating posted journal entries.

### Soft Close -> Hard Close -> Year-End Close -> Strict LIFO Reopen state machine

Period and fiscal year lifecycle transitions operate strictly on existing `acct.AccountingPeriod.Status` (`Open = 0`, `SoftClosed = 1`, `Locked = 2` representing Hard Closed) and `acct.FiscalYear.Status` (`Open = 0`, `Closed = 1`) backed by sidecar close-run and checklist records:

- **Soft Close (`Open -> SoftClosed`):** Restricts routine operational postings to the period while allowing authorized closing adjustments, reconciliation review, and checklist completion.
- **Hard Close (`SoftClosed -> Locked`):** Requires strict chronological ordering (every prior period in the fiscal year must already be `Locked`), completion of mandatory close checklist items, and zero unresolved cross-module reconciliation blockers. Once `Locked`, all financial postings to the period are rejected fail-closed.
- **Year-End Close (`FiscalYear.Open -> FiscalYear.Closed`):** Requires all 12 accounting periods of the fiscal year to be `Locked` (Hard Closed), zero unresolved cross-module reconciliation blockers, a validated Retained Earnings equity account, and atomic execution of the `YEC` journal (when non-zero P&L exists) and the SHA-256 Opening Balance Snapshot.
- **Strict LIFO Reopen:** Reopening is permitted **strictly in Last-In, First-Out chronological order**:
  - A `SoftClosed` or `Locked` accounting period cannot be reopened while any subsequent period in the fiscal year is closed or while its parent `FiscalYear` is `Closed`.
  - A `Closed` fiscal year cannot be reopened while any subsequent fiscal year is `Closed` or has posted year-end closing entries.
  - Reopening a `Closed` fiscal year atomically reverses its `YEC` closing journal (when `ClosingJournalEntryId IS NOT NULL`) via governed reversal and marks its Opening Balance Snapshot as superseded/reversed without deleting immutable history.
- **Workflow-Governed Reopen:** Reopening a Hard Closed (`Locked`) accounting period or a `Closed` fiscal year MUST pass through `WorkflowApprovalGate` (ADR-030) with mandatory business justification, maker/checker separation, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.

### Cross-module reconciliation blockers (close gates)

Hard Close and Year-End Close evaluate deterministic, fail-closed cross-module reconciliation gates before allowing transition; any unresolved blocker aborts the close atomically:

1. **Trial Balance & General Ledger:** Zero unbalanced posted journals, zero unposted draft journals within the closing period/year, and Trial Balance `TotalDebit == TotalCredit`.
2. **Accounts Receivable (AR):** Customer subledger open balances reconcile to AR control GL accounts with `0.000` variance; zero unposted draft customer documents in period.
3. **Accounts Payable (AP):** Supplier subledger open balances reconcile to AP control GL accounts with `0.000` variance; zero unposted draft supplier documents in period.
4. **Cash, Banking & Treasury:** Cash and bank subledger balances reconcile to Cash/Bank GL accounts with `0.000` variance; zero unposted treasury drafts or blocking pending clearing items in period.
5. **Inventory & Warehousing:** Perpetual inventory subledger valuation reconciles to Inventory Asset GL control accounts with `0.000` variance; zero unposted draft stock movements in period.
6. **Fixed Assets:** Period batch depreciation run (`FAD`) is posted for the period (or explicitly verified that zero eligible depreciable assets exist), and asset register Cost, Accumulated Depreciation, and Net Book Value reconcile to Fixed Assets GL control accounts with `0.000` variance.
7. **Jordan Tax / VAT-GST Engine:** Tax ledger balances reconcile to tax control GL accounts with `0.000` variance; zero unposted draft tax documents in period.
8. **Jordan E-Invoicing (JoFotara):** Zero unsubmitted or failed mandatory e-invoice queue items for the closing period whenever e-invoicing enforcement is active.

### Resolution of persistence, immutability and reversal invariants

1. **Sidecar persistence (zero `AddColumn` on `FiscalYear` / `AccountingPeriod` and all pre-existing tables):**
   - Period and Year-End Closing persistence MUST NOT execute `AddColumn` or alter `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.Account`, or any other pre-existing table.
   - All closing checklists, period close runs, fiscal year close runs, and opening balance snapshots reside in 5 dedicated sidecar tables in the `acct` schema linked via composite `(CompanyId, TargetId)` tenant-safe foreign keys.
2. **SQL Server immutability triggers (`51020`–`51021`):**
   - Dedicated SQL Server storage-engine `UPDATE`/`DELETE` immutability triggers raising errors `51020`–`51021` protect append-only closing run records and immutable Opening Balance Snapshots (`acct.FiscalYearOpeningBalanceSnapshot` and `acct.FiscalYearOpeningBalanceSnapshotLine`) while leaving all existing `acct` triggers (`51002`–`51019`) completely untouched.
3. **Reversal guard (`rejectYearEndCloseLinkedSource`):**
   - `FinancialReversalPersistence` enforces `rejectYearEndCloseLinkedSource`, rejecting direct generic journal reversal of any `YEC` journal entry so fiscal year close status, Retained Earnings, and Opening Balance Snapshots can never diverge. Reversal of a `YEC` journal occurs exclusively through the governed LIFO Fiscal Year Reopen command.
4. **Lockstep extension of `FinancialDocumentType`, `JournalType`, and `LedgerReportingService.SourceType`:**
   - `FinancialDocumentType.YearEndClose = 19` and `JournalType.YearEndClose = 19` (`"YEC"`) are added in lockstep with SQL Server `CK_DocumentSequence_Type`, `CK_JournalEntry_Type`, and `LedgerReportingService.SourceType`.

### Compliance boundary

Technical implementation of Period and Year-End Closing controls, continuous-ledger rollover, cross-module close gates, and SHA-256 Opening Balance Snapshots establishes **IFRS-readiness closing controls**. It makes **no final IFRS legal-compliance, statutory audit certification, or Jordan market-ready compliance claim** until formal external professional review gates (`PR-IFRS` and `PR-MARKET`) are completed and signed off.

## Consequences

- Trial Balance and General Ledger opening balances in `EfPostedJournalReadStore` roll forward continuously across fiscal years with zero double-counting of Balance Sheet accounts and zero disruption to AR/AP, Treasury, Inventory, and Fixed Assets subledger reconciliations.
- Zero-P&L years (`ClosingJournalEntryId = NULL`) and Break-Even years (`NetIncome == 0.000`, omitting zero Retained Earnings line) close cleanly without violating `CK_JournalEntry_PostedBalance`.
- Every fiscal year rollover produces an immutable, SHA-256-sealed `acct.FiscalYearOpeningBalanceSnapshot` ready for audit inspection and downstream Financial Statements (`ERP-005`).
- Pre-existing `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, and subledger tables—along with SQL triggers `51002`–`51019`—remain completely unmodified.
- Strict LIFO reopen ordering, `WorkflowApprovalGate` maker/checker authorization, SQL triggers `51020`–`51021`, and `rejectYearEndCloseLinkedSource` prevent out-of-order or unauthorized reopening and history tampering.
- **Local Windows 11 x64 LAN deployment constraints:** All closing orchestration, cross-module reconciliation queries, 5 sidecar tables, composite tenant-safe foreign keys, SQL Server immutability triggers (`51020`–`51021`), SHA-256 snapshot sealing, and API/Desktop workflows operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express (ADR-004). No cloud services, external schedulers, or Windows Server-only components are required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients execute period checklists, reconciliation gate checks, soft/hard close, year-end close, reopen requests, and opening-balance snapshot inspection exclusively through `/api/v1/closing/*` REST endpoints.
- **ADR-004 (SQL Server 2025 Express):** All 5 sidecar `acct` closing tables, composite `(CompanyId, TargetId)` foreign keys, CHECK constraints, and triggers `51020`–`51021` run natively on SQL Server 2025 Express on Windows 11 x64.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** Year-End Close (`YEC`) posts exclusively through the central financial posting boundary; Balance Sheet accounts roll forward naturally from posted `acct.JournalEntryLine` truth.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Append-only closing sidecar tables, SQL triggers `51020`–`51021`, `rejectYearEndCloseLinkedSource`, and strict LIFO reopen preserve end-to-end immutability without altering triggers `51002`–`51019`.
- **ADR-008 (Server-side numbering):** Year-End Close allocates sequential numbers server-side using the `<= 3`-character ASCII prefix `YEC` (`19`).
- **ADR-010 (Policy authorization):** Closing actions are gated by granular `Closing.*` permissions with maker/checker separation for reopen approvals.
- **ADR-011 & ADR-025 (Decimal precision & FX):** All P&L closing totals, Retained Earnings transfers, reconciliation variances, and Opening Balance Snapshot lines use `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`); floating-point arithmetic is prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Governed closing and reopen commands enforce idempotent execution, full audit trails, and permanent retention of posted closing journals and snapshots.
- **ADR-017 (Responsibility-based naming):** All domain types, sidecar tables, API routes, permissions, and permanent documentation use responsibility-based domain names without stage or phase identifiers.
- **ADR-021 (Regulated rules & professional review):** Closing controls remain strictly bounded as IFRS-readiness controls pending formal `PR-IFRS` and `PR-MARKET` sign-off.
- **ADR-023 & ADR-031 (Document evidence & privacy):** Closing evidence attachments and operator/approver identities respect hash-verified Document Management and `[privacy]` retention and legal-hold controls.
- **ADR-030 (Approval workflow):** Reopening a Hard Closed (`Locked`) period or a `Closed` fiscal year delegates maker/checker approval to `WorkflowApprovalGate` with 8-byte `RowVersion` payload binding and centralized `BIN2` constants.
- **ADR-033 (Maintenance Mode):** All mutating `/api/v1/closing/*` endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
