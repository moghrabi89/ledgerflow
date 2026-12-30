# Reporting & Business Intelligence — architecture and operational analytics invariants

Requirement: `ERP-019` Reporting & Business Intelligence. Closure condition: A documented, deterministic catalog of **11 executive and operational KPIs** (`decimal(19,3)` monetary values and 2dp `MidpointRounding.ToEven` ratios/days with `null` / `NotComputable` on zero or negative denominators) derived live from posted/reversed `acct.JournalEntryLine` truth (**zero competing ledger**); explicit separation between **Operational Indicators (`ERP-019`)** and **Statutory Financial Statements (`ERP-005` / `PR-IFRS` / `PR-MARKET`)**; asymmetric `JournalType.YearEndClose (19)` + `RX(YEC) (5)` exclusion for P&L trends vs. inclusion for point-in-time Balance Sheet KPIs; explicit `OrganizationalDimensionType` mapping (**never** raw byte cast from `FinancialStatementDimensionKind`); **3 additive `acct` sidecar tables** (`acct.AnalyticsKpiTarget`, `acct.AnalyticsSavedReport`, `acct.AnalyticsManagementPack`) with **zero `AddColumn` on pre-existing tables** and **Day-1 SQL Server triggers `51046`–`51048`** (leaving `51001`–`51045` untouched); RFC 4180 CSV export with formula-injection neutralization and UTF-8 BOM for Arabic Excel (**zero third-party Excel/CSV libraries**); Jordan PDPL PII isolation (**zero `PayrollEmployee` or `audit.AuditEvent` queries** under reporting permissions, `ADR-031`); granular `Analytics.*` permissions (`ADR-010`); Maintenance Mode write blocking (`ADR-033`); and bilingual `FixedDocument` + deterministic raster PDF executive management pack output (`ADR-028`) operate end-to-end on the local Windows 11 x64 LAN baseline.

Decision authority: ADR-045, within ADR-003 (API-mediated access), ADR-004 (SQL Server 2025 Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-010 (local auth & policy authorization), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-015 (bilingual collation), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-021 (effective-dated regulatory rules), ADR-023 (document storage & evidence integrity), ADR-024 (bilingual localization), ADR-028 (PDF export renderer), ADR-029 (organizational dimensions), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), ADR-039 (period/year-end closing), ADR-040 (IFRS accounting readiness), ADR-041 (financial statements derivation), ADR-042 (budgeting & forecasting), and ADR-044 (advanced audit & compliance).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Sole financial source of truth | `acct.JournalEntry` (`Status IN (Posted, Reversed)`), `acct.JournalEntryLine`, `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod` (`ADR-005`) | Queried read-only on the server to compute all 11 KPIs, multi-period trends, and dimensional breakdowns with zero competing ledger |
| Closing & Reversed-YEC semantics | `JournalType.YearEndClose (19)` and `JournalType.Reversal (5)` targeting `YEC (19)` (`RX(YEC)`) (`ADR-039`, `ADR-041`) | Excluded on P&L flow inputs and trend series while included on point-in-time Balance Sheet inputs across open, closed, and reopened years |
| Approved budget baselines | `acct.BudgetVersion`, `acct.BudgetLine`, `acct.BudgetRevisionLine` (`ERP-012`, `ADR-042`) | Supplies approved `BudgetTotal` baselines for `BUDGET_UTILIZATION_PCT` without mutating GL truth |
| Five-dimension organizational taxonomy | `org.*` tables, typed `acct.JournalEntryLine` dimension FKs, and canonical `OrganizationalDimensionType` (`ERP-011`, `ADR-029`) | Drives dimensional slicing and saved report filters via explicit enum mapping (never raw byte casts from `FinancialStatementDimensionKind`) |
| Statutory statement boundary | `ERP-005` (`ADR-041`), `PR-IFRS` (`ADR-040`), `PR-MARKET` | Strictly separated from `ERP-019` operational indicators via `IndicatorClassification = "OperationalIndicator"` and mandatory bilingual non-statutory disclaimers |
| Jordan PDPL privacy boundary | `[privacy]` governance runtime (`ERP-018`, `ADR-031`, `PR-PRIVACY`) | Enforces structural exclusion of `PayrollEmployee`, `PayrollRunLine`, `[privacy].*`, and `audit.AuditEvent` from all analytics queries |
| Bilingual print & deterministic PDF output | `PrintLayoutDocument` -> `FixedDocumentRenderer` -> project-owned raster PDF writer (`ADR-028`) | Renders bilingual English/Arabic executive management packs directly from server-approved DTOs or immutable `acct.AnalyticsManagementPack` snapshots |
| SQL storage-engine immutability | Existing SQL triggers `51001`–`51045` (`ADR-012`, `ADR-032`, `ADR-039`–`ADR-044`) | Preserved completely unmodified; complemented by Day-1 triggers `51046`–`51048` on the 3 additive `acct.Analytics*` tables |
| Maintenance Mode write protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` (`ADR-033`) | Fails closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) on all mutating `/api/v1/analytics/*` endpoints |

## Operational indicators vs. statutory statements & zero-competing-ledger rules

All KPI computations, trend aggregations, target alert evaluations, CSV exports, and management pack snapshots execute strictly server-side within company tenant boundaries. Client-side KPI recalculation or shadow caching is prohibited.

- **Zero competing ledger (`ADR-005`):** Reporting & Business Intelligence never posts to `acct.JournalEntry`, never writes derived balances back to operational tables, and never maintains a materialized summary ledger. Live dashboard queries evaluate posted/reversed `acct.JournalEntryLine` rows directly at request time.
- **Strict Operational Indicator vs. Statutory Statement boundary (`ERP-019` vs. `ERP-005`):**
  - Every evaluated KPI is tagged `IndicatorClassification = "OperationalIndicator"` (`AnalyticsRules.OperationalIndicatorClassification`).
  - `ERP-019` KPI scorecards, trends, saved reports, CSV exports, and management packs MUST NEVER be labeled or presented as Statutory Financial Statements (`ERP-005`), IFRS-certified reports (`PR-IFRS`), or audited regulatory/market filings (`PR-MARKET`). Every API response, Desktop view, and printed/PDF executive pack displays the bilingual disclaimer (`AnalyticsRules.NonStatutoryDisclaimerEn` / `NonStatutoryDisclaimerAr`).

## Documented KPI catalog (11 deterministic KPIs) & edge-case guards

All monetary KPIs (`WORKING_CAPITAL`) use `decimal(19,3)` base currency scale (`CurrencyRules.RoundMonetary`, `MidpointRounding.ToEven`, `ADR-011`). All ratios, percentages, and efficiency day counts round deterministically to **2 decimal places (`MidpointRounding.ToEven`)**. Floating-point arithmetic (`float`/`double`) is prohibited.

### Complete 11-KPI specification (`AnalyticsKpiCodes` & `AnalyticsRules.EvaluateKpiScorecard`)

| # | KPI Code | Name (En / Ar) | Category & Unit | Exact Deterministic Formula | `YEC (19)` + `RX(YEC) (5)` Rule | Zero / Negative Denominator Guard (`null` -> `NotComputable`) |
|---|---|---|---|---|---|---|
| 1 | `CURRENT_RATIO` | Current Ratio / نسبة التداول | Liquidity — 2dp `x` | `Round(CurrentAssets / CurrentLiabilities, 2, ToEven)` | **Include** `YEC (19)` & `RX(YEC) (5)` (Balance Sheet `<= AsOfDate`) | Returns **`null`** when `CurrentLiabilities <= 0` |
| 2 | `QUICK_RATIO` | Quick Ratio / النسبة السريعة | Liquidity — 2dp `x` | `Round((CurrentAssets - Inventory) / CurrentLiabilities, 2, ToEven)` | **Include** `YEC (19)` & `RX(YEC) (5)` (Balance Sheet `<= AsOfDate`) | Returns **`null`** when `CurrentLiabilities <= 0` |
| 3 | `WORKING_CAPITAL` | Working Capital / رأس المال العامل | Liquidity — `decimal(19,3)` `Amount` | `RoundMonetary(CurrentAssets - CurrentLiabilities, CurrencyScale)` | **Include** `YEC (19)` & `RX(YEC) (5)` (Balance Sheet `<= AsOfDate`) | N/A (signed monetary difference) |
| 4 | `GROSS_MARGIN_PCT` | Gross Margin % / نسبة هامش الربح الإجمالي | Profitability — 2dp `%` | `Round(((Revenue - CostOfGoodsSold) / Revenue) * 100, 2, ToEven)` | **Exclude** `YEC (19)` & `RX(YEC) (5)` (P&L Flow) | Returns **`null`** when `Revenue <= 0` |
| 5 | `NET_PROFIT_MARGIN_PCT` | Net Profit Margin % / نسبة صافي هامش الربح | Profitability — 2dp `%` | `Round((NetIncome / Revenue) * 100, 2, ToEven)` | **Exclude** `YEC (19)` & `RX(YEC) (5)` (P&L Flow) | Returns **`null`** when `Revenue <= 0` |
| 6 | `RETURN_ON_ASSETS_PCT` | Return on Assets % / العائد على الأصول | Profitability — 2dp `%` | `Round((NetIncome / TotalAssets) * 100, 2, ToEven)` | Numerator (`NetIncome`): **Exclude**; Denominator (`TotalAssets`): **Include** | Returns **`null`** when `TotalAssets <= 0` |
| 7 | `DEBT_TO_EQUITY` | Debt-to-Equity Ratio / نسبة الدين إلى حقوق الملكية | Leverage — 2dp `x` | `Round(TotalLiabilities / TotalEquity, 2, ToEven)` | **Include** `YEC (19)` & `RX(YEC) (5)` (Balance Sheet `<= AsOfDate`) | Returns **`null`** when `TotalEquity <= 0` |
| 8 | `DSO_DAYS` | Days Sales Outstanding (DSO) / متوسط فترة التحصيل (بالأيام) | Working Capital — 2dp `days` | `Round((EndingReceivables / Revenue) * PeriodDays, 2, ToEven)` | Numerator (`EndingReceivables`): **Include**; Denominator (`Revenue`): **Exclude** | Returns **`null`** when `Revenue <= 0` or `PeriodDays <= 0` |
| 9 | `DPO_DAYS` | Days Payables Outstanding (DPO) / متوسط فترة السداد (بالأيام) | Working Capital — 2dp `days` | `Round((EndingPayables / CostOfGoodsSold) * PeriodDays, 2, ToEven)` | Numerator (`EndingPayables`): **Include**; Denominator (`CostOfGoodsSold`): **Exclude** | Returns **`null`** when `CostOfGoodsSold <= 0` or `PeriodDays <= 0` |
| 10 | `INVENTORY_TURNOVER` | Inventory Turnover / معدل دوران المخزون | Working Capital — 2dp `x` | `Round(CostOfGoodsSold / AverageInventory, 2, ToEven)` | Numerator (`CostOfGoodsSold`): **Exclude**; Denominator (`AverageInventory`): **Include** | Returns **`null`** when `AverageInventory <= 0` |
| 11 | `BUDGET_UTILIZATION_PCT` | Budget Utilization % / نسبة استغلال الموازنة | Budget Execution — 2dp `%` | `Round((BudgetActualTotal / Abs(BudgetTotal)) * 100, 2, ToEven)` | Actuals (`BudgetActualTotal`): **Exclude** `YEC (19)` & `RX(YEC) (5)` | Returns **`null`** when `BudgetTotal == 0` |

### Target threshold ordering & alert classification (`AnalyticsRules.EvaluateAlertStatus`)

- When `Value` is `null`, `AlertStatus` is unconditionally **`AnalyticsKpiAlertStatus.NotComputable (0)`**.
- When no active target exists for a computable KPI, `AlertStatus` defaults to **`Healthy (1)`**.
- When an active `acct.AnalyticsKpiTarget` exists, `AnalyticsRules.ValidateKpiTarget` enforces directional monotonicity:
  - **`HigherIsBetter (1)`** (e.g., `CURRENT_RATIO`, `GROSS_MARGIN_PCT`, `NET_PROFIT_MARGIN_PCT`): `CriticalThreshold <= WarningThreshold <= TargetValue`. Values `< CriticalThreshold` are `Critical (3)`, `< WarningThreshold` are `Warning (2)`, otherwise `Healthy (1)`.
  - **`LowerIsBetter (2)`** (e.g., `DEBT_TO_EQUITY`, `DSO_DAYS`, `BUDGET_UTILIZATION_PCT`): `TargetValue <= WarningThreshold <= CriticalThreshold`. Values `> CriticalThreshold` are `Critical (3)`, `> WarningThreshold` are `Warning (2)`, otherwise `Healthy (1)`.

### Asymmetric `YEC (19)` + `RX(YEC) (5)` parity & trend series rules

- **P&L trends & period buckets:** Multi-period revenue, COGS, operating expense, and net-income trend queries group `acct.JournalEntryLine` by accounting period over `Status IN (Posted, Reversed)` while excluding both `JournalType.YearEndClose (19)` and any `JournalType.Reversal (5)` whose `ReversalOfJournalEntryId` points to a `YEC (19)` entry. This guarantees identical operational trend series across open, closed, and LIFO-reopened fiscal years (`ADR-039`, `ADR-041`).
- **Point-in-time Balance Sheet KPIs:** Cumulative balance queries (`<= AsOfDate`) retain full `Status IN (Posted, Reversed)` history including `YEC (19)` and `RX(YEC) (5)` so cumulative liquidity, leverage, receivables, payables, inventory, and working capital remain mathematically continuous across fiscal year boundaries.

### Explicit `OrganizationalDimensionType` mapping (never raw byte cast)

LedgerFlow's organizational taxonomy (`ADR-029`) and financial statement filter enum (`ADR-041`) assign **different byte values** to `CostCenter` and `Branch`:

| Dimension | `OrganizationalDimensionType : byte` (`ADR-029`, Canonical) | `FinancialStatementDimensionKind : byte` (`ADR-041`) | Raw Byte Cast Hazard |
|---|---|---|---|
| None / Entity-Wide | `null` (nullable `OrganizationalDimensionType?`) | `0` (`None`) | N/A |
| **Cost Center** | **`1`** | **`3`** | Raw cast silently turns `CostCenter` into `Branch` |
| Department | `2` | `2` | Matches by coincidence only |
| **Branch** | **`3`** | **`1`** | Raw cast silently turns `Branch` into `CostCenter` |
| Project | `4` | `4` | Matches by coincidence only |
| Profit Center | `5` | `5` | Matches by coincidence only |

- **Mandatory rule:** All analytics query filters, saved report definitions (`DefinitionJson`), and dimensional breakdowns use **`OrganizationalDimensionType`** exclusively. Any interoperability with `FinancialStatementDimensionKind` MUST pass through an explicit exhaustive `switch` mapper and fail closed on out-of-range values. Raw `(byte)` casts are strictly prohibited.
- **Unassigned lines:** Dimensional breakdowns explicitly group `acct.JournalEntryLine` rows carrying a `NULL` dimension foreign key under **`Unassigned`** so dimensional sums reconcile cleanly to entity totals.

## Persistence schema (3 additive `acct` sidecar tables + SQL triggers `51046`–`51048`)

To preserve strict schema isolation (`ADR-045`), **zero `AddColumn` migrations** are permitted on `acct.Account`, `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.BudgetVersion`, `audit.AuditEvent`, `core.Company`, or any other pre-existing table. SQL Server triggers `51001`–`51045` remain completely untouched.

| # | Sidecar Table | Schema | Responsibility | Key Constraints & Immutability |
|---|---|---|---|---|
| 1 | `acct.AnalyticsKpiTarget` | `[acct]` | Company-scoped KPI target and directional threshold record (`FiscalYearId`, `KpiCode`, `Direction` `HigherIsBetter`/`LowerIsBetter`, `TargetValue` `decimal(19,3)`, `WarningThreshold` `decimal(19,3)`, `CriticalThreshold` `decimal(19,3)`, `Status` `Active`/`Archived`, `Notes`, `CreatedByUserId`, `CreatedAtUtc`, `UpdatedByUserId`, `UpdatedAtUtc`, `CommandId`, 8-byte `RowVersion`) | Composite FK to `core.Company` (and optional `acct.FiscalYear`); CHECK valid `KpiCode` in `AnalyticsKpiCodes.All`; CHECK valid `Direction` (`1`, `2`) and `Status` (`1`, `2`); protected by **SQL Trigger `51046`** |
| 2 | `acct.AnalyticsSavedReport` | `[acct]` | Company-scoped reusable operational report definition (`ReportCode`, bilingual `NameEn`/`NameAr`, `Kind` `ExecutiveKpiScorecard`/`MultiPeriodTrend`/`DimensionalBreakdown`/`WorkingCapitalSummary`, `Status` `Active`/`Locked`, `DefinitionJson` using canonical `OrganizationalDimensionType` names, `IsShared`, `Description`, `CreatedByUserId`, `CreatedAtUtc`, `UpdatedByUserId`, `UpdatedAtUtc`, `CommandId`, 8-byte `RowVersion`) | Composite FK to `core.Company`; unique `(CompanyId, ReportCode)`; CHECK valid `Kind` (`1`–`4`) and `Status` (`1`, `2`); protected by **SQL Trigger `51047`** |
| 3 | `acct.AnalyticsManagementPack` | `[acct]` | Company-scoped **immutable** published executive management pack snapshot (`PackCode`, `FiscalYearId`, optional `AccountingPeriodId`, `AsOfDate`, bilingual `TitleEn`/`TitleAr`, `KpiCount`, `WarningCount`, `CriticalCount`, `ManifestJson`, 32-byte `ManifestSha256`, `GeneratedByUserId`, `GeneratedAtUtc`, `Notes`, `CommandId`) | Composite FK to `core.Company` and `acct.FiscalYear`; unique `(CompanyId, PackCode)`; CHECK `DATALENGTH(ManifestSha256) = 32`; protected by **SQL Trigger `51048`** (`AFTER UPDATE, DELETE`) |

### SQL Server immutability triggers (`51046`–`51048`)

- **Trigger `51046` (`acct.AnalyticsKpiTarget`, `AFTER UPDATE, DELETE`):** Rejects `DELETE` unconditionally (`THROW 51046`) and blocks mutation of archived targets (`Status = Archived`) or immutable target-scope identity columns (`CompanyId`, `FiscalYearId`, `KpiCode`), permitting governed threshold updates or `Active -> Archived` transitions on active targets.
- **Trigger `51047` (`acct.AnalyticsSavedReport`, `AFTER UPDATE, DELETE`):** Rejects `DELETE` unconditionally (`THROW 51047`) and blocks any further `UPDATE` once a saved report definition reaches `Status = Locked`, preserving locked report-definition reproducibility.
- **Trigger `51048` (`acct.AnalyticsManagementPack`, `AFTER UPDATE, DELETE`):** Rejects any `UPDATE` or `DELETE` unconditionally (`THROW 51048`), guaranteeing strict append-only immutability of published executive management packs and their 32-byte `ManifestSha256` seals.
- All pre-existing SQL Server triggers (`51001`–`51045`) remain completely unmodified.

## API endpoints (`/api/v1/analytics/*`) and permissions (`Analytics.*`)

All endpoints enforce company-scoped authorization (`ADR-010`). Mutating endpoints attach `FinancialWriteMetadata.Instance` (returning HTTP `503` `MAINTENANCE_MODE_ACTIVE` during Maintenance Mode per `ADR-033`) and enforce idempotency keys (`CommandId`, `ADR-013`):

| Endpoint | Method | Permission | Purpose |
|---|---|---|---|
| `/api/v1/analytics/kpis` | `GET` | `Analytics.View` | Evaluates all 11 documented KPIs live from `acct.JournalEntryLine` (and approved budgets) for `(fiscalYearId, asOfDate / periodWindow, optional DimensionType + DimensionId)` with target alert status and bilingual non-statutory disclaimer |
| `/api/v1/analytics/trends` | `GET` | `Analytics.View` | Returns multi-period P&L flow and Balance Sheet trend series applying asymmetric `YEC (19)` + `RX(YEC) (5)` rules and optional `OrganizationalDimensionType` slicing |
| `/api/v1/analytics/dimensions/breakdown` | `GET` | `Analytics.View` | Returns dimensional performance breakdown across a canonical `OrganizationalDimensionType` (explicitly surfacing `Unassigned` lines) |
| `/api/v1/analytics/targets` | `GET` / `POST` | `Analytics.View` / `Analytics.ManageTargets` | Lists KPI targets or creates a company-scoped `acct.AnalyticsKpiTarget` (`FinancialWriteMetadata.Instance`) |
| `/api/v1/analytics/targets/{targetId}` | `PUT` | `Analytics.ManageTargets` | Updates active target thresholds/notes or transitions `Active -> Archived` with `RowVersion` concurrency (`FinancialWriteMetadata.Instance`) |
| `/api/v1/analytics/saved-reports` | `GET` / `POST` | `Analytics.View` / `Analytics.ManageReports` | Lists or creates company-scoped `acct.AnalyticsSavedReport` definitions (`FinancialWriteMetadata.Instance`) |
| `/api/v1/analytics/saved-reports/{reportId}` | `PUT` | `Analytics.ManageReports` | Updates an active saved report definition or transitions `Active -> Locked` with `RowVersion` concurrency (`FinancialWriteMetadata.Instance`) |
| `/api/v1/analytics/saved-reports/{reportId}/execute` | `GET` | `Analytics.View` | Executes a saved report definition live against posted ledger truth |
| `/api/v1/analytics/management-packs` | `GET` / `POST` | `Analytics.View` / `Analytics.PublishPack` | Lists immutable published packs or publishes a new SHA-256-sealed `acct.AnalyticsManagementPack` (`FinancialWriteMetadata.Instance`) |
| `/api/v1/analytics/management-packs/{packId}` | `GET` | `Analytics.View` | Retrieves an immutable `acct.AnalyticsManagementPack` snapshot with `ManifestSha256` verification proof and bilingual DTO for print/PDF rendering (`ADR-028`) |
| `/api/v1/analytics/export/csv` | `GET` | `Analytics.Export` | Streams RFC 4180 CSV (`text/csv; charset=utf-8`) with UTF-8 BOM and formula-injection neutralization for KPIs, trends, or dimensional breakdowns |

## RFC 4180 CSV export security & PDPL PII isolation (`ADR-031`, `PR-PRIVACY`)

### RFC 4180 CSV & formula-injection neutralization (`AnalyticsRules.BuildSafeCsvBytes`)

CSV exports are generated by project-owned domain logic with **zero third-party Excel or CSV libraries**:

1. **UTF-8 BOM (`0xEF 0xBB 0xBF`):** Prepended to every exported CSV byte stream so Microsoft Excel on Windows 11 renders Arabic headers, KPI labels, and dimension names natively without mojibake (`ADR-015`, `ADR-024`).
2. **Strict RFC 4180 formatting:** Uses `,` field delimiters, `CRLF` (`\r\n`) record endings, double-quote escaping (`"` -> `""`), and quotes all fields containing commas, quotes, or line breaks.
3. **Formula-injection neutralization (`AnalyticsRules.NeutralizeCsvCell`):** Any non-numeric cell whose raw value or leading-space-trimmed value starts with `=`, `+`, `-`, `@`, `\t` (`0x09`), or `\r` (`0x0D`) is deterministically prefixed with a single quote (`'`) prior to RFC 4180 quoting so spreadsheet applications never evaluate exported text as an active formula. Strictly typed numeric KPI values (`isNumeric: true`) serialize directly via invariant culture without text-formula risk, while `null` (`NotComputable`) ratios serialize as empty cells (never `NaN` or `Infinity`).

### Jordan PDPL PII isolation (`ADR-031`, `PR-PRIVACY`)

Reporting & Business Intelligence enforces strict structural data-source isolation:

- **Prohibited tables under `Analytics.*` permissions:** Analytics read stores and services MUST NEVER query `acct.PayrollEmployee`, `acct.PayrollRunLine`, `[privacy].*`, or `audit.AuditEvent`.
- **Aggregated operational scope only:** All analytics views operate exclusively on aggregated GL accounts, journal lines, budgets, organizational dimensions, and analytics sidecar metadata. Individual employee identities, national IDs, IBANs, salaries, and raw audit event payloads cannot be accessed or exported via `/api/v1/analytics/*`.

## WPF Desktop workspace and bilingual executive management pack PDF pipeline (`ADR-028`)

The Desktop Reporting & Business Intelligence workspace communicates exclusively through `/api/v1/analytics/*` (`ADR-003`) and provides bilingual (English/Arabic, `ADR-024`) operational views:

- **Executive KPI & Trend Dashboard:** Displays all 11 documented KPIs with `Healthy`/`Warning`/`Critical`/`NotComputable` badges, multi-period P&L and Balance Sheet trends, five-dimension `OrganizationalDimensionType` filtering, one-click RFC 4180 UTF-8 BOM CSV export, and a permanent bilingual non-statutory operational-indicator banner.
- **KPI Targets & Saved Reports Workbench:** Manages company-scoped `acct.AnalyticsKpiTarget` thresholds (`Active -> Archived`) and reusable `acct.AnalyticsSavedReport` definitions (`Active -> Locked`).
- **Executive Management Pack Print / Raster PDF Pipeline (`ADR-028`):**
  ```text
  server-approved AnalyticsManagementPack DTO (live or immutable snapshot)
  -> executive management pack template adapter
  -> PrintLayoutDocument
  -> FixedDocumentRenderer (WPF bilingual English/Arabic shaping)
  -> exact FixedPage visuals
  -> project-owned deterministic raster PDF writer (atomic temp-file swap)
  ```
  Zero third-party PDF packages are used, the Desktop client performs zero KPI or ratio recalculation, and every rendered page preserves the mandatory bilingual non-statutory operational disclaimer.

## Mandatory verification matrix (acceptance tests)

Every implementation and closure gate for Reporting & Business Intelligence (`ERP-019`) must verify all seven mandatory acceptance scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Mandatory Acceptance Test | Expected Verified Behavior |
|---|---|---|
| 1 | **11 documented KPIs & non-positive denominator `null` guards** | All 11 KPIs (`CURRENT_RATIO`, `QUICK_RATIO`, `WORKING_CAPITAL`, `GROSS_MARGIN_PCT`, `NET_PROFIT_MARGIN_PCT`, `RETURN_ON_ASSETS_PCT`, `DEBT_TO_EQUITY`, `DSO_DAYS`, `DPO_DAYS`, `INVENTORY_TURNOVER`, `BUDGET_UTILIZATION_PCT`) compute deterministically from posted/reversed `acct.JournalEntryLine` (and approved budgets) at `decimal(19,3)` / 2dp `MidpointRounding.ToEven`; zero or negative denominators return `null` with `AnalyticsKpiAlertStatus.NotComputable` (never `Infinity`, `NaN`, or synthetic `0%`/`100%`). |
| 2 | **Asymmetric `YEC (19)` + `RX(YEC) (5)` parity across open, closed & reopened fiscal years** | P&L flow inputs and trend series exclude both `JournalType.YearEndClose (19)` and `RX(YEC) (5)` so profitability and budget-execution metrics remain identical across open, closed, and LIFO-reopened years, while point-in-time Balance Sheet inputs (`CurrentAssets`, `Inventory`, `TotalAssets`, `CurrentLiabilities`, `TotalLiabilities`, `TotalEquity`, `EndingReceivables`, `EndingPayables`) include them for continuous balance parity. |
| 3 | **Explicit `OrganizationalDimensionType` mapping & zero raw byte casts** | All 5 dimensions map explicitly between `FinancialStatementDimensionKind` and `OrganizationalDimensionType` (explicitly verifying `CostCenter` = `1` vs. `3` and `Branch` = `3` vs. `1` are never swapped), out-of-range values fail closed, and dimensional breakdowns reconcile to entity totals with `Unassigned` rows surfaced. |
| 4 | **Zero `AddColumn` on pre-existing tables & Day-1 SQL triggers (`51046`–`51048`)** | Schema verification confirms zero `AddColumn` on pre-existing tables and triggers `51001`–`51045` remain untouched; SQL `DELETE` or archived/identity mutation on `acct.AnalyticsKpiTarget` (`51046`), `DELETE` or post-lock `UPDATE` on `acct.AnalyticsSavedReport` (`51047`), and any `UPDATE`/`DELETE` on `acct.AnalyticsManagementPack` (`51048`) fail closed with SQL errors `51046`–`51048`. |
| 5 | **RFC 4180 CSV export with formula-injection neutralization & UTF-8 BOM** | Exported CSV begins with UTF-8 BOM (`0xEF 0xBB 0xBF`), preserves bilingual Arabic/English labels cleanly, neutralizes leading `=`, `+`, `-`, `@`, `\t`, and `\r` in text cells with a safe leading `'` quote, serializes `null` ratios as empty fields, and uses zero third-party Excel/CSV libraries. |
| 6 | **PDPL PII isolation (`ADR-031`), `Analytics.*` RBAC & Maintenance Mode HTTP `503` (`ADR-033`)** | Analytics queries execute zero reads against `PayrollEmployee`, `PayrollRunLine`, `[privacy].*`, or `audit.AuditEvent`; unauthorized callers are rejected per granular `Analytics.*` permission; all mutating `/api/v1/analytics/*` endpoints attach `FinancialWriteMetadata.Instance` and return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode. |
| 7 | **Immutable SHA-256 management pack & bilingual `FixedDocument` + raster PDF (`ADR-028`)** | Published `acct.AnalyticsManagementPack` snapshots seal canonical JSON manifests with deterministic 32-byte `ManifestSha256` (verified via fixed-time comparison), include explicit bilingual non-statutory operational disclaimers separating `ERP-019` from `ERP-005` / `PR-IFRS` / `PR-MARKET`, and render bilingual English/Arabic executive packs via `FixedDocumentRenderer` + project-owned deterministic raster PDF writer with zero third-party PDF packages. |

## Compliance boundaries and local LAN constraints

- **Strict Operational Indicator vs. Statutory Statement boundary (`ERP-019` vs. `ERP-005`, `PR-IFRS`, `PR-MARKET`):** Operational KPIs (`IndicatorClassification = "OperationalIndicator"`), trend charts, saved reports, CSV exports, and immutable executive management packs are internal management analytics only. They **never** constitute Statutory Financial Statements (`ERP-005`), IFRS-certified disclosures (`PR-IFRS`), or market/regulatory filings (`PR-MARKET`).
- **Jordan PDPL privacy boundary (`ADR-031`, `PR-PRIVACY`):** Reporting & Business Intelligence is structurally isolated from personal employee records (`PayrollEmployee`) and security audit trails (`audit.AuditEvent`), ensuring reporting permissions cannot be used to extract personal data.
- **Local Windows 11 x64 LAN deployment (`ADR-004`, `ADR-028`):** All 3 additive `acct` sidecar tables (`acct.AnalyticsKpiTarget`, `acct.AnalyticsSavedReport`, `acct.AnalyticsManagementPack`), Day-1 SQL Server triggers (`51046`–`51048`), server-side KPI/trend calculation engine, RFC 4180 UTF-8 BOM CSV serializer, `/api/v1/analytics/*` endpoints, and WPF `FixedDocument` + project-owned deterministic raster PDF executive pack rendering operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express. No cloud BI service, external OLAP engine, third-party PDF/Excel library, or Windows Server-only component is required.
