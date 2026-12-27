# IFRS accounting readiness and report-mapping governance

- **ID:** ADR-040
- **Status:** Accepted

## Context

IFRS Accounting Readiness (`ERP-015`) establishes the versioned accounting-policy registry, governed financial-statement mapping taxonomy, account-to-line linkage controls, IFRS 18 transition readiness seam, and fail-closed professional-review production activation gate consumed by downstream Financial Statements (`ERP-005`). Its closure guarantee is that accounting policies are explicit, versioned, effective-dated, reviewable, and linked to deterministic report mappings without silently reinterpreting posted history or overstating compliance claims beyond actual subledger behavior and external professional review.

LedgerFlow already provides the accounting, continuous-ledger reporting, subledger, closing, workflow, document-evidence, privacy, immutability, and operational foundations that IFRS Accounting Readiness must consume rather than duplicate (ADR-005, ADR-007, ADR-010, ADR-011, ADR-012, ADR-013, ADR-014, ADR-017, ADR-019, ADR-020, ADR-021, ADR-023, ADR-024, ADR-025, ADR-026, ADR-027, ADR-029, ADR-030, ADR-031, ADR-032, ADR-033, ADR-034, ADR-035, ADR-036, ADR-037, ADR-038, ADR-039):

- **Core Accounting & General Ledger** owns `acct.Account` (`AccountClass`: `Asset = 1`, `Liability = 2`, `Equity = 3`, `Revenue = 4`, `Expense = 5`), `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, and SQL Server storage-engine immutability triggers (`51002`–`51021`).
- **Continuous-Ledger Reporting (`EfPostedJournalReadStore`)** evaluates posted ledger activity across `Posted || Reversed` journals, while **Period and Year-End Closing** (ADR-039) posts `JournalType.YearEndClose (19)` (`YEC`) to zero out Profit & Loss accounts into Retained Earnings and seals immutable SHA-256 `acct.FiscalYearOpeningBalanceSnapshot` records.
- **Operational Subledgers** implement specific, verifiable accounting measurement bases: Fixed Assets Cost Model + Impairment (ADR-038), Inventory perpetual WAC/FIFO valuation (ADR-037), multi-currency monetary FX revaluation to Profit & Loss (ADR-025), and Jordan indirect taxes / VAT-GST (ADR-026) without a deferred-tax calculation engine.
- **Approval Workflow Engine** (ADR-030) provides `WorkflowApprovalGate` and `WorkflowPayloadBindingFactory` in the `[wf]` schema for maker/checker routing, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.
- **Effective-Dated Regulatory Rules & Transport Security** (ADR-021, ADR-033) enforce effective-dated rule resolution, authority-registry tracking, and fail-closed Maintenance Mode write blocking (`FinancialWriteMetadata.Instance`).

Allowing downstream Financial Statements (`ERP-005`) to read ad-hoc account groupings, unversioned policy text, or overlapping account mappings would risk silent double-counting of balances, unmapped active posting accounts dropping out of statutory totals, retroactive reinterpretation of historical periods, misstating subledger accounting treatments, or presenting an unverified "IFRS compliant/certified" claim ahead of the `2027-01-01` IFRS 18 transition boundary and external `PR-IFRS` review. Equally, altering pre-existing core tables (`acct.Account`, `acct.FiscalYear`, `core.Company`) would introduce unnecessary schema coupling and endanger existing database invariants.

## Decision

IFRS Accounting Readiness is implemented as a dedicated governance and mapping domain (`LedgerFlow.Domain.Ifrs` and its persistence, application, API, and Desktop adapters) providing the immutable policy and report-mapping foundation for downstream Financial Statements (`ERP-005`).

### Versioned, effective-dated Accounting-Policy Registry

1. **Non-overlapping effective-date intervals:**
   - Every accounting policy record is scoped by `(CompanyId, PolicyCode, ReportingProfile)` and bounded by an explicit `[EffectiveFrom, EffectiveTo]` date interval (`EffectiveTo = NULL` denotes open-ended applicability).
   - For any given `(CompanyId, PolicyCode, ReportingProfile)`, active/approved policy versions MUST have strictly non-overlapping effective-date intervals; any attempt to activate an overlapping interval fails closed.
2. **Entity and reporting-profile awareness:**
   - Policies explicitly capture applicable entity legal form, sector/regulator context, reporting profile, authoritative standard reference, approved accounting treatment, report-mapping impact, and reviewer/professional evidence reference.
   - The registry never assumes that every Jordan entity shares identical IFRS or regulator obligations.
3. **Immutable historical reproducibility:**
   - Policy changes take effect only via new versioned records with forward effective dates and governed lifecycle transitions (`Draft -> Active -> Superseded / Retired`) through `WorkflowApprovalGate` (ADR-030).
   - Policy revisions MUST NEVER silently rewrite or retroactively reinterpret posted journal history; historical reporting periods resolve the exact policy version effective for their reporting window.

### Truthful alignment with actual subledger implementations

The policy registry and readiness validation rules enforce strict truthfulness between documented IFRS policies and LedgerFlow's actual implemented subledger mechanics:

- **Fixed Assets (IAS 16 / IAS 36):** Restricted strictly to the **Cost Model + Impairment** implemented in Fixed Assets (ADR-038). Revaluation Model surplus/OCI treatments cannot be declared active because no revaluation-surplus subledger engine exists.
- **Inventory (IAS 2):** Restricted strictly to perpetual **Weighted Average Cost (WAC)** and **FIFO** valuation implemented in Inventory & Warehousing (ADR-037). LIFO and unsupported retail/standard-cost valuation bases are rejected.
- **Foreign Exchange (IAS 21):** Aligned strictly with **Monetary FX Revaluation to Profit & Loss** (ADR-025), without claiming unsupported foreign-operation translation reserve (OCI) consolidation.
- **Taxes (Indirect Taxes / VAT-GST vs. IAS 12):** Reflects LedgerFlow's implemented Jordan indirect tax / VAT-GST engine (ADR-026) and explicitly prohibits fabricating IAS 12 deferred tax asset/liability policies or automated deferred-tax calculations where no deferred-tax engine is implemented.

### Governed Report-Mapping Taxonomy & Account-to-Line Linkage

1. **Anti-double-counting uniqueness (`(CompanyId, ReportMappingVersionId, AccountId)`):**
   - Report-mapping taxonomies are versioned (`Draft -> Active -> Superseded / Retired` via `WorkflowApprovalGate`) with bilingual (English/Arabic) statement line hierarchies (`Statement of Financial Position`, `Statement of Profit or Loss`, `Statement of Changes in Equity`, `Statement of Cash Flows` schedules).
   - Account-to-line linkage enforces a composite unique constraint on `(CompanyId, ReportMappingVersionId, AccountId)`, guaranteeing that every posting account maps to at most one primary statement line within a mapping version and making double-counting across statement lines structurally impossible.
2. **Completeness gate blocking unmapped active posting accounts:**
   - Activating a `ReportMappingVersion` or certifying statement-mapping readiness for a fiscal period/year evaluates a deterministic fail-closed completeness gate: every active posting `acct.Account` carrying a non-zero balance or posted activity in the target window MUST have a valid account-to-line mapping matching its `AccountClass` polarity. Any unmapped active posting account aborts activation/readiness with explicit account diagnostics.
3. **Closed-year P&L activity evaluation (`JournalType.YearEndClose (19)` exclusion & `Posted || Reversed` parity):**
   - When evaluating closed-year Profit & Loss (`Revenue` / `Expense`) account activity for mapping completeness and downstream statement consumption (`ERP-005`), the readiness engine MUST maintain `Posted || Reversed` status parity with `EfPostedJournalReadStore` while **excluding `JournalType.YearEndClose (19)` (`YEC`) closing journals**.
   - Excluding `YEC` journals prevents closed fiscal years—whose P&L accounts have been zeroed into Retained Earnings per ADR-039—from appearing to have zero P&L activity and ensures unmapped P&L accounts with real fiscal-year revenue/expense transactions are still caught by the completeness gate.

### IFRS 18 Readiness Seam (`2027-01-01` boundary per `JO-JSC-IFRS18`)

- Per the Jordan Securities Commission (`JO-JSC-IFRS18`) readiness-plan requirement for supervised companies and the **2027-01-01** mandatory effective date of IFRS 18 for annual periods beginning on or after that date, LedgerFlow embeds a first-class **IFRS 18 Readiness Seam** scoped per entity legal/regulator profile.
- The readiness seam tracks structured, auditable readiness assessments covering:
  1. **Presentation & disclosure structure** (IFRS 18 operating, investing, and financing categories and required subtotals);
  2. **Management-defined Performance Measures (MPMs)** inventory, definitions, and reconciliation disclosures where applicable;
  3. **Mapping deltas** between pre-2027 IAS 1 report-mapping versions and target IFRS 18 taxonomy versions;
  4. **Comparative-period impact** for prior-period restatement/reclassification; and
  5. **Transition readiness & authority alignment** tailored to the company's legal form, sector, and supervisory regulator.

### Fail-Closed Production Activation Gate (`PR-IFRS` & Authority Refresh)

- Production activation of IFRS reporting readiness for a company/reporting profile is governed by a deterministic **fail-closed activation gate** that requires:
  1. Current, non-stale authority refresh records in the registry for **`IFRS-2026`** (IFRS Foundation Required 2026 baseline), **`IFRS-JORDAN`** (IFRS Foundation Jordan jurisdiction profile — explicitly flagged for current local regulatory verification given its 2016 last-update date), and **`JO-JSC-IFRS18`** (JSC IFRS 18 readiness guidance for `2027-01-01`);
  2. Active, workflow-approved accounting policies and complete, zero-gap report mappings; and
  3. Formal external professional review sign-off evidence recorded against checkpoint **`PR-IFRS`** (and **`PR-MARKET`** before any integrated Jordan market-ready release claim).
- **Strict legal and claim boundary:** Without completed external `PR-IFRS` (and `PR-MARKET` where applicable) sign-off, the system remains strictly bounded to **"IFRS-readiness controls implemented"** and MUST NEVER authorize or emit an **"IFRS compliant"** or **"IFRS certified"** claim.

### Additive sidecar persistence and SQL immutability triggers (`51022`–`51024`)

1. **Zero `AddColumn` on pre-existing tables:**
   - IFRS Accounting Readiness persistence MUST NOT execute `AddColumn` or alter `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `core.Company`, or any other pre-existing table.
   - All policy versions, mapping versions, taxonomy lines, account-to-line linkages, IFRS 18 readiness assessments, and authority/activation gate records reside in **6 dedicated additive sidecar tables** in the `acct` schema linked via composite `(CompanyId, TargetId)` tenant-safe foreign keys.
2. **SQL Server immutability triggers (`51022`–`51024`):**
   - Three dedicated SQL Server storage-engine `UPDATE`/`DELETE` immutability triggers raising errors **`51022`–`51024`** protect activated/historical accounting-policy versions (`51022`), activated/historical report-mapping versions, taxonomy lines, and account-to-line linkages (`51023`), and append-only authority-refresh / `PR-IFRS` activation-gate evidence records (`51024`).
   - All pre-existing SQL Server immutability triggers (`51002`–`51021`) remain completely unmodified.

## Consequences

- Downstream Financial Statements (`ERP-005`) consume a single, versioned, workflow-approved policy and report-mapping foundation with mathematical protection against account double-counting and unmapped active posting accounts.
- Closed fiscal years retain accurate P&L completeness verification by excluding `JournalType.YearEndClose (19)` while maintaining `Posted || Reversed` parity with `EfPostedJournalReadStore`.
- Documented accounting policies remain strictly truthful to implemented subledger capabilities (IAS 16/36 Cost Model + Impairment, IAS 2 WAC/FIFO, IAS 21 Monetary FX to P&L, and indirect taxes without fabricated IAS 12 deferred tax).
- Organizations preparing for the `2027-01-01` IFRS 18 boundary (`JO-JSC-IFRS18`) have a structured, regulator-aware readiness seam without imposing uniform assumptions across non-identical Jordan legal entities.
- Pre-existing `acct.Account`, `acct.FiscalYear`, `core.Company`, and SQL triggers `51002`–`51021` remain untouched.
- **Local Windows 11 x64 LAN deployment constraints:** All policy registry evaluation, report-mapping completeness checks, IFRS 18 readiness assessments, `PR-IFRS` activation gate checks, 6 sidecar tables, composite tenant-safe foreign keys, SQL Server immutability triggers (`51022`–`51024`), and API/Desktop workflows operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express (ADR-004). No cloud services, external taxonomy feeds, or Windows Server-only components are required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients manage policies, report mappings, completeness checks, IFRS 18 readiness assessments, and production activation gates exclusively through `/api/v1/ifrs/*` REST endpoints.
- **ADR-004 (SQL Server 2025 Express):** All 6 sidecar `acct` tables, composite `(CompanyId, TargetId)` foreign keys, unique constraints, CHECK constraints, and triggers `51022`–`51024` run natively on SQL Server 2025 Express on Windows 11 x64.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** IFRS Accounting Readiness governs policy metadata and report-mapping lineage over posted `acct.JournalEntryLine` truth; it never introduces a competing financial ledger or mutates posted journals.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Activated policy versions, activated report-mapping versions/lines/linkages, and authority/gate evidence records are protected by SQL triggers `51022`–`51024` without modifying triggers `51002`–`51021`.
- **ADR-010 (Policy authorization):** All readiness, policy, mapping, IFRS 18, and activation-gate actions are gated by granular `Ifrs.*` permissions with maker/checker separation.
- **ADR-011 & ADR-025 (Decimal precision & FX):** Monetary balance verification during completeness checks uses `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`) and aligns truthfully with IAS 21 monetary FX revaluation to P&L.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Policy activation, mapping activation, IFRS 18 sign-off, and `PR-IFRS` gate recording enforce idempotent command execution, full audit attribution, and permanent retention of historical versions.
- **ADR-017 (Responsibility-based naming):** All domain types, sidecar tables, API routes, permissions, and permanent documentation use responsibility-based domain names without stage or phase identifiers.
- **ADR-021 (Regulated rules & professional review):** Effective-dated policy resolution, authority refresh tracking (`IFRS-2026`, `IFRS-JORDAN`, `JO-JSC-IFRS18`), and the fail-closed `PR-IFRS` / `PR-MARKET` activation gate enforce strict claim boundaries.
- **ADR-023 & ADR-031 (Document evidence & privacy):** External reviewer evidence references integrate with hash-verified Document Management, while reviewer/approver identities respect `[privacy]` governance and legal-hold controls.
- **ADR-024 (Bilingual localization):** Report-mapping taxonomy lines, policy titles, and WPF Desktop screens support English and Arabic labels natively.
- **ADR-030 (Approval workflow):** Policy and report-mapping lifecycle transitions (`Draft -> Active -> Superseded / Retired`) delegate maker/checker authorization to `WorkflowApprovalGate` with 8-byte `RowVersion` payload binding and centralized `BIN2` constants.
- **ADR-033 (Maintenance Mode):** All mutating `/api/v1/ifrs/*` endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
- **ADR-039 (Period & Year-End Closing):** Closed-year P&L completeness evaluation excludes `JournalType.YearEndClose (19)` (`YEC`) journals while preserving `Posted || Reversed` parity with `EfPostedJournalReadStore`.
