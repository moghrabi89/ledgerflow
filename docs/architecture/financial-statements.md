# Financial Statements — architecture and reconciliation invariants

Requirement: `ERP-005` Financial Statements. Closure condition: Statement of Financial Position (**SOFP**), Statement of Profit or Loss and Other Comprehensive Income (**SOPL/OCI**), Statement of Changes in Equity (**SOCE**), and Indirect Statement of Cash Flows (**IAS 7**) are derived strictly from posted `acct.JournalEntryLine` truth, governed `ReportMappingVersion` taxonomies (`ERP-015`, ADR-040), and `FiscalYearOpeningBalanceSnapshot` rollover artifacts (`ERP-006`, ADR-039), reconciling mathematically to the Trial Balance with **zero unexplained difference (`0.000`)**; comparative variances, mapping drift disclosures, five-dimension slicing (`ERP-011`), transaction-level drill-down lineage, immutable published statement packages, bilingual `FixedDocument` + raster PDF output (ADR-028), and the mandatory `PR-IFRS` / `PR-MARKET` disclaimer operate end-to-end on the local Windows 11 x64 LAN baseline.

Decision authority: ADR-041, within ADR-003 (API-mediated access), ADR-004 (SQL Server 2025 Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-010 (local auth & policy authorization), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-020 (central financial posting), ADR-021 (effective-dated regulatory rules), ADR-023 (document evidence integrity), ADR-024 (bilingual localization), ADR-025 (currency precision & FX), ADR-028 (PDF export renderer), ADR-029 (organizational dimensions), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), ADR-036 (cash & treasury), ADR-039 (period and year-end closing), and ADR-040 (IFRS accounting readiness and report-mapping governance).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Posted ledger truth & continuous rollover | `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.Account` (`AccountClass`, `IsCashAccount`, `IsBankAccount`), `EfPostedJournalReadStore` (`Status IN (Posted, Reversed)`) | Single source of truth for all statement balances, period movements, cash/bank classification, and transaction drill-down lineage |
| Governed statement taxonomy & uniqueness | `acct.ReportMappingVersion`, `acct.ReportMappingLine`, `acct.ReportAccountMapping` (`UX_ReportAccountMapping_Company_Version_Account`, ADR-040) | Provides bilingual statement hierarchy, guarantees every posting account maps to at most one line per version, and partitions non-cash BS accounts cleanly for Indirect Cash Flow |
| Year-end closing & opening balance snapshots | `JournalType.YearEndClose (19)`, `JournalType.Reversal (5)`, `acct.FiscalYearOpeningBalanceSnapshot` (ADR-039) | Anchors closed-year rollover verification and defines the Reversed Year-End Close Exclusion Rule (`YEC (19)` + `RX(YEC)`) |
| Five-dimension organizational slicing | `BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId` on `acct.JournalEntryLine` (`ERP-011`, ADR-029) | Enables dimensional slicing on SOPL/OCI and triggers explicit `IsDimensionalSubset` disclosure on filtered SOFP and Cash Flow statements |
| Bilingual print & deterministic PDF output | `PrintLayoutDocument` -> `FixedDocumentRenderer` -> project-owned raster PDF writer (ADR-028) | Renders preview, print, and raster PDF output directly from server-approved immutable models without third-party PDF libraries or client-side recalculation |
| SQL storage-engine immutability | Existing SQL triggers `51002`–`51024` (ADR-032, ADR-039, ADR-040) | Preserved completely unmodified; complemented by triggers `51025`–`51026` on published statement package sidecar tables |
| Maintenance Mode write protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` (ADR-033) | Fails closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) on mutating `/api/v1/financial-statements/*` package publication endpoints |

## Domain algebraic invariants and derivation rules

All statement derivation runs server-side in `decimal(19,3)` base currency using `CurrencyMath` (`MidpointRounding.ToEven`, ADR-011) with zero competing summary ledger.

### Reversed Year-End Close Exclusion Rule

To preserve exact `Status IN (Posted, Reversed)` parity with `EfPostedJournalReadStore` across open, closed, and reopened fiscal years:

- **SOPL/OCI**, **SOCE other-equity movements**, and **Indirect Cash Flow non-cash period deltas** MUST exclude **BOTH**:
  1. `JournalType.YearEndClose (19)` (`YEC`), **AND**
  2. Any `JournalType.Reversal (5)` journal whose `ReversalOfJournalEntryId` points to a `JournalType.YearEndClose (19)` journal (`RX(YEC)`).
- Operational reversals (`JournalType.Reversal (5)` pointing to non-`YEC` journals) remain included under `Status IN (Posted, Reversed)` parity so reversed operational transactions net naturally to `0.000`.

### Continuous-Ledger Zero-Difference Algebraic Identities

| Statement | Algebraic Identity | Zero-Difference Guarantee |
|---|---|---|
| **SOFP** (Balance Sheet) | `TotalEquity = MappedEquity(<= toDate) + PriorUnclosedEarnings(< fromDate) + CurrentPeriodUnclosedEarnings(fromDate..toDate)` | `Assets == Liabilities + TotalEquity` (`0.000` difference) on open, closed, interim, and multi-year unclosed ledgers |
| **SOCE** (Changes in Equity) | `OpeningEquity = MappedEquity(< fromDate) + PriorUnclosedEarnings(< fromDate)`<br>`ClosingEquity = OpeningEquity + NetIncome + OtherEquityMovements(ex-YEC & ex-RX(YEC))` | `SOCE.ClosingEquity == SOFP.TotalEquity` (`0.000` difference) |
| **Indirect Cash Flow** (`IAS 7`) | `NetChange = SOPL.NetIncome + Sum(-ΔNonCashAsset) + Sum(+ΔLiability) + Sum(+ΔEquity_ex_YEC)`<br>`Cash = Deduplicated(IsCashAccount \|\| IsBankAccount)` | `OpeningCash + NetChange == ClosingCash` (`0.000` difference) with **zero plug lines** |

- **Zero-Plug Cash Flow partitioning:** Non-cash Balance Sheet period deltas are partitioned across Operating, Investing, and Financing activities by `SectionCode` and `AccountClass`. Because `UX_ReportAccountMapping_Company_Version_Account` guarantees that every active posting account maps to at most one line in a `ReportMappingVersion`, no Balance Sheet delta can be double-counted or omitted.
- **Completeness fail-closed guard:** If any active posting account with a non-zero balance or posted activity in the reporting window lacks a mapping in the resolved `ReportMappingVersion`, statement derivation fails closed with explicit unmapped-account diagnostics.

### Comparative variances, mapping drift, dimensions, and drill-down

1. **Comparative variance rules:**
   - `AbsoluteVariance = CurrentAmount - PriorAmount` (`decimal(19,3)`).
   - `PercentageVariance = (CurrentAmount - PriorAmount) / Abs(PriorAmount) * 100` when `PriorAmount != 0.000`, and strictly **`null`** when `PriorAmount == 0.000` (no divide-by-zero, `Infinity`, `NaN`, or synthetic `0%`/`100%`).
   - **Mapping drift disclosure:** Whenever current and comparative periods resolve different `ReportMappingVersion` IDs or differing line-to-account structures, the response and rendered statement emit an explicit Mapping Drift Disclosure naming both versions and affected lines.
2. **Five-dimension (`ERP-011`) filtering & `IsDimensionalSubset` warning:**
   - Optional filters on `BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, and `ProjectId` slice `acct.JournalEntryLine` directly.
   - Filtered **SOFP** and **Indirect Cash Flow** outputs set `IsDimensionalSubset = true` and attach a prominent disclosure warning explaining that entity-level balance sheet and cash accounts may not balance within a single dimensional slice.
3. **Drill-down lineage to `acct.JournalEntryLine`:**
   - Every statement line and account subtotal supports server-side drill-down directly to the contributing `acct.JournalEntry` and `acct.JournalEntryLine` rows using the exact same date window, dimension filters, `Status IN (Posted, Reversed)` parity, and `YEC` / `RX(YEC)` exclusion rules, reconciling to the line amount with `0.000` variance.

## Persistence schema (2 additive sidecar tables + SQL triggers `51025`–`51026`)

To preserve strict schema isolation (ADR-041), **zero `AddColumn` migrations** are permitted on `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.ReportMappingVersion`, `acct.FiscalYearOpeningBalanceSnapshot`, `core.Company`, or any other pre-existing table. Immutable published statement packages reside in **2 dedicated additive sidecar tables** in the `acct` schema with composite `(CompanyId, TargetId)` tenant-safe foreign keys:

| # | Sidecar Table (`acct` schema) | Responsibility | Key Constraints & Immutability |
|---|---|---|---|
| 1 | `acct.FinancialStatementPackage` | Immutable published statement package header storing `(CompanyId, PackageNumber, StatementSetType, FromDate, ToDate, ComparativeFromDate, ComparativeToDate, ReportMappingVersionId, ComparativeMappingVersionId, MappingDriftDisclosed, DimensionFilterJson, IsDimensionalSubset, OpeningBalanceSnapshotId, ComplianceDisclaimerText, ContentSha256Hash, PublishedByUserId, PublishedAtUtc)` | Composite FKs to `core.Company`, `acct.ReportMappingVersion`, and optional `acct.FiscalYearOpeningBalanceSnapshot`; unique `(CompanyId, PackageNumber)`; strictly append-only (`UPDATE`/`DELETE` blocked) under **SQL Trigger `51025`** |
| 2 | `acct.FinancialStatementPackageLine` | Immutable per-line snapshot of published SOFP, SOPL/OCI, SOCE, and Indirect Cash Flow lines storing `(CompanyId, FinancialStatementPackageId, StatementType, SectionCode, LineCode, DisplayOrder, LabelEn, LabelAr, CurrentAmount, PriorAmount, AbsoluteVariance, PercentageVariance, IsSubtotal, AccountLineageJson)` | Composite FK to `acct.FinancialStatementPackage`; unique `(CompanyId, FinancialStatementPackageId, StatementType, LineCode)`; strictly append-only (`UPDATE`/`DELETE` blocked) under **SQL Trigger `51026`** |

### SQL Server immutability triggers (`51025`–`51026`)

- **Trigger `51025` (`acct.FinancialStatementPackage`):** Rejects any `UPDATE` or `DELETE` on published statement package headers.
- **Trigger `51026` (`acct.FinancialStatementPackageLine`):** Rejects any `UPDATE` or `DELETE` on published statement package lines.
- All pre-existing SQL Server immutability triggers (`51002`–`51024`) remain completely untouched.

## API endpoints (`/api/v1/financial-statements/*`) and permissions (`FinancialStatements.*`)

All endpoints enforce company-scoped authorization (ADR-010) and attach the mandatory `PR-IFRS` / `PR-MARKET` compliance disclaimer. Mutating endpoints attach `FinancialWriteMetadata.Instance` (returning HTTP `503` `MAINTENANCE_MODE_ACTIVE` during Maintenance Mode per ADR-033) and enforce idempotency keys (ADR-013):

| Endpoint | Method | Permission | Purpose |
|---|---|---|---|
| `/api/v1/financial-statements/sofp` | `GET` | `FinancialStatements.Read` | Computes live SOFP (with optional comparative window, 5-dimension filters + `IsDimensionalSubset` warning, mapping drift disclosure, and zero-difference balance check) |
| `/api/v1/financial-statements/sopl` | `GET` | `FinancialStatements.Read` | Computes live SOPL/OCI (applying Reversed Year-End Close Exclusion Rule, comparative variance with zero-prior `null` percentage, and 5-dimension filters) |
| `/api/v1/financial-statements/soce` | `GET` | `FinancialStatements.Read` | Computes live SOCE reconciling `OpeningEquity + NetIncome + OtherEquityMovements(ex-YEC & ex-RX(YEC)) == SOFP.TotalEquity` |
| `/api/v1/financial-statements/cash-flow` | `GET` | `FinancialStatements.Read` | Computes live Zero-Plug Indirect Cash Flow (`IAS 7`) reconciling `OpeningCash + NetChange == ClosingCash` with deduplicated `(IsCashAccount \|\| IsBankAccount)` |
| `/api/v1/financial-statements/drilldown` | `GET` | `FinancialStatements.Read` | Returns contributing `acct.JournalEntry` / `acct.JournalEntryLine` lineage for any statement line or account under identical filter and `YEC`/`RX(YEC)` exclusion rules |
| `/api/v1/financial-statements/packages` | `GET` / `POST` | `FinancialStatements.Read` / `FinancialStatements.Publish` | Lists published statement packages or seals and publishes an immutable SHA-256 `acct.FinancialStatementPackage` snapshot (`FinancialWriteMetadata.Instance`) |
| `/api/v1/financial-statements/packages/{packageId}` | `GET` | `FinancialStatements.Read` | Retrieves an immutable published statement package and its lines with SHA-256 integrity metadata |

## WPF Desktop workspace and print/PDF output pipeline

The Desktop Financial Statements workspace communicates exclusively through `/api/v1/financial-statements/*` over the API boundary (ADR-003) and provides bilingual (English/Arabic, ADR-024) interactive analysis and output:

- **Statement Workbench (SOFP, SOPL/OCI, SOCE, Indirect Cash Flow):** Lets authorized users select fiscal periods or custom date windows, comparative periods, approved `ReportMappingVersion` snapshots, and five-dimension filters (`ERP-011`). Displays real-time reconciliation badges (`0.000` variance), mapping drift disclosures, `IsDimensionalSubset` warning banners on filtered SOFP/Cash Flow views, and the mandatory `PR-IFRS` / `PR-MARKET` disclaimer banner.
- **Interactive Drill-Down Drawer:** Clicking any statement line or account subtotal invokes `/api/v1/financial-statements/drilldown` to inspect the exact underlying `acct.JournalEntryLine` rows and navigate to the source journal voucher.
- **Published Packages Archive:** Allows authorized users (`FinancialStatements.Publish`) to publish immutable statement packages and browse historical SHA-256-sealed snapshots.
- **Print & Raster PDF Pipeline (ADR-028):**
  ```text
  server-approved live statement DTO or immutable acct.FinancialStatementPackage
  -> statement template adapter
  -> PrintLayoutDocument
  -> FixedDocumentRenderer (WPF bilingual English/Arabic shaping)
  -> exact FixedPage visuals
  -> project-owned deterministic raster PDF writer (atomic temp-file swap)
  ```
  No third-party PDF packages are used, and the Desktop client performs zero accounting recalculation.

## Mandatory verification matrix (acceptance tests)

Every implementation and closure gate for Financial Statements (`ERP-005`) must verify all mandatory acceptance scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Mandatory Acceptance Test | Expected Verified Behavior |
|---|---|---|
| 1 | **SOFP continuous-ledger zero-difference identity across all ledger states** | `Assets == Liabilities + TotalEquity` (`0.000` difference) where `TotalEquity = MappedEquity(<= toDate) + PriorUnclosedEarnings(< fromDate) + CurrentPeriodUnclosedEarnings(fromDate..toDate)` holds on open, closed, interim, and multi-year unclosed ledgers; unmapped active posting accounts fail closed. |
| 2 | **Reversed Year-End Close Exclusion Rule (`YEC (19)` + `RX(YEC)`)** | Closing a fiscal year (`YEC (19)`) and subsequently reopening it via governed LIFO reopen (`JournalType.Reversal (5)` with `ReversalOfJournalEntryId -> YEC`) produces identical SOPL Net Income, SOCE other-equity movements, and Cash Flow deltas while preserving `Status IN (Posted, Reversed)` parity for operational reversals. |
| 3 | **SOCE exact reconciliation to SOFP** | `OpeningEquity + NetIncome + OtherEquityMovements(ex-YEC & ex-RX(YEC)) == SOFP.TotalEquity` (`0.000` difference) across direct equity postings, closed years, and reopened years. |
| 4 | **Zero-Plug Indirect Cash Flow (`IAS 7`) & cash/bank deduplication** | `OpeningCash + NetChange == ClosingCash` (`0.000` difference) derived strictly from `SOPL.NetIncome` + mapped non-cash BS deltas (`-ΔAsset`, `+ΔLiability`, `+ΔEquity_ex_YEC`) partitioned by `SectionCode`/`AccountClass` under `UX_ReportAccountMapping_Company_Version_Account`, with accounts flagged as both `IsCashAccount` and `IsBankAccount` counted exactly once and zero plug lines. |
| 5 | **Comparative variances (zero-prior `null` %) & mapping drift disclosure** | Comparative periods compute `decimal(19,3)` variances accurately, return `PercentageVariance = null` whenever `PriorAmount == 0.000`, and emit an explicit Mapping Drift Disclosure when comparative periods resolve different `ReportMappingVersion` IDs. |
| 6 | **Five-dimension (`ERP-011`) filtering, `IsDimensionalSubset` warning & `JournalEntryLine` drill-down** | Dimension-filtered SOPL slices accurately by `Branch`, `CostCenter`, `Department`, `ProfitCenter`, and `Project`; dimension-filtered SOFP and Cash Flow set `IsDimensionalSubset = true` with explicit warning; and drill-down rows sum to the parent statement line with `0.000` difference. |
| 7 | **Immutable packages (`51025`–`51026`), zero `AddColumn`, Maintenance Mode, `FixedDocument`/PDF & `PR-IFRS` disclaimer** | Schema verification confirms zero `AddColumn` on all pre-existing tables; SQL `UPDATE`/`DELETE` on `acct.FinancialStatementPackage` and `acct.FinancialStatementPackageLine` fails with SQL errors `51025`–`51026` (triggers `51002`–`51024` intact); mutating package publication returns HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode; bilingual `FixedDocument` + raster PDF export succeeds without client recalculation; and all responses, packages, and PDFs include the mandatory `PR-IFRS` / `PR-MARKET` disclaimer. |

## Compliance boundaries and local LAN constraints

- **Mandatory `PR-IFRS` / `PR-MARKET` claim boundary (ADR-021, ADR-040):** Technical implementation of Financial Statements derivation, zero-difference reconciliation, immutable statement packages, and bilingual output establishes **IFRS-readiness financial reporting controls** only. Every statement payload, published package, printed sheet, and PDF export MUST carry the explicit disclaimer that no **"IFRS compliant"**, **"IFRS certified"**, or statutory audited statement claim is authorized without completed external professional review sign-off under checkpoints **`PR-IFRS`** and **`PR-MARKET`**.
- **Jordan PDPL privacy governance (`JO-PDPL-FAQ`, ADR-031):** Publisher and operator identities recorded on `acct.FinancialStatementPackage` and audit logs respect `[privacy]` classification, retention, and legal-hold controls.
- **Local Windows 11 x64 LAN deployment (ADR-004, ADR-028):** All statement derivation queries, reconciliation checks, drill-down queries, 2 sidecar package tables, composite tenant-safe foreign keys, SQL Server immutability triggers (`51025`–`51026`), SHA-256 package sealing, `/api/v1/financial-statements/*` endpoints, and WPF `FixedDocument` + project-owned raster PDF rendering operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express. No cloud services, external reporting servers, third-party PDF packages, or Windows Server-only components are required.
