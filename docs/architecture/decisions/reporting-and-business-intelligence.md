# Reporting, business intelligence KPIs, operational analytics sidecars, safe CSV export, and bilingual management packs

- **ID:** ADR-045
- **Status:** Accepted

## Context

Reporting & Business Intelligence (`ERP-019`) delivers a documented, deterministic catalog of **11 executive and operational KPIs** across Liquidity, Profitability, Leverage, Working Capital Efficiency, and Budget Execution, alongside multi-period P&L and cash trend analytics, five-dimension organizational slicing (`ERP-011`), governed KPI target and alert-threshold tracking, reusable saved report definitions, immutable bilingual executive management packs, and RFC 4180 CSV export for Arabic and English spreadsheet workflows. Its closure guarantee is that every operational KPI and analytical view is **reproducible directly from posted ledger truth**, enforces strict separation between **Operational Indicators (`ERP-019`)** and **Statutory Financial Statements (`ERP-005` / `PR-IFRS` / `PR-MARKET`)**, preserves zero competing ledger semantics, isolates Jordan PDPL personal data (`ADR-031`), and executes entirely on the local Windows 11 x64 LAN baseline with zero cloud BI dependencies and zero third-party PDF or Excel libraries.

LedgerFlow already provides the accounting, continuous-ledger reporting, closing, financial statements, budgeting, organizational dimension, document-evidence, output rendering, privacy, immutability, and operational foundations that Reporting & Business Intelligence must consume rather than duplicate (`ADR-003`, `ADR-004`, `ADR-005`, `ADR-007`, `ADR-010`, `ADR-011`, `ADR-012`, `ADR-013`, `ADR-014`, `ADR-015`, `ADR-017`, `ADR-019`, `ADR-021`, `ADR-023`, `ADR-024`, `ADR-028`, `ADR-029`, `ADR-031`, `ADR-032`, `ADR-033`, `ADR-039`, `ADR-040`, `ADR-041`, `ADR-042`, `ADR-044`):

- **Core Accounting & General Ledger (`acct`, `ADR-005`):** `acct.JournalEntry` (`Status IN (Posted, Reversed)`) and `acct.JournalEntryLine` are the sole source of financial truth, joined with `acct.Account` (`AccountClass`, `IsCashAccount`, `IsBankAccount`, control-account flags) and fiscal calendars (`acct.FiscalYear`, `acct.AccountingPeriod`).
- **Period & Year-End Closing (`ADR-039`) & Financial Statements (`ERP-005`, `ADR-041`):** Define `JournalType.YearEndClose (19)` (`YEC`), governed LIFO Fiscal Year Reopen via `JournalType.Reversal (5)` targeting `YEC (19)` (`RX(YEC)`), the Reversed Year-End Close Exclusion Rule for P&L flows, and the mandatory `PR-IFRS` / `PR-MARKET` statutory statement boundary.
- **Budgeting & Forecasting (`ERP-012`, `ADR-042`):** Provides approved non-ledger `acct.BudgetVersion`, `acct.BudgetLine`, and `acct.BudgetRevisionLine` baselines for `BUDGET_UTILIZATION_PCT` without polluting `acct.JournalEntry`.
- **Organizational Dimensions (`ERP-011`, `ADR-029`):** Persists five typed dimension foreign keys (`BranchId`, `CostCenterId`, `DepartmentId`, `ProfitCenterId`, `ProjectId`) on `acct.JournalEntryLine` and defines `OrganizationalDimensionType : byte` (`CostCenter = 1`, `Department = 2`, `Branch = 3`, `Project = 4`, `ProfitCenter = 5`), whereas Financial Statements (`ERP-005`) defines `FinancialStatementDimensionKind : byte` (`None = 0`, `Branch = 1`, `Department = 2`, `CostCenter = 3`, `Project = 4`, `ProfitCenter = 5`).
- **Privacy & Data Governance (`ERP-018`, `ADR-031`, `PR-PRIVACY`):** Governs Jordan PDPL classification and prohibits exposing personal data (`PayrollEmployee`, individual salaries, national IDs, IBANs, or raw `audit.AuditEvent` payloads) outside authorized privacy/payroll/audit scopes.
- **Output Rendering & PDF Export (`ADR-028`):** Establishes WPF `FixedDocument` plus the project-owned deterministic raster PDF writer as the sole presentation and PDF output pipeline without third-party PDF packages.
- **Database Financial Immutability Guards (`ADR-032`, `ADR-039`–`ADR-044`):** SQL Server triggers `51001`–`51045` protect audit events, posted journals, subledgers, closing records, IFRS mappings, financial statement packages, budgets, payroll runs, and compliance records.
- **Transport Security & Maintenance Mode (`ADR-033`):** Enforces fail-closed write blocking (`FinancialWriteMetadata.Instance`) with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during maintenance windows.

Implementing reporting and business intelligence without explicit architectural boundaries introduces six critical failure modes:

1. **Competing summary ledger drift:** Introducing writable materialized KPI fact tables or cached shadow balances creates silent divergence from `acct.JournalEntryLine` and violates `ADR-005`.
2. **Conflating operational KPIs with statutory IFRS statements:** Presenting management KPI scorecards, ratios, or trend dashboards as statutory financial statements or IFRS-certified disclosures violates `ERP-005`, `PR-IFRS`, and `PR-MARKET` governance boundaries.
3. **Corrupted P&L trends vs. point-in-time Balance Sheet balances:** Applying `YEC (19)` + `RX(YEC) (5)` exclusion uniformly to Balance Sheet KPIs—or omitting it on P&L trends—either zeroes out fiscal-year revenue/expense trends or distorts point-in-time liquidity, leverage, and working-capital balances across closed and reopened fiscal years.
4. **Silent dimension misattribution from raw byte casts:** Because `OrganizationalDimensionType` (`CostCenter = 1`, `Branch = 3`) and `FinancialStatementDimensionKind` (`Branch = 1`, `CostCenter = 3`) swap numeric values `1` and `3`, casting raw bytes between the two enums silently attributes Branch transactions to Cost Centers and vice versa.
5. **CSV formula injection & Arabic mojibake in Excel:** Exporting unescaped user-authored text (such as account names, report titles, or KPI target notes starting with `=`, `+`, `-`, `@`, `\t`, or `\r`) enables spreadsheet formula injection, while omitting a UTF-8 BOM causes Microsoft Excel on Windows 11 to corrupt Arabic text.
6. **PDPL PII leakage through reporting endpoints:** Allowing analytics queries to read `acct.PayrollEmployee` or `audit.AuditEvent` under general reporting permissions would bypass `Payroll.Employees.Manage` and `Audit.View` boundaries and violate Jordan PDPL (`ADR-031`, `PR-PRIVACY`).

## Decision

Reporting & Business Intelligence (`ERP-019`) is implemented as a dedicated server-side analytics, KPI derivation, saved-report, and management-pack module (`LedgerFlow.Domain.Analytics` and its persistence, application, API, and Desktop adapters) operating strictly as a read-only consumer of posted ledger truth with three additive sidecar tables in `SCHEMA::[acct]`.

### Zero competing ledger & strict Operational Indicator vs. Statutory Statement boundary

1. **Posted/reversed `acct.JournalEntryLine` as sole financial truth (`ADR-005`):**
   - Every monetary KPI, ratio, trend bucket, and dimensional breakdown is computed live on the server from `acct.JournalEntryLine` rows belonging to `acct.JournalEntry` headers with `Status IN (Posted, Reversed)` (and, for `BUDGET_UTILIZATION_PCT`, approved `acct.BudgetLine` + `acct.BudgetRevisionLine` baselines per `ADR-042`).
   - Reporting & Business Intelligence MUST NEVER post to `acct.JournalEntry`, maintain a writable shadow balance ledger, or execute financial calculations on the Desktop client.
2. **Strict Operational Indicator vs. Statutory Statement separation:**
   - Every evaluated KPI carries `IndicatorClassification = "OperationalIndicator"`, and all `/api/v1/analytics/*` responses, Desktop KPI scorecards, CSV exports, and printed/PDF management packs MUST display the bilingual non-statutory disclaimer (`AnalyticsRules.NonStatutoryDisclaimerEn` / `NonStatutoryDisclaimerAr`) stating that `ERP-019` outputs are **Operational Management Indicators** for internal decision-making and do **not** constitute Statutory Financial Statements (`ERP-005`), IFRS-certified disclosures (`PR-IFRS`), or market/regulatory filings (`PR-MARKET`).

### Documented catalog of 11 deterministic KPIs & denominator edge-case guards

All 11 KPIs are defined in `AnalyticsKpiCodes` and evaluated deterministically by `AnalyticsRules.EvaluateKpiScorecard` using `decimal(19,3)` (`CurrencyRules.RoundMonetary`, `MidpointRounding.ToEven`, `ADR-011`) for monetary metrics (`WORKING_CAPITAL`) and **2 decimal places (`MidpointRounding.ToEven`)** for ratios, percentages, and day counts. Floating-point (`double`/`float`) arithmetic is prohibited.

1. **Liquidity (`AnalyticsKpiCategory.Liquidity`):**
   - `CURRENT_RATIO` (`Current Assets / Current Liabilities`, 2dp `x`)
   - `QUICK_RATIO` (`(Current Assets - Inventory) / Current Liabilities`, 2dp `x`)
   - `WORKING_CAPITAL` (`Current Assets - Current Liabilities`, `decimal(19,3)` base currency scale)
2. **Profitability (`AnalyticsKpiCategory.Profitability`):**
   - `GROSS_MARGIN_PCT` (`((Revenue - Cost of Goods Sold) / Revenue) * 100`, 2dp `%`)
   - `NET_PROFIT_MARGIN_PCT` (`(Net Income / Revenue) * 100`, 2dp `%`)
   - `RETURN_ON_ASSETS_PCT` (`(Net Income / Total Assets) * 100`, 2dp `%`)
3. **Leverage (`AnalyticsKpiCategory.Leverage`):**
   - `DEBT_TO_EQUITY` (`Total Liabilities / Total Equity`, 2dp `x`)
4. **Working Capital Efficiency (`AnalyticsKpiCategory.WorkingCapital`):**
   - `DSO_DAYS` (`(Ending Receivables / Revenue) * Period Days`, 2dp `days`)
   - `DPO_DAYS` (`(Ending Payables / Cost of Goods Sold) * Period Days`, 2dp `days`)
   - `INVENTORY_TURNOVER` (`Cost of Goods Sold / Average Inventory`, 2dp `x`)
5. **Budget Execution (`AnalyticsKpiCategory.BudgetExecution`):**
   - `BUDGET_UTILIZATION_PCT` (`(Budget Actual Total / |Budget Total|) * 100`, 2dp `%`)
6. **Zero and negative denominator guard (`null` result -> `NotComputable`):**
   - Whenever a ratio, percentage, or efficiency KPI encounters a **zero or negative denominator** (`CurrentLiabilities <= 0`, `Revenue <= 0`, `TotalAssets <= 0`, `TotalEquity <= 0`, `CostOfGoodsSold <= 0`, `AverageInventory <= 0`, `PeriodDays <= 0`, or `BudgetTotal == 0`), the server MUST return **`null`** for `Value` and **`AnalyticsKpiAlertStatus.NotComputable`**. Returning `Infinity`, `NaN`, or synthetic `0%`/`100%` values is strictly prohibited.
   - Configured KPI targets enforce deterministic directional threshold ordering (`HigherIsBetter`: `CriticalThreshold <= WarningThreshold <= TargetValue`; `LowerIsBetter`: `TargetValue <= WarningThreshold <= CriticalThreshold`).

### `YearEndClose (19)` + `RX(YEC) (5)` exclusion for P&L trends vs. inclusion for point-in-time Balance Sheet KPIs

To maintain exact mathematical parity across open, closed, interim, and LIFO-reopened fiscal years (`ADR-039`, `ADR-041`):

- **P&L / flow inputs and period trends (`Revenue`, `CostOfGoodsSold`, `OperatingExpenses`, `NetIncome`, `BudgetActualTotal`, and multi-period P&L trend series):** MUST preserve `Status IN (Posted, Reversed)` parity while strictly **excluding BOTH** `JournalType.YearEndClose (19)` (`YEC`) **and** any `JournalType.Reversal (5)` whose `ReversalOfJournalEntryId` references a `YEC (19)` journal (`RX(YEC)`).
- **Point-in-time Balance Sheet inputs (`CurrentAssets`, `Inventory`, `TotalAssets`, `CurrentLiabilities`, `TotalLiabilities`, `TotalEquity`, `EndingReceivables`, `EndingPayables`, `AverageInventory` evaluated `<= asOfDate`):** MUST **include** `YEC (19)` and `RX(YEC) (5)` entries (retaining full cumulative `Status IN (Posted, Reversed)` ledger balances) so cumulative Balance Sheet positions and Retained Earnings remain continuous across closed and reopened fiscal boundaries.

### Explicit `OrganizationalDimensionType` mapping (prohibiting raw byte casts)

- All analytics query contracts, saved report definitions, and dimensional slicing pipelines MUST use **`OrganizationalDimensionType`** (`CostCenter = 1`, `Department = 2`, `Branch = 3`, `Project = 4`, `ProfitCenter = 5`, `ADR-029`) as the canonical dimension enum.
- **Explicit mapping only:** Any translation between `FinancialStatementDimensionKind` (`None = 0`, `Branch = 1`, `Department = 2`, `CostCenter = 3`, `Project = 4`, `ProfitCenter = 5`) and `OrganizationalDimensionType` MUST pass through an explicit, exhaustive `switch` mapper that rejects unknown values fail-closed. Raw `(byte)` or direct enum casts between `FinancialStatementDimensionKind` and `OrganizationalDimensionType` are strictly prohibited.

### Three additive `acct` sidecar tables & Day-1 SQL triggers (`51046`–`51048`)

1. **Zero `AddColumn` on pre-existing tables:**
   - Reporting & Business Intelligence persistence MUST NOT execute `AddColumn` or alter `acct.Account`, `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.BudgetVersion`, `audit.AuditEvent`, `core.Company`, or any other pre-existing table.
   - All analytics configuration and published executive snapshots reside in **3 dedicated additive sidecar tables** in `SCHEMA::[acct]` linked via composite `(CompanyId, TargetId)` tenant-safe foreign keys:
     1. **`acct.AnalyticsKpiTarget` (Day-1 SQL trigger `51046`):** Stores company-scoped KPI target thresholds (`FiscalYearId`, `KpiCode`, `Direction`, `TargetValue`, `WarningThreshold`, `CriticalThreshold`, `Status` `Active`/`Archived`, `Notes`, `CommandId`, 8-byte `RowVersion`, audit attribution). Trigger `51046` blocks `DELETE` unconditionally and rejects mutation of archived targets (`Status = Archived`) or immutable identity columns (`THROW 51046`).
     2. **`acct.AnalyticsSavedReport` (Day-1 SQL trigger `51047`):** Stores company-scoped reusable operational report definitions (`ReportCode`, bilingual `NameEn`/`NameAr`, `Kind` `ExecutiveKpiScorecard`/`MultiPeriodTrend`/`DimensionalBreakdown`/`WorkingCapitalSummary`, `Status` `Active`/`Locked`, `DefinitionJson` using canonical `OrganizationalDimensionType` names, `IsShared`, `Description`, `CommandId`, 8-byte `RowVersion`, ownership/audit attribution). Trigger `51047` blocks `DELETE` unconditionally and rejects mutation of locked report definitions once `Status = Locked` (`THROW 51047`).
     3. **`acct.AnalyticsManagementPack` (Day-1 SQL trigger `51048`):** Stores company-scoped **immutable** published executive management pack snapshots (`PackCode`, `FiscalYearId`, optional `AccountingPeriodId`, `AsOfDate`, bilingual `TitleEn`/`TitleAr`, `KpiCount`, `WarningCount`, `CriticalCount`, `ManifestJson`, 32-byte `ManifestSha256` verified via fixed-time comparison, `GeneratedByUserId`, `GeneratedAtUtc`, `Notes`, `CommandId`). Trigger `51048` (`AFTER UPDATE, DELETE`) rejects any `UPDATE` or `DELETE` unconditionally (`THROW 51048`), guaranteeing strict append-only immutability after publication.
2. **Existing SQL triggers untouched:** SQL Server triggers `51001`–`51045` remain completely unmodified.

### RFC 4180 CSV export with formula-injection neutralization & UTF-8 BOM

- Tabular KPI, trend, and dimensional exports produce strict **RFC 4180 CSV** via `AnalyticsRules.BuildSafeCsvBytes` and `AnalyticsRules.NeutralizeCsvCell` with **zero third-party Excel or CSV packages**.
- **Formula-injection neutralization:** Every non-numeric cell whose raw or leading-space-trimmed value begins with a spreadsheet formula trigger character (`=`, `+`, `-`, `@`, `\t`, or `\r`) MUST be neutralized by prefixing a leading single quote (`'`) before RFC 4180 quoting so Microsoft Excel and LibreOffice Calc treat the cell strictly as literal text.
- **Arabic Excel compatibility:** Every exported CSV byte stream MUST begin with the **UTF-8 Byte Order Mark (`0xEF 0xBB 0xBF`)** and use `CRLF` (`\r\n`) record terminators so bilingual Arabic/English headers and labels open cleanly in Microsoft Excel on Windows 11 without mojibake.

### Jordan PDPL PII isolation (`ADR-031`, `PR-PRIVACY`)

- Reporting & Business Intelligence operates exclusively over aggregated financial and organizational data (`acct.JournalEntry`, `acct.JournalEntryLine`, `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.BudgetVersion`/`BudgetLine`/`BudgetRevisionLine`, `org.*` dimension master data, and the 3 `acct.Analytics*` sidecars).
- **Zero `PayrollEmployee` or `audit.AuditEvent` access:** Analytics services, read stores, and `/api/v1/analytics/*` endpoints MUST NEVER query `acct.PayrollEmployee`, `acct.PayrollRunLine`, `[privacy].*`, or `audit.AuditEvent` under reporting/analytics permissions. Individual employee names, national IDs, IBANs, salaries, and raw audit trail payloads are structurally unreachable from BI queries, saved reports, CSV exports, and management packs.

### Granular `Analytics.*` permissions (`ADR-010`) and bilingual `FixedDocument` + raster PDF executive pack (`ADR-028`)

- **Authorization (`ADR-010`):** All `/api/v1/analytics/*` endpoints enforce company-scoped granular permissions separating read, target configuration, saved-report authoring, pack publication, and CSV export (`Analytics.View`, `Analytics.ManageTargets`, `Analytics.ManageReports`, `Analytics.PublishPack`, `Analytics.Export`).
- **Maintenance Mode (`ADR-033`):** All mutating `/api/v1/analytics/*` endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
- **Bilingual Executive Management Pack (`ADR-028`, `ADR-024`):** Desktop clients render bilingual (English/Arabic) executive management packs from server-approved live DTOs or immutable `acct.AnalyticsManagementPack` snapshots through `PrintLayoutDocument -> FixedDocumentRenderer -> project-owned deterministic raster PDF writer`, with zero third-party PDF libraries, zero client-side recalculation, and prominent non-statutory operational disclaimers.

## Invariants

- **Zero competing ledger:** All 11 KPIs and trend series derive live from `acct.JournalEntryLine` (`Status IN (Posted, Reversed)`) and approved budget baselines (`ADR-042`); no writable shadow balances or synthetic journal postings exist.
- **Strict operational vs. statutory boundary:** Every analytics KPI carries `IndicatorClassification = "OperationalIndicator"`, and every API response, CSV export, Desktop dashboard, and printed/PDF management pack explicitly disclaims Statutory Financial Statement (`ERP-005` / `PR-IFRS` / `PR-MARKET`) status.
- **Deterministic precision & non-positive denominator guard:** Monetary KPIs (`WORKING_CAPITAL`) use `decimal(19,3)` base scale and ratios/percentages/days use 2dp `MidpointRounding.ToEven`; zero or negative denominators always yield `null` (`AnalyticsKpiAlertStatus.NotComputable`) and never `Infinity`, `NaN`, or synthetic `0%`/`100%`.
- **Asymmetric `YEC (19)` + `RX(YEC) (5)` rule:** P&L flow inputs and trends exclude both `YEC (19)` and `RX(YEC) (5)`; point-in-time Balance Sheet inputs include them.
- **Zero raw byte casts across dimension enums:** All dimension persistence and slicing use canonical `OrganizationalDimensionType` with explicit exhaustive mapping from `FinancialStatementDimensionKind`.
- **Zero `AddColumn` on pre-existing tables & Day-1 SQL triggers `51046`–`51048`:** Only the 3 additive `acct.Analytics*` tables are created; SQL triggers `51001`–`51045` remain untouched.
- **Safe RFC 4180 CSV & PDPL PII isolation:** CSV exports include UTF-8 BOM and neutralize formula-trigger prefixes; analytics queries never access `PayrollEmployee` or `audit.AuditEvent` (`ADR-031`).

## Consequences

- Management receives reproducible, audit-traceable operational KPIs, trend series, dimensional comparisons, and immutable SHA-256-sealed executive packs that reconcile directly to General Ledger truth without risking Trial Balance or Financial Statement contamination.
- Explicit mapping between `OrganizationalDimensionType` and `FinancialStatementDimensionKind` eliminates silent Branch/CostCenter misattribution bugs.
- Bilingual Arabic/English CSV exports open safely and cleanly in Microsoft Excel on Windows 11 without formula-injection exposure or character corruption, while removing any need for third-party Excel libraries.
- Strict PDPL data-source boundaries ensure granting `Analytics.*` permissions to business analysts or executives can never leak employee PII or raw security audit logs.
- **Local Windows 11 x64 LAN deployment constraints:** All 3 additive `acct` sidecar tables (`acct.AnalyticsKpiTarget`, `acct.AnalyticsSavedReport`, `acct.AnalyticsManagementPack`), Day-1 SQL Server triggers (`51046`–`51048`), server-side KPI/trend calculation engine, RFC 4180 UTF-8 BOM CSV serializer, `/api/v1/analytics/*` endpoints, and WPF `FixedDocument` + project-owned deterministic raster PDF executive pack rendering (`ADR-028`) run entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express (`ADR-004`). No cloud BI platform, external OLAP cube, third-party PDF/Excel library, or Windows Server-only component is required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients query KPIs, trends, targets, saved reports, CSV exports, and management packs exclusively through `/api/v1/analytics/*` REST endpoints.
- **ADR-004 (SQL Server 2025 Express):** All 3 additive `acct` sidecar tables, composite tenant-safe foreign keys, CHECK constraints, and Day-1 SQL triggers `51046`–`51048` run natively on SQL Server 2025 Express on Windows 11 x64.
- **ADR-005 (Journal lines as financial source of truth):** All financial KPIs and trends derive live from `acct.JournalEntryLine` (`Status IN (Posted, Reversed)`) with zero competing ledger.
- **ADR-007 & ADR-032 (Immutability & SQL guards):** Day-1 triggers `51046`–`51048` protect KPI targets, locked saved reports, and append-only management packs at the storage engine without modifying triggers `51001`–`51045`.
- **ADR-010 (Policy authorization):** All `/api/v1/analytics/*` endpoints enforce granular company-scoped `Analytics.*` permissions.
- **ADR-011 (JOD precision):** All monetary KPIs use `decimal(19,3)` (`CurrencyRules.RoundMonetary`, `MidpointRounding.ToEven`) and ratios/days use 2dp `MidpointRounding.ToEven` with zero floating-point arithmetic.
- **ADR-012, ADR-013 & ADR-014 (Audit separation, idempotency & retention):** Mutating analytics commands enforce idempotency keys (`CommandId`) and emit non-PII audit events; published management packs are permanently retained and append-only; analytics queries never read `audit.AuditEvent`.
- **ADR-015 & ADR-024 (Bilingual collation & localization):** KPI labels, target notes, saved report names, CSV exports (UTF-8 BOM), and management pack print/PDF outputs support English and Arabic natively.
- **ADR-017 (Responsibility-based naming):** All domain types, sidecar tables, API routes, permissions, and permanent documentation use responsibility-based domain names without planning-stage identifiers.
- **ADR-021, ADR-040 & ADR-041 (Regulatory & IFRS statement boundaries):** Operational indicators explicitly disclaim statutory financial statement, `PR-IFRS`, and `PR-MARKET` certification status.
- **ADR-023 (Document evidence integrity):** Published `acct.AnalyticsManagementPack` snapshots seal canonical JSON manifests with deterministic 32-byte SHA-256 (`ManifestSha256`) verified via fixed-time comparison.
- **ADR-028 (PDF export renderer):** Bilingual executive management packs render through WPF `FixedDocument` + the project-owned deterministic raster PDF writer with zero third-party PDF packages and zero client-side recalculation.
- **ADR-029 (Organizational dimensions):** Dimensional slicing uses canonical `OrganizationalDimensionType` with explicit mapping from `FinancialStatementDimensionKind` and zero raw byte casts.
- **ADR-031 (Privacy & data governance):** Zero queries against `PayrollEmployee`, `PayrollRunLine`, `[privacy].*`, or `audit.AuditEvent` under reporting/analytics permissions (`PR-PRIVACY`).
- **ADR-033 (Maintenance Mode):** All mutating `/api/v1/analytics/*` endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
- **ADR-039 & ADR-042 (Closing & Budgeting):** Enforces asymmetric `YEC (19)` + `RX(YEC) (5)` exclusion on P&L flows vs. inclusion on point-in-time Balance Sheet KPIs, and sources `BUDGET_UTILIZATION_PCT` from approved non-ledger budget baselines.

## Related requirements

- `ERP-019` (Reporting & Business Intelligence)
- `ERP-005` (Financial Statements), `ERP-011` (Organizational Dimensions), `ERP-012` (Budgeting & Forecasting), `ERP-017` (Advanced Audit & Compliance), `ERP-018` (Privacy & Data Governance)
- `ADR-005`, `ADR-011`, `ADR-028`, `ADR-029`, `ADR-031`, `ADR-032`, `ADR-033`, `ADR-039`, `ADR-040`, `ADR-041`, `ADR-042`, `ADR-044`
- Compliance & professional review boundaries: `PR-IFRS`, `PR-PRIVACY`, `PR-MARKET`

## Verification

Automated domain, persistence, SQL Server, API, and end-to-end acceptance tests must verify:

1. All 11 documented KPIs compute deterministically from posted/reversed `acct.JournalEntryLine` (and approved budgets for `BUDGET_UTILIZATION_PCT`) at `decimal(19,3)` / 2dp `MidpointRounding.ToEven` precision, returning `null` (`AnalyticsKpiAlertStatus.NotComputable`) on zero or negative denominators.
2. P&L flow inputs and trend series exclude both `JournalType.YearEndClose (19)` and `RX(YEC) (5)` across open, closed, and LIFO-reopened fiscal years, while point-in-time Balance Sheet inputs (`CurrentAssets`, `Inventory`, `TotalAssets`, `CurrentLiabilities`, `TotalLiabilities`, `TotalEquity`, `EndingReceivables`, `EndingPayables`) include them for continuous balance parity.
3. Explicit `OrganizationalDimensionType` mapping correctly translates all 5 dimensions (specifically verifying `CostCenter` vs. `Branch` are never swapped by raw byte casts) and surfaces `Unassigned` rows accurately.
4. Zero `AddColumn` on pre-existing tables; Day-1 SQL Server triggers `51046`–`51048` enforce storage-engine immutability on `acct.AnalyticsKpiTarget`, `acct.AnalyticsSavedReport`, and `acct.AnalyticsManagementPack` while triggers `51001`–`51045` remain untouched.
5. RFC 4180 CSV export emits UTF-8 BOM (`0xEF 0xBB 0xBF`), preserves Arabic/English text cleanly, and neutralizes formula-injection prefixes (`=`, `+`, `-`, `@`, `\t`, `\r`) without third-party Excel/CSV libraries.
6. Jordan PDPL PII isolation (`ADR-031`) guarantees zero `PayrollEmployee` or `audit.AuditEvent` queries under `Analytics.*` permissions; unauthorized callers are rejected per granular permission and mutating `/api/v1/analytics/*` endpoints return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode (`ADR-033`).
7. Immutable `acct.AnalyticsManagementPack` snapshots seal canonical manifests with deterministic 32-byte SHA-256 (`ManifestSha256`) and render bilingual English/Arabic executive management packs through WPF `FixedDocument` + deterministic raster PDF (`ADR-028`) with explicit non-statutory operational disclaimers intact.
