# Financial statements derivation, continuous-ledger reconciliation and immutable output lineage

- **ID:** ADR-041
- **Status:** Accepted

## Context

Financial Statements (`ERP-005`) delivers the four core IFRS-structured financial statements—Statement of Financial Position (**SOFP**), Statement of Profit or Loss and Other Comprehensive Income (**SOPL/OCI**), Statement of Changes in Equity (**SOCE**), and Indirect Statement of Cash Flows (**IAS 7**)—together with comparative variance analysis, five-dimension organizational slicing (`ERP-011`), transaction-level drill-down lineage, immutable published statement packages, and bilingual print/PDF output. Its closure guarantee is that every financial statement reconciles mathematically to the Trial Balance and governed report mappings with **zero unexplained difference (`0.000`)**, without introducing a competing ledger or client-side accounting calculations.

LedgerFlow already provides the accounting, continuous-ledger reporting, closing, IFRS readiness, organizational dimension, document-evidence, output rendering, privacy, immutability, and operational foundations that Financial Statements must consume rather than duplicate (ADR-003, ADR-004, ADR-005, ADR-007, ADR-010, ADR-011, ADR-012, ADR-013, ADR-014, ADR-017, ADR-019, ADR-020, ADR-021, ADR-023, ADR-024, ADR-025, ADR-028, ADR-029, ADR-030, ADR-031, ADR-032, ADR-033, ADR-036, ADR-039, ADR-040):

- **Core Accounting & General Ledger (`acct`)** owns `acct.Account` (`AccountClass`: `Asset = 1`, `Liability = 2`, `Equity = 3`, `Revenue = 4`, `Expense = 5`, plus `IsCashAccount` and `IsBankAccount` flags), `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, and SQL Server storage-engine immutability triggers (`51002`–`51024`).
- **Continuous-Ledger Reporting (`EfPostedJournalReadStore`)** evaluates posted ledger truth across `Status IN (Posted, Reversed)` journals, carrying Balance Sheet balances continuously across fiscal boundaries without synthetic opening-balance journals.
- **Period and Year-End Closing (ADR-039)** posts `JournalType.YearEndClose (19)` (`YEC`) to zero out Profit & Loss accounts into Retained Earnings, seals immutable SHA-256 `acct.FiscalYearOpeningBalanceSnapshot` records, and reverses `YEC` entries via `JournalType.Reversal (5)` (`ReversalOfJournalEntryId -> YEC`) upon workflow-governed LIFO Fiscal Year Reopen.
- **IFRS Accounting Readiness (ADR-040)** governs versioned, workflow-approved `acct.ReportMappingVersion`, bilingual `acct.ReportMappingLine` hierarchies, anti-double-counting `acct.ReportAccountMapping` linkages (`UX_ReportAccountMapping_Company_Version_Account`), completeness gates, and the fail-closed `PR-IFRS` / `PR-MARKET` activation boundary.
- **Organizational Dimensions (ADR-029)** stores five typed dimension columns (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId`) on `acct.JournalEntryLine`.
- **Output Rendering & PDF Export (ADR-028)** establishes WPF `FixedDocument` plus the project-owned deterministic raster PDF writer as the sole presentation and PDF output pipeline without third-party PDF packages.
- **Transport Security & Maintenance Mode (ADR-033)** enforces fail-closed write blocking (`FinancialWriteMetadata.Instance`) during maintenance windows.

Deriving financial statements from ad-hoc account groupings, materialized shadow balances, or client-side aggregation would risk silent reconciliation drift against the Trial Balance. Furthermore, on a continuous ledger where fiscal years may be open, interim, closed, reopened, or unclosed across multiple consecutive years, naive aggregation breaks down in three well-known failure modes:

1. **Unclosed earnings mismatch:** Summing only mapped `Equity` accounts on an open or multi-year unclosed ledger omits unclosed `Revenue` and `Expense` balances, causing `Assets != Liabilities + Equity`.
2. **Orphaned reversal of Year-End Close:** When a closed fiscal year is reopened via governed LIFO reopen (ADR-039), the original `JournalType.YearEndClose (19)` journal transitions to `Status = Reversed` and a new `JournalType.Reversal (5)` journal pointing to it via `ReversalOfJournalEntryId` is posted. Excluding only `JournalType.YearEndClose (19)` while keeping `Status IN (Posted, Reversed)` parity would leave the `Reversal (5)` entry in P&L, SOCE, and Cash Flow queries—corrupting Net Income and Equity movements.
3. **Indirect Cash Flow plugs or double-counted cash:** Overlapping account mappings, unmapped non-cash Balance Sheet accounts, or double-counting accounts flagged as both `IsCashAccount` and `IsBankAccount` break `OpeningCash + NetChange == ClosingCash` and tempt implementations into inserting unexplained "plug" lines.

## Decision

Financial Statements (`ERP-005`) is implemented as a dedicated derivation, reconciliation, and immutable publication domain (`LedgerFlow.Domain.FinancialStatements` and its persistence, application, API, and Desktop adapters) operating strictly over posted ledger truth, governed IFRS report mappings, and closing snapshots.

### Zero-competing-ledger derivation

1. **Single source of accounting truth:**
   - SOFP, SOPL/OCI, SOCE, and the Indirect Cash Flow Statement are derived exclusively from posted `acct.JournalEntryLine` rows joined with a governed, approved `acct.ReportMappingVersion` (`acct.ReportMappingLine` + `acct.ReportAccountMapping`, ADR-040) and reconciled against `acct.FiscalYearOpeningBalanceSnapshot` (ADR-039) for closed fiscal boundaries.
   - Financial Statements MUST NEVER maintain a competing summary ledger, writable balance cache, or client-side financial calculation path.
2. **Completeness gate enforcement:**
   - Statement generation validates that every active posting `acct.Account` carrying a non-zero balance or posted activity in the requested window is mapped under the resolved `ReportMappingVersion` (enforcing `UX_ReportAccountMapping_Company_Version_Account` uniqueness). Unmapped active accounts fail closed with explicit account diagnostics rather than silently dropping balances.

### Reversed Year-End Close Exclusion Rule

To preserve exact mathematical parity across open, closed, and reopened fiscal years while maintaining `Status IN (Posted, Reversed)` parity with `EfPostedJournalReadStore`:

- **Mandatory dual exclusion:** SOPL/OCI, SOCE other-equity movements, and Indirect Cash Flow non-cash period deltas MUST exclude **BOTH**:
  1. `JournalType.YearEndClose (19)` (`YEC`), **AND**
  2. Any `JournalType.Reversal (5)` journal whose `ReversalOfJournalEntryId` references a `JournalType.YearEndClose (19)` journal (`RX(YEC)`).
- **Rationale:** On a closed fiscal year, excluding `YEC (19)` prevents P&L zeroing entries from erasing fiscal-year Revenue and Expense activity or distorting Retained Earnings movements. On a reopened fiscal year, `YEC (19)` remains `Status = Reversed` and its offsetting `RX(YEC)` entry is `Status = Posted`; excluding both `YEC (19)` and `RX(YEC)` guarantees that the net closing-and-reopen pair contributes exact `0.000` to SOPL, SOCE other-equity movements, and Cash Flow deltas without breaking `Status IN (Posted, Reversed)` parity for all operational reversals.

### Continuous-Ledger Zero-Difference Algebraic Identities

All monetary derivation uses `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`, ADR-011) and must satisfy three exact, zero-difference (`0.000`) algebraic identities:

1. **Statement of Financial Position (SOFP) Identity:**
   - For any reporting window `[fromDate, toDate]`:
     - `TotalEquity = MappedEquity(<= toDate) + PriorUnclosedEarnings(< fromDate) + CurrentPeriodUnclosedEarnings(fromDate..toDate)`
   - Because `MappedEquity(<= toDate)` includes any Retained Earnings transfers already posted by `YEC (19)` journals for closed prior years, while `PriorUnclosedEarnings(< fromDate)` and `CurrentPeriodUnclosedEarnings(fromDate..toDate)` capture net unclosed `Revenue - Expense` balances (including `YEC` / `RX(YEC)` netting on cumulative P&L accounts), the accounting equation:
     - `Assets == Liabilities + TotalEquity` (exact `0.000` difference)
     holds unconditionally on **open**, **closed**, **interim**, and **multi-year unclosed** ledgers.
2. **Statement of Changes in Equity (SOCE) Identity:**
   - Defining `OpeningEquity = MappedEquity(< fromDate) + PriorUnclosedEarnings(< fromDate)` and `NetIncome = SOPL.NetIncome(fromDate..toDate)` (computed with the Reversed Year-End Close Exclusion Rule):
     - `OpeningEquity + NetIncome + OtherEquityMovements(ex-YEC & ex-RX(YEC)) == SOFP.TotalEquity` (exact `0.000` difference).
   - Direct equity transactions (e.g., share capital issuance, dividends declared, statutory reserve allocations) are captured in `OtherEquityMovements(ex-YEC & ex-RX(YEC))`, while `YEC` and `RX(YEC)` Retained Earnings transfers are excluded so Net Income is never double-counted.
3. **Zero-Plug Indirect Cash Flow Statement (`IAS 7`) Identity:**
   - Starting from `SOPL.NetIncome(fromDate..toDate)`, every non-cash Balance Sheet account's period delta over `[fromDate, toDate]` is incorporated according to its exact sign convention:
     - `-ΔAsset` (increase in non-cash asset is a cash outflow; decrease is a cash inflow),
     - `+ΔLiability` (increase in liability is a cash inflow; decrease is a cash outflow),
     - `+ΔEquity_ex_YEC` (non-income equity movements excluding `YEC (19)` and `RX(YEC)`).
   - Non-cash Balance Sheet deltas are partitioned deterministically across Operating, Investing, and Financing cash flow activities by `SectionCode` and `AccountClass`, relying on `UX_ReportAccountMapping_Company_Version_Account` (`(CompanyId, ReportMappingVersionId, AccountId)`) to guarantee that every non-cash Balance Sheet account is assigned to exactly one cash flow section with zero overlap and zero omission.
   - Cash and Cash Equivalents are defined strictly as the deduplicated union of active posting accounts where `(IsCashAccount || IsBankAccount)`, preventing any dual-flagged account from being counted twice.
   - Because every posted journal entry is balanced (`Sum(Debit) == Sum(Credit)`), the sum of `NetIncome` plus all non-cash Balance Sheet deltas equals `ΔCash` identically, guaranteeing:
     - `OpeningCash + NetChange == ClosingCash` (exact `0.000` difference)
     with **zero plug, zero rounding fudge, and zero unexplained reconciliation line**.

### Comparative variance rules and mapping drift disclosure

1. **Deterministic variance computation:**
   - Comparative statements pair the current reporting window against a caller-specified prior comparative window, computing:
     - `AbsoluteVariance = CurrentAmount - PriorAmount` (`decimal(19,3)`),
     - `PercentageVariance = (CurrentAmount - PriorAmount) / Abs(PriorAmount) * 100` when `PriorAmount != 0.000`.
   - **Zero-prior `null` percentage rule:** Whenever `PriorAmount == 0.000`, `PercentageVariance` MUST be `null` (never dividing by zero and never emitting fabricated `0%`, `100%`, `Infinity`, or `NaN` values).
2. **Mapping drift disclosure:**
   - Each reporting period resolves the `ReportMappingVersion` effective for its window (or an explicitly selected approved version for restatement comparison).
   - When comparative periods resolve different `ReportMappingVersion` IDs or exhibit line-level account-assignment differences between current and prior windows, the statement payload and rendered output MUST emit an explicit **Mapping Drift Disclosure** identifying both mapping versions and affected lines rather than silently equating non-identical classifications.

### Five-dimension (`ERP-011`) filtering semantics and `IsDimensionalSubset` warning

- All statement endpoints accept optional filters across the five organizational dimensions (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId` per ADR-029), applied directly to `acct.JournalEntryLine`.
- **SOPL/OCI** slices cleanly by organizational dimensions (with lines carrying null dimension keys reported under **Unassigned** when unfiltered).
- **SOFP and Indirect Cash Flow `IsDimensionalSubset` warning:** Because entity-level Balance Sheet accounts (such as shared bank/cash accounts, tax control accounts, or Retained Earnings) are not guaranteed to carry balanced debits and credits within an individual organizational dimension, any SOFP or Indirect Cash Flow request carrying one or more dimension filters MUST flag `IsDimensionalSubset = true` and emit a prominent structural warning indicating that the output represents a dimensional subset rather than a complete, balanced entity-level statutory statement.

### Drill-down lineage to `acct.JournalEntryLine`

- Every statement line and underlying account row exposes deterministic server-side drill-down endpoints that return the exact contributing `acct.JournalEntry` and `acct.JournalEntryLine` records for the active `(CompanyId, ReportMappingVersionId, LineCode / AccountId, fromDate, toDate, DimensionFilters)` context.
- Drill-down queries apply the exact same `Status IN (Posted, Reversed)` parity and Reversed Year-End Close Exclusion Rule (`YEC (19)` and `RX(YEC)`) used by the parent statement line, guaranteeing that the sum of drilled-down journal lines equals the reported line total with `0.000` difference.

### Immutable published statement packages (2 additive sidecar tables + SQL triggers `51025`–`51026`)

1. **Zero `AddColumn` on pre-existing tables:**
   - Financial Statements persistence MUST NOT execute `AddColumn` or alter `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.ReportMappingVersion`, `acct.FiscalYearOpeningBalanceSnapshot`, `core.Company`, or any other pre-existing table.
   - Published statement snapshots reside in **2 dedicated additive sidecar tables** in the `acct` schema linked via composite `(CompanyId, TargetId)` tenant-safe foreign keys:
     - `acct.FinancialStatementPackage`: immutable header recording `(CompanyId, PackageNumber, StatementSetType, FromDate, ToDate, ComparativeFromDate, ComparativeToDate, ReportMappingVersionId, ComparativeMappingVersionId, MappingDriftDisclosed, DimensionFilterJson, IsDimensionalSubset, OpeningBalanceSnapshotId, ComplianceDisclaimerText, ContentSha256Hash, PublishedByUserId, PublishedAtUtc)`.
     - `acct.FinancialStatementPackageLine`: immutable line snapshot recording `(CompanyId, FinancialStatementPackageId, StatementType, SectionCode, LineCode, DisplayOrder, LabelEn, LabelAr, CurrentAmount, PriorAmount, AbsoluteVariance, PercentageVariance, IsSubtotal, AccountLineageJson)`.
2. **Deterministic SHA-256 package seal:**
   - Publishing a statement package computes a deterministic SHA-256 hash over the canonicalized, line-ordered package payload (`decimal(19,3)` base currency), ensuring tamper-evident audit reproducibility.
3. **SQL Server immutability triggers (`51025`–`51026`):**
   - Two dedicated SQL Server storage-engine `UPDATE`/`DELETE` immutability triggers enforce strict append-only immutability:
     - **Trigger `51025`** protects `acct.FinancialStatementPackage` against any `UPDATE` or `DELETE` after publication.
     - **Trigger `51026`** protects `acct.FinancialStatementPackageLine` against any `UPDATE` or `DELETE` after publication.
   - All pre-existing SQL Server immutability triggers (`51002`–`51024`) remain completely unmodified.

### Output rendering (`FixedDocument` + raster PDF per ADR-028) and mandatory compliance disclaimer

1. **Single presentation & PDF pipeline:**
   - Statement preview, printing, and PDF export consume the exact server-approved live statement DTO or immutable `acct.FinancialStatementPackage` snapshot through LedgerFlow's established `PrintLayoutDocument -> FixedDocumentRenderer -> deterministic raster PDF writer` pipeline (ADR-028).
   - No third-party PDF libraries are added, bilingual English/Arabic rendering follows WPF's validated text-shaping path, and the Desktop client never recalculates statement totals or variances.
2. **Mandatory `PR-IFRS` / `PR-MARKET` disclaimer:**
   - Every API response, WPF workspace view, immutable `acct.FinancialStatementPackage`, printed document, and exported PDF MUST display the mandatory compliance-boundary disclaimer stating that LedgerFlow provides **IFRS-readiness financial statement derivation and governance controls** and does **not** constitute an **"IFRS compliant"**, **"IFRS certified"**, or statutory audited statement claim unless formal external professional review checkpoints **`PR-IFRS`** and **`PR-MARKET`** have been completed and signed off (ADR-021, ADR-040).

## Consequences

- SOFP, SOPL/OCI, SOCE, and Indirect Cash Flow statements reconcile mathematically to Trial Balance truth and governed IFRS report mappings with exact `0.000` unexplained difference across open, closed, interim, reopened, and multi-year unclosed ledgers.
- Excluding both `JournalType.YearEndClose (19)` and `Reversal (5)` entries pointing to `YEC (19)` eliminates reopened-year corruption while preserving `Status IN (Posted, Reversed)` parity for all operational journals.
- Indirect Cash Flow (`IAS 7`) reconciles `OpeningCash + NetChange == ClosingCash` strictly from `NetIncome` and mapped non-cash Balance Sheet deltas with zero plug lines and deduplicated cash/bank accounts.
- Comparative analysis handles zero prior balances cleanly (`PercentageVariance = null`) and discloses mapping version drift transparently.
- Dimensional filtering (`ERP-011`) supports operational slicing on SOPL/OCI while explicitly flagging `IsDimensionalSubset = true` on filtered SOFP and Cash Flow outputs.
- Published statement packages are permanently preserved in 2 additive sidecar tables protected by SHA-256 hashes and SQL Server immutability triggers (`51025`–`51026`), with zero schema changes to pre-existing tables.
- **Local Windows 11 x64 LAN deployment constraints:** All statement derivation queries, algebraic reconciliation checks, drill-down lineage queries, 2 sidecar package tables, composite tenant-safe foreign keys, SQL Server immutability triggers (`51025`–`51026`), SHA-256 package sealing, API endpoints, and WPF `FixedDocument` + raster PDF rendering (ADR-028) operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express (ADR-004). No cloud services, external reporting engines, third-party PDF packages, or Windows Server-only components are required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients query live statements, drill-down lineage, and publish or retrieve immutable statement packages exclusively through `/api/v1/financial-statements/*` REST endpoints.
- **ADR-004 (SQL Server 2025 Express):** Both sidecar `acct` package tables, composite `(CompanyId, TargetId)` foreign keys, CHECK constraints, and triggers `51025`–`51026` run natively on SQL Server 2025 Express on Windows 11 x64.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** Financial Statements is a pure read-and-snapshot derivation consumer over posted `acct.JournalEntryLine` truth; it never posts synthetic journals or introduces a competing ledger.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Published packages and lines are strictly append-only under SQL triggers `51025`–`51026`, leaving triggers `51002`–`51024` completely unmodified.
- **ADR-010 (Policy authorization):** All statement viewing, drill-down, export, and package publication operations are gated by granular `FinancialStatements.*` company-scoped permissions.
- **ADR-011 & ADR-025 (Decimal precision & FX):** All statement amounts, algebraic reconciliations, and comparative variances use `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`); floating-point arithmetic is prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Statement package publication enforces idempotent command execution, full audit attribution, and permanent retention of published packages.
- **ADR-017 (Responsibility-based naming):** All domain types, sidecar tables, API routes, permissions, and permanent documentation use responsibility-based domain names without stage or phase identifiers.
- **ADR-021 & ADR-040 (Regulated rules & IFRS readiness governance):** Statements consume workflow-approved `ReportMappingVersion` taxonomies (`UX_ReportAccountMapping_Company_Version_Account`) and enforce the mandatory `PR-IFRS` / `PR-MARKET` compliance disclaimer.
- **ADR-023 & ADR-031 (Document evidence & privacy):** Published package exports integrate with hash-verified evidence workflows, and publisher/operator identities respect `[privacy]` governance and legal-hold controls.
- **ADR-024 (Bilingual localization):** Statement line labels, comparative headers, mapping drift notices, `IsDimensionalSubset` warnings, disclaimers, and WPF print/PDF layouts support English and Arabic natively.
- **ADR-028 (PDF export renderer):** Print preview and PDF export use the existing WPF `FixedDocument` + project-owned deterministic raster PDF writer with zero third-party PDF packages and zero client-side recalculation.
- **ADR-029 (Organizational dimensions):** Five-dimension filtering (`Branch`, `CostCenter`, `Department`, `ProfitCenter`, `Project`) queries `acct.JournalEntryLine` directly and enforces `IsDimensionalSubset` disclosure on filtered SOFP and Cash Flow outputs.
- **ADR-033 (Maintenance Mode):** All mutating `/api/v1/financial-statements/*` endpoints (such as publishing an immutable statement package) attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
- **ADR-039 (Period & Year-End Closing):** Statements reconcile closed fiscal boundaries against `acct.FiscalYearOpeningBalanceSnapshot` and enforce the Reversed Year-End Close Exclusion Rule (`YEC (19)` + `RX(YEC)`) across closed and reopened years.
