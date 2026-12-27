# IFRS Accounting Readiness — architecture and governance

Requirement: `ERP-015` IFRS Accounting Readiness. Closure condition: Accounting policies are explicit, versioned, effective-dated, reviewable, and truthfully aligned with implemented subledger behavior; financial-statement report mappings prevent account double-counting, block unmapped active posting accounts (including closed-year P&L activity with `JournalType.YearEndClose (19)` excluded), and preserve immutable historical lineage for downstream Financial Statements (`ERP-005`); an entity-aware IFRS 18 readiness seam addresses the `2027-01-01` transition boundary; and production activation fails closed without current authority refresh (`IFRS-2026`, `IFRS-JORDAN`, `JO-JSC-IFRS18`) and external `PR-IFRS` / `PR-MARKET` professional review sign-off.

Decision authority: ADR-040, within ADR-003 (API-mediated access), ADR-004 (SQL Server 2025 Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-010 (local auth & policy authorization), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-020 (central financial posting), ADR-021 (effective-dated regulatory rules), ADR-023 (document evidence integrity), ADR-024 (bilingual localization), ADR-025 (currency precision & FX), ADR-026 (Jordan Tax Engine), ADR-027 (purchasing source lifecycle), ADR-029 (organizational dimensions), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), ADR-034 (sales source lifecycle), ADR-035 (JoFotara e-invoicing), ADR-036 (cash & treasury), ADR-037 (inventory & warehousing), ADR-038 (fixed assets), and ADR-039 (period and year-end closing).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Chart of Accounts & fiscal calendar baseline | `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `core.Company` | Referenced via composite `(CompanyId, TargetId)` tenant-safe foreign keys with zero `AddColumn` schema mutations on any pre-existing table |
| Posted ledger activity & closed-year parity | `EfPostedJournalReadStore` (`Posted \|\| Reversed`), `JournalType.YearEndClose (19)` (ADR-039) | Evaluates active account balances and closed-year P&L activity while excluding `YEC (19)` journals so closed-year Revenue/Expense accounts remain visible to completeness checks |
| Subledger measurement truth | Fixed Assets (ADR-038), Inventory (ADR-037), FX Revaluation (ADR-025), Jordan Tax Engine (ADR-026) | Enforces strict truthfulness between declared accounting policies and actual subledger accounting implementations |
| Maker/checker lifecycle approvals | Approval Workflow Engine (`WorkflowApprovalGate`, `WorkflowPayloadBindingFactory`, `[wf]` schema, ADR-030) | Governs `Draft -> Active -> Superseded / Retired` transitions for policy versions and report-mapping versions with 8-byte `RowVersion` payload binding and centralized `BIN2` constants |
| Evidence attachment & integrity | Document Management (ADR-023) | Links external reviewer sign-off packages, IFRS 18 transition memos, and authority snapshots via hash-verified document evidence references |
| Posted & governance immutability | SQL Server storage-engine triggers (`51002`–`51021`) | Preserved unmodified on existing `acct` tables; complemented by triggers `51022`–`51024` on IFRS sidecar governance tables |
| Maintenance Mode protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` (ADR-033) | Blocks all mutating `/api/v1/ifrs/*` endpoints with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during maintenance windows |

## Domain rules and governance architecture

### Versioned, effective-dated Accounting-Policy Registry

- **Scoped identity & non-overlapping intervals:** Each policy version is uniquely scoped by `(CompanyId, PolicyCode, ReportingProfile, VersionNumber)` with an explicit effective interval `[EffectiveFrom, EffectiveTo]` (`EffectiveTo = NULL` for open-ended applicability). Activating a version that overlaps any existing `Active` version for the same `(CompanyId, PolicyCode, ReportingProfile)` fails closed.
- **Entity and reporting-profile awareness:** Every policy version captures the applicable entity legal form, sector/regulator profile, authoritative standard reference, approved accounting treatment, report-mapping impact, and professional reviewer evidence reference.
- **Immutable historical reproducibility:** Policy updates create new forward-dated versions rather than mutating historical records. Posted journal history is never silently rewritten or retroactively reinterpreted; historical reporting queries resolve the exact policy version active for the target reporting period.

### Truthful alignment with implemented subledger behavior

Policy validation rejects declared accounting treatments that contradict or exceed LedgerFlow's actual subledger engines:

| Accounting Area | Authoritative Standard | Permitted Policy Treatment in LedgerFlow | Explicitly Blocked / Out-of-Scope |
|---|---|---|---|
| **Fixed Assets** | IAS 16 / IAS 36 | **Cost Model + Impairment only** (ADR-038) | Revaluation Model / OCI revaluation surplus |
| **Inventory** | IAS 2 | **Perpetual WAC and FIFO only** (ADR-037) | LIFO, unsupported standard-cost/retail bases |
| **Foreign Currency** | IAS 21 | **Monetary FX Revaluation to Profit & Loss** (ADR-025) | Unsupported foreign-operation OCI translation reserves |
| **Taxes** | Jordan Indirect Taxes / VAT-GST | **Indirect taxes / VAT-GST** (ADR-026) | Fabricated **IAS 12** deferred tax policies or automated deferred-tax calculations |

### Governed Report-Mapping Taxonomy & Account-to-Line Linkage

- **Anti-double-counting uniqueness:** Every `AccountReportMapping` row enforces a composite unique constraint on `(CompanyId, ReportMappingVersionId, AccountId)`, guaranteeing that each posting account links to at most one primary statement line per mapping version.
- **Completeness gate:** Activation of a `ReportMappingVersion` and readiness evaluation for any reporting window fail closed if any active posting `acct.Account` with non-zero balance or posted activity in the window is unmapped or mapped to an incompatible statement class.
- **Closed-year P&L activity parity (`JournalType.YearEndClose (19)` exclusion):** When checking P&L (`AccountClass.Revenue = 4`, `AccountClass.Expense = 5`) account activity for a closed fiscal year, the readiness engine queries `Posted || Reversed` journals (matching `EfPostedJournalReadStore` parity) and **excludes `JournalType.YearEndClose (19)` (`YEC`)**. Because `YEC` zeroes out P&L accounts into Retained Earnings at year-end (ADR-039), excluding `YEC` guarantees that genuine Revenue and Expense activity during the closed year is never masked from completeness checks or downstream Financial Statements (`ERP-005`).

### IFRS 18 Readiness Seam (`2027-01-01` boundary per `JO-JSC-IFRS18`)

- Per the Jordan Securities Commission (`JO-JSC-IFRS18`) readiness-plan directive and the **`2027-01-01`** mandatory effective date of IFRS 18 for annual reporting periods beginning on or after that date, LedgerFlow maintains an entity/regulator-scoped IFRS 18 readiness seam.
- Each assessment records applicability for the company's legal form, sector, and regulator (never assuming uniform obligations across all Jordan entities) and tracks:
  - **Presentation & disclosure structure** (operating, investing, and financing P&L categories and mandatory subtotals);
  - **Management-defined Performance Measures (MPMs)** inventory, reconciliation rules, and governance;
  - **Mapping deltas** comparing current IAS 1 mapping versions against draft/target IFRS 18 mapping versions;
  - **Comparative-period impact** for prior-year restatement/reclassification; and
  - **Transition readiness status** and supporting professional review evidence.

### Fail-closed Production Activation Gate (`PR-IFRS` & Authority Refresh)

Production activation of IFRS reporting readiness fails closed unless all of the following conditions are satisfied simultaneously:

1. **Current authority refresh:** Non-stale verification entries exist for **`IFRS-2026`** (IFRS Foundation Required 2026 baseline), **`IFRS-JORDAN`** (IFRS Foundation Jordan jurisdiction profile, explicitly reconciled against current Jordan regulatory obligations given its 2016 profile update date), and **`JO-JSC-IFRS18`** (JSC IFRS 18 `2027-01-01` readiness requirement).
2. **Active policies & complete mappings:** Required accounting policies are `Active` with non-overlapping effective intervals, and the active `ReportMappingVersion` passes the zero-unmapped-account completeness gate.
3. **External professional review sign-off:** A valid, unexpired **`PR-IFRS`** review record is logged with qualified reviewer scope, target entity/regulator profile, reviewed version references, and authorized claim scope (with **`PR-MARKET`** additionally required before any integrated Jordan market-ready release claim).

## State transitions: Draft -> Active -> Superseded / Retired

Both `AccountingPolicyVersion` and `ReportMappingVersion` follow a strict, workflow-governed lifecycle through `WorkflowApprovalGate` (ADR-030):

```mermaid
stateDiagram-v2
    [*] --> Draft : Create Version (Ifrs.Policy.Manage / Ifrs.Mapping.Manage)
    Draft --> Active : WorkflowApprovalGate Activation (Non-overlapping / Completeness Gate Pass)
    Active --> Superseded : Successor Version Activated via WorkflowApprovalGate
    Active --> Retired : Governed Retirement via WorkflowApprovalGate (No Active Dependent Window)
```

### Transition invariants

1. **Draft mutability:** Only `Draft` versions may be edited (policy wording, taxonomy lines, account linkages).
2. **Maker/Checker activation (`Draft -> Active`):** Activation requires `WorkflowApprovalGate` approval with maker/checker separation, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants. Activation runs atomic domain validation (non-overlapping effective intervals + subledger truthfulness for policies; anti-double-counting uniqueness + zero-unmapped-account completeness gate for report mappings).
3. **Post-activation immutability (`Active -> Superseded / Retired`):** Once `Active`, substantive fields, taxonomy lines, and account-to-line linkages are immutable in both the domain and SQL Server. Only governed lifecycle transitions to `Superseded` (when a newer effective-dated version is activated) or `Retired` (via `WorkflowApprovalGate`) are permitted; `Superseded` and `Retired` versions are permanently read-only for historical audit reproducibility.

## Persistence schema (6 sidecar tables + SQL triggers `51022`–`51024`)

To preserve strict schema isolation (ADR-040), **zero `AddColumn` migrations** are permitted on `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `core.Company`, or any other pre-existing table. All IFRS readiness state resides in **6 dedicated additive sidecar tables** in the `acct` schema with composite `(CompanyId, TargetId)` tenant-safe foreign keys:

| # | Sidecar Table (`acct` schema) | Responsibility | Key Constraints & Immutability |
|---|---|---|---|
| 1 | `acct.AccountingPolicyVersion` | Versioned, effective-dated accounting-policy registry per `(CompanyId, PolicyCode, ReportingProfile)` storing standard reference, approved treatment, subledger alignment tag, `[EffectiveFrom, EffectiveTo]`, lifecycle status (`Draft`, `Active`, `Superseded`, `Retired`), workflow approval ID, and reviewer evidence reference | Composite FK to `core.Company`; non-overlapping effective-interval enforcement; `RowVersion` concurrency token; protected once `Active`/`Superseded`/`Retired` by **SQL Trigger `51022`** |
| 2 | `acct.ReportMappingVersion` | Versioned financial-statement taxonomy header per `(CompanyId, FrameworkCode, EffectiveFrom, EffectiveTo)` tracking lifecycle status (`Draft`, `Active`, `Superseded`, `Retired`), workflow approval ID, completeness verification timestamp, and `RowVersion` | Composite FK to `core.Company`; `RowVersion` concurrency token; protected once `Active`/`Superseded`/`Retired` by **SQL Trigger `51023`** (allowing only governed `Active -> Superseded/Retired` transition) |
| 3 | `acct.ReportMappingLine` | Statement taxonomy line hierarchy (`LineCode`, bilingual English/Arabic labels, statement type, section/category, normal polarity, subtotal flag, parent line ID, display order) scoped to `(CompanyId, ReportMappingVersionId)` | Composite FK to `acct.ReportMappingVersion`; unique `(CompanyId, ReportMappingVersionId, LineCode)`; protected against mutation/deletion when parent version is `Active`/`Superseded`/`Retired` by **SQL Trigger `51023`** |
| 4 | `acct.AccountReportMapping` | Account-to-line linkage connecting active posting `acct.Account` rows to `acct.ReportMappingLine` rows within a `ReportMappingVersion`, with optional policy reference | Composite FKs to `acct.ReportMappingVersion`, `acct.ReportMappingLine`, and `acct.Account`; **composite unique constraint `(CompanyId, ReportMappingVersionId, AccountId)`** preventing double-counting; protected when parent version is `Active`/`Superseded`/`Retired` by **SQL Trigger `51023`** |
| 5 | `acct.Ifrs18ReadinessAssessment` | Entity/regulator-scoped IFRS 18 transition readiness assessment (`2027-01-01` boundary per `JO-JSC-IFRS18`) storing legal/regulator applicability, presentation/disclosure status, MPM inventory/governance, mapping delta summary, comparative-period impact, transition status, and evidence reference | Composite FK to `core.Company` and optional `acct.ReportMappingVersion` (baseline & target); `RowVersion` concurrency token; signed-off assessment snapshots protected by **SQL Trigger `51024`** |
| 6 | `acct.IfrsAuthorityAndGateRecord` | Append-only governance log of authority refresh verifications (`IFRS-2026`, `IFRS-JORDAN`, `JO-JSC-IFRS18`), external professional review sign-off records (`PR-IFRS`, `PR-MARKET`), and fail-closed production activation gate evaluations | Composite FK to `core.Company`; strictly append-only (`UPDATE`/`DELETE` blocked) under **SQL Trigger `51024`** |

### SQL Server immutability triggers (`51022`–`51024`)

- **Trigger `51022` (`acct.AccountingPolicyVersion`):** Rejects `DELETE` and blocks any `UPDATE` to substantive policy fields once `Status` is `Active`, `Superseded`, or `Retired` (permitting only governed `Active -> Superseded / Retired` status transitions).
- **Trigger `51023` (`acct.ReportMappingVersion`, `acct.ReportMappingLine`, `acct.AccountReportMapping`):** Rejects `DELETE` and blocks any `UPDATE`/`INSERT` on taxonomy lines or account-to-line linkages belonging to an `Active`, `Superseded`, or `Retired` mapping version, while permitting only governed `Active -> Superseded / Retired` transitions on the version header.
- **Trigger `51024` (`acct.IfrsAuthorityAndGateRecord` and signed-off `acct.Ifrs18ReadinessAssessment` records):** Enforces strict append-only immutability (`UPDATE`/`DELETE` blocked) on authority refresh logs, `PR-IFRS`/`PR-MARKET` evidence entries, and finalized IFRS 18 readiness sign-offs.
- All pre-existing SQL Server immutability triggers (`51002`–`51021`) remain completely untouched.

## API endpoints (`/api/v1/ifrs/*`) and permissions (`Ifrs.*`)

All mutating endpoints attach `FinancialWriteMetadata.Instance` (returning HTTP `503` `MAINTENANCE_MODE_ACTIVE` during Maintenance Mode per ADR-033), enforce idempotency keys where state mutations occur (ADR-013), and enforce company-scoped authorization (ADR-010):

| Endpoint | Method | Permission | Purpose |
|---|---|---|---|
| `/api/v1/ifrs/policies` | `GET` / `POST` | `Ifrs.Read` / `Ifrs.Policy.Manage` | Lists policy versions (with effective-date/profile filters) or creates a `Draft` policy version |
| `/api/v1/ifrs/policies/{policyVersionId}` | `GET` / `PUT` | `Ifrs.Read` / `Ifrs.Policy.Manage` | Reads a policy version or updates a `Draft` policy version |
| `/api/v1/ifrs/policies/{policyVersionId}/activate` | `POST` | `Ifrs.Policy.Approve` | Submits/completes `WorkflowApprovalGate` activation (`Draft -> Active`) after non-overlap & subledger truthfulness checks |
| `/api/v1/ifrs/policies/{policyVersionId}/retire` | `POST` | `Ifrs.Policy.Approve` | Executes workflow-governed retirement (`Active -> Retired`) |
| `/api/v1/ifrs/mappings` | `GET` / `POST` | `Ifrs.Read` / `Ifrs.Mapping.Manage` | Lists report-mapping versions or creates a `Draft` `ReportMappingVersion` |
| `/api/v1/ifrs/mappings/{mappingVersionId}/lines` | `GET` / `PUT` | `Ifrs.Read` / `Ifrs.Mapping.Manage` | Reads or edits bilingual taxonomy lines for a `Draft` mapping version |
| `/api/v1/ifrs/mappings/{mappingVersionId}/accounts` | `GET` / `PUT` | `Ifrs.Read` / `Ifrs.Mapping.Manage` | Reads or updates `(CompanyId, ReportMappingVersionId, AccountId)` account-to-line linkages for a `Draft` mapping version |
| `/api/v1/ifrs/mappings/{mappingVersionId}/completeness` | `GET` | `Ifrs.Read` | Evaluates the completeness gate (checking unmapped active posting accounts and closed-year P&L activity excluding `JournalType.YearEndClose (19)`) |
| `/api/v1/ifrs/mappings/{mappingVersionId}/activate` | `POST` | `Ifrs.Mapping.Approve` | Executes `WorkflowApprovalGate` activation (`Draft -> Active`) only when uniqueness and completeness gates pass |
| `/api/v1/ifrs/mappings/{mappingVersionId}/retire` | `POST` | `Ifrs.Mapping.Approve` | Executes workflow-governed retirement (`Active -> Retired`) |
| `/api/v1/ifrs/ifrs18/assessments` | `GET` / `POST` / `PUT` | `Ifrs.Read` / `Ifrs.Ifrs18.Manage` | Manages entity/regulator-scoped IFRS 18 readiness assessments (`2027-01-01` boundary, presentation, MPMs, mapping deltas, comparative impact) |
| `/api/v1/ifrs/authorities/refresh` | `GET` / `POST` | `Ifrs.Read` / `Ifrs.Gate.Manage` | Inspects or records verified authority refresh entries for `IFRS-2026`, `IFRS-JORDAN`, and `JO-JSC-IFRS18` |
| `/api/v1/ifrs/activation-gate` | `GET` / `POST` | `Ifrs.Read` / `Ifrs.Gate.Approve` | Evaluates the fail-closed `PR-IFRS` production activation gate or records external professional review (`PR-IFRS` / `PR-MARKET`) evidence |

## WPF Desktop workspace

The Desktop IFRS Accounting Readiness workspace communicates exclusively through `/api/v1/ifrs/*` over the API boundary (ADR-003) and provides bilingual (English/Arabic, ADR-024) operational views:

- **Accounting-Policy Registry View:** Displays versioned policies by `PolicyCode`, `ReportingProfile`, and effective-date timeline (`Draft`, `Active`, `Superseded`, `Retired`), highlighting subledger alignment tags (IAS 16/36 Cost Model + Impairment, IAS 2 WAC/FIFO, IAS 21 Monetary FX to P&L, Indirect Taxes) and launching `WorkflowApprovalGate` submission for activation or retirement.
- **Report-Mapping & Completeness Workbench:** Manages bilingual statement taxonomy trees (`ReportMappingLine`) and account-to-line assignments (`AccountReportMapping`), surfaces real-time unmapped-account diagnostics (including closed-year P&L checks excluding `YEC (19)`), and prevents duplicate account mapping.
- **IFRS 18 Readiness Panel (`2027-01-01`):** Tracks entity legal/regulator applicability (`JO-JSC-IFRS18`), presentation/disclosure readiness, MPM inventory, IAS 1 -> IFRS 18 mapping deltas, and comparative-period impact.
- **Authority & `PR-IFRS` Production Gate Console:** Displays authority freshness status (`IFRS-2026`, `IFRS-JORDAN`, `JO-JSC-IFRS18`), external review evidence references (`PR-IFRS` / `PR-MARKET`), fail-closed activation gate status, and an explicit claim-boundary banner distinguishing **"IFRS-readiness controls implemented"** from externally certified compliance.

## Mandatory verification matrix (6 mandatory acceptance tests)

Every implementation and closure gate for IFRS Accounting Readiness (`ERP-015`) must verify all six mandatory acceptance scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Mandatory Acceptance Test | Expected Fail-Closed Behavior |
|---|---|---|
| 1 | **Policy registry versioning, non-overlapping effective dates & historical reproducibility** | Creating and activating versioned policies enforces strictly non-overlapping `[EffectiveFrom, EffectiveTo]` intervals per `(CompanyId, PolicyCode, ReportingProfile)`, rejects overlapping activations fail-closed, and resolves the exact historical policy version for prior periods without mutating or reinterpreting posted journal history. |
| 2 | **Truthful subledger accounting alignment** | Policy validation accepts only implemented subledger treatments (IAS 16/36 Cost Model + Impairment, IAS 2 WAC/FIFO, IAS 21 Monetary FX Revaluation to P&L, and Jordan indirect taxes/VAT-GST) and rejects unsupported declarations (such as Fixed Assets Revaluation Model, Inventory LIFO, or fabricated IAS 12 deferred tax policies) fail-closed. |
| 3 | **Report-mapping anti-double-counting, completeness gate & closed-year `YEC (19)` exclusion** | Composite `(CompanyId, ReportMappingVersionId, AccountId)` uniqueness blocks mapping an account to multiple statement lines; activating a mapping version fails closed if any active posting account with balance or activity is unmapped; and closed-year P&L completeness evaluation maintains `Posted \|\| Reversed` parity with `EfPostedJournalReadStore` while excluding `JournalType.YearEndClose (19)` so zeroed-out closed-year P&L accounts with real revenue/expense activity are still caught if unmapped. |
| 4 | **Workflow-governed lifecycle transitions (`WorkflowApprovalGate`)** | Transitioning `AccountingPolicyVersion` or `ReportMappingVersion` across `Draft -> Active -> Superseded / Retired` requires Maker/Checker approval through `WorkflowApprovalGate` (ADR-030) with 8-byte `RowVersion` payload binding and centralized `BIN2` constants; `RowVersion` tampering invalidates approval fail-closed. |
| 5 | **IFRS 18 readiness seam (`2027-01-01`) & fail-closed `PR-IFRS` / authority-refresh gate** | IFRS 18 readiness assessments record entity/regulator-specific presentation, MPM, mapping-delta, and comparative-impact readiness for `JO-JSC-IFRS18`; production activation fails closed when `IFRS-2026`, `IFRS-JORDAN`, or `JO-JSC-IFRS18` authority refresh is missing/stale or when `PR-IFRS` external review evidence is absent, enforcing the strict **"IFRS-readiness controls implemented"** claim boundary. |
| 6 | **Sidecar schema isolation, SQL triggers `51022`–`51024` & Maintenance Mode** | Schema verification confirms zero `AddColumn` on `acct.Account`, `acct.FiscalYear`, `core.Company`, and all pre-existing tables; direct SQL `UPDATE`/`DELETE` on activated policies, activated report-mapping versions/lines/linkages, and append-only authority/gate records fails with SQL errors `51022`–`51024` (while triggers `51002`–`51021` remain intact); and all mutating `/api/v1/ifrs/*` endpoints return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode. |

## Compliance boundaries and local LAN constraints

- **Strict `PR-IFRS` compliance boundary (ADR-021):** Technical implementation of the Accounting-Policy Registry, governed Report-Mapping Taxonomy, IFRS 18 readiness seam, and fail-closed activation gate establishes **"IFRS-readiness controls implemented"** only. It makes **no "IFRS compliant", "IFRS certified", or jurisdiction-wide compliance claim** without formal external professional sign-off recorded under checkpoint **`PR-IFRS`**.
- **Market-ready release claim control (`PR-MARKET`):** Integrated Jordan market-ready product claims across Accounting, Subledgers, Tax, E-Invoicing, Closing, IFRS Readiness, and Financial Statements remain gated by the **`PR-MARKET`** external professional review checkpoint.
- **Authority freshness discipline:** `IFRS-2026`, `IFRS-JORDAN` (noting its 2016 IFRS Foundation profile update date), and `JO-JSC-IFRS18` (`2027-01-01` effective date) must be refreshed against current official issuer/regulator surfaces before production activation or any reporting claim.
- **Jordan PDPL privacy governance (`JO-PDPL-FAQ`, ADR-031):** Operator, approver, and reviewer identities referenced in policy versions, IFRS 18 assessments, and `PR-IFRS` gate records respect `[privacy]` classification, retention, and legal-hold controls.
- **Local Windows 11 x64 LAN deployment (ADR-004):** All policy registry operations, report-mapping completeness evaluations, IFRS 18 readiness assessments, `PR-IFRS` gate checks, 6 sidecar tables, composite tenant-safe foreign keys, SQL Server immutability triggers (`51022`–`51024`), and API/WPF Desktop workflows operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express. No cloud services, external taxonomy feeds, or Windows Server-only components are required.
