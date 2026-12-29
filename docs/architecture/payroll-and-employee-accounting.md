# Payroll & Employee Accounting — architecture and governance invariants

Requirement: `ERP-016` Payroll & Employee Accounting. Closure condition: Employee payroll master records, effective-dated statutory rule versions and progressive tax brackets (`ADR-021`), fail-closed `PR-PAYROLL` regime activation (`<= 366` days review validity), 3-step `Draft -> Lines -> Posted` payroll runs gated by centralized `WorkflowApprovalGate` (`ERP-013`, `ADR-030`) with 8-byte `RowVersion` / SHA-256 payload binding, balanced double-entry posting (`JournalType.PayrollRun = 20` / `FinancialDocumentType.PayrollRun = 20`, prefix `"PAY"`) reconciling payroll register, liabilities, and GL control accounts with **zero unexplained difference (`0.000`)**, governed payroll reversal (`rejectPayrollLinkedSource = true`), Jordan PDPL PII isolation with non-plaintext `AuditEvent` enforcement (`ERP-018`, `ADR-031`, `PR-PRIVACY`), Day-1 SQL Server immutability triggers (`51037`–`51041`) with zero `AddColumn` on pre-existing tables, and bilingual `FixedDocument` + raster PDF payslip/register output (`ADR-028`) operate end-to-end on the local Windows 11 x64 LAN baseline without claiming statutory compliance prior to signed professional review (`PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`).

Decision authority: ADR-043, within ADR-003 (API-mediated access), ADR-004 (SQL Server 2025 Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-008 (server-side number allocation), ADR-010 (local auth & policy authorization), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-015 (bilingual collation), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-020 (central financial posting), ADR-021 (effective-dated regulatory rules), ADR-024 (bilingual localization), ADR-025 (currency precision & FX), ADR-028 (PDF export renderer), ADR-029 (organizational dimensions), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), and ADR-033 (transport security & Maintenance Mode).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Central double-entry posting & numbering | `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.AccountingPeriod`, `acct.DocumentSequence` (`ADR-008`, `ADR-020`) | Posts balanced `JournalType.PayrollRun (20)` (`FinancialDocumentType.PayrollRun = 20`, prefix `"PAY"`) entries atomically within open periods; enforces `CK_JournalEntry_PostedBalance` |
| Governed reversal protection | `FinancialReversalPersistence` (`ADR-007`, `ADR-020`, `ADR-032`) | Enforces `rejectPayrollLinkedSource = true` so direct generic journal reversal of payroll-linked entries fails closed; all payroll reversals execute through the governed payroll reversal command |
| Effective-dated statutory configuration | Regulatory rule governance (`ADR-021`) | Prohibits hardcoded statutory rates in code/UI; enforces versioned effective-dated rules with provenance and fail-closed `PR-PAYROLL` activation (`<= 366` days review validity) |
| Centralized maker/checker governance | `WorkflowApprovalGate` & `WorkflowPayloadBindingFactory` (`ERP-013`, `ADR-030`) | Governs payroll run approval before posting using 8-byte SQL Server `RowVersion` + SHA-256 canonical payload binding and maker/checker segregation of duties |
| Organizational dimension slicing | `org.Branch`, `org.CostCenter`, `org.Department`, `org.ProfitCenter`, `org.Project` (`ERP-011`, `ADR-029`) | Propagates employee organizational dimensions onto posted payroll expense journal lines for departmental and cost-center reporting |
| PDPL privacy & data governance | `[privacy]` schema runtime (`ERP-018`, `ADR-031`, `PR-PRIVACY`) | Classifies employee PII (`Sensitive Personal` / `Restricted`), enforces retention and legal holds, integrates with data-subject workflows, and underpins the non-plaintext `AuditEvent` policy |
| Bilingual print & deterministic PDF output | `PrintLayoutDocument` -> `FixedDocumentRenderer` -> project-owned raster PDF writer (`ADR-028`) | Renders bilingual English/Arabic employee payslips and payroll registers directly from server-approved DTOs with zero third-party PDF packages |
| SQL storage-engine immutability | Existing SQL triggers `51002`–`51036` (`ADR-032`, `ADR-039`, `ADR-040`, `ADR-041`, `ADR-042`) | Preserved completely unmodified; complemented by Day-1 triggers `51037`–`51041` (including `AFTER INSERT, UPDATE, DELETE` on immutable child tables) |
| Maintenance Mode write protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` (`ADR-033`) | Fails closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) on all mutating `/api/v1/payroll/*` endpoints |

## Domain rules, calculation engine, and accounting invariants

All payroll earnings, statutory social-security contributions, progressive income-tax withholdings, deductions, net pay, and journal legs are computed server-side in `decimal(19,3)` base currency using `CurrencyMath` (`MidpointRounding.ToEven`, `ADR-011`). Floating-point arithmetic and client-side recalculation are prohibited.

### Zero hardcoded statutory rates (`ADR-021`) and fail-closed `PR-PAYROLL` activation gate

- **Zero hardcoded statutory rates:** No Jordan Social Security Corporation (SSC) contribution percentage, wage ceiling/floor, Income Tax Law bracket, exemption, or statutory labor parameter is hardcoded in domain logic, application services, persistence seeders, or Desktop UI.
- **Effective-dated rule resolution:** Payroll calculation resolves the company's active `acct.PayrollStatutoryRuleVersion` and ordered `acct.PayrollStatutoryTaxBracket` rows for the pay period and stamps `PayrollStatutoryRuleVersionId` onto the `acct.PayrollRun`, guaranteeing prior-version reproducibility when rules change.
- **Fail-closed `PR-PAYROLL` activation gate (`<= 366` days review validity):**
  - `acct.PayrollRegimeActivation` records the company's activated statutory rule version, official authority provenance reference, and signed professional review (`PR-PAYROLL`) metadata (`ReviewedAtUtc`, `ReviewExpiresAtUtc`, reviewer/reference metadata, and activation status).
  - The review validity window MUST satisfy `ReviewExpiresAtUtc <= ReviewedAtUtc + 366 days`.
  - Any payroll posting attempt without an active, non-revoked, non-expired `acct.PayrollRegimeActivation` (or with a review window exceeding `366` days) **fails closed** before any `acct.JournalEntry` is created.

### Three-step lifecycle (`Draft -> Lines -> Posted`), Workflow Approval Gate, and governed reversal

- **Step 1 — `Draft`:** Creates the company-scoped `acct.PayrollRun` header referencing an open `acct.AccountingPeriod`, pay-period start/end dates, active `PayrollStatutoryRuleVersionId`, and active `PayrollRegimeActivationId`.
- **Step 2 — `Lines`:** Calculates and persists immutable-once-posted `acct.PayrollRunLine` rows per eligible active employee using the pinned statutory rule version and progressive tax brackets.
- **Centralized Maker/Checker Approval (`WorkflowApprovalGate`, `ERP-013`, `ADR-030`):**
  - Payroll runs transition through centralized `WorkflowApprovalGate` approval prior to posting.
  - Approval binds via `WorkflowPayloadBindingFactory` to the persisted **8-byte SQL Server `RowVersion`** and a **lowercase SHA-256 hash** over the canonical payroll run header and ordered lines.
  - Any modification to the run header or lines after submission invalidates the binding and fails closed; maker self-approval is rejected.
- **Step 3 — `Posted`:** Atomically re-validates the `PR-PAYROLL` activation gate, open accounting period, and approved workflow binding, allocates the server-side `"PAY"` document number (`FinancialDocumentType.PayrollRun = 20`), posts a single balanced `JournalType.PayrollRun (20)` journal entry via the central financial posting boundary (`ADR-020`), links `PostedJournalEntryId`, and transitions the run to `Posted`.
- **Governed Reversal (`Posted -> Reversed`):**
  - `FinancialReversalPersistence` enforces **`rejectPayrollLinkedSource = true`**, blocking direct generic journal reversal of any payroll-linked `acct.JournalEntry`.
  - Reversal executes exclusively through the governed payroll reversal command, posting a balanced `JournalType.Reversal (5)` entry referencing the original `PAY` journal, linking `ReversalJournalEntryId`, and transitioning the run to `Reversed`.

### Double-entry balancing equation (`0.000` GL reconciliation)

Every posted `JournalType.PayrollRun (20)` (`PAY`) journal entry satisfies the exact balancing equation across all run lines in `decimal(19,3)` base currency:

$$\text{Gross} + \text{EmployerSSC} = \text{NetPay} + \text{EmployeeSSC} + \text{EmployerSSC} + \text{IncomeTax} + \text{OtherDeductions}$$

| Leg Side | GL Control / Expense Account | Formula (`decimal(19,3)`) | Emission Rule |
|---|---|---|---|
| **Debit** | Gross Payroll / Salaries & Wages Expense | `Sum(Gross)` (grouped by employee organizational dimensions) | Emitted when `> 0.000` |
| **Debit** | Employer Social Security (SSC) Expense | `Sum(EmployerSSC)` | Emitted when `> 0.000` |
| **Credit** | Net Salaries Payable | `Sum(NetPay)` | Emitted when `> 0.000` |
| **Credit** | Employee Social Security (SSC) Payable | `Sum(EmployeeSSC)` | Emitted when `> 0.000` |
| **Credit** | Employer Social Security (SSC) Payable | `Sum(EmployerSSC)` | Emitted when `> 0.000` |
| **Credit** | Income Tax Withholding Payable | `Sum(IncomeTax)` | Emitted when `> 0.000` |
| **Credit** | Other Payroll Deductions Payable | `Sum(OtherDeductions)` | Emitted when `> 0.000` |

Because `NetPay = Gross - EmployeeSSC - IncomeTax - OtherDeductions`, total debits equal total credits identically (`0.000` difference), satisfying `CK_JournalEntry_PostedBalance` and ensuring payroll register totals reconcile exactly to GL expense and liability control accounts.

## Persistence schema (6 additive sidecar tables + SQL triggers `51037`–`51041`)

To preserve strict schema isolation (`ADR-043`), **zero `AddColumn` migrations** are permitted on `core.Company`, `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, `org.*`, `[wf].*`, `[privacy].*`, or any other pre-existing table. All payroll persistence resides in **6 dedicated additive sidecar tables** in the `acct` schema linked via composite `(CompanyId, TargetId)` tenant-safe foreign keys:

| # | Sidecar Table (`acct` schema) | Responsibility | Key Constraints & Immutability |
|---|---|---|---|
| 1 | `acct.PayrollEmployee` | Company-scoped employee payroll master record (employee code, bilingual name, isolated PDPL PII fields such as national ID/IBAN reference, employment status, hire/termination dates, base compensation, default expense/liability account & `ERP-011` organizational dimensions, and 8-byte `RowVersion`) | Composite FKs to `core.Company` and optional `org.*` dimension tables; unique `(CompanyId, EmployeeCode)`; governed by `[privacy]` classification, retention, and legal-hold controls (`ADR-031`) |
| 2 | `acct.PayrollStatutoryRuleVersion` | Company-scoped, effective-dated statutory payroll rule header (rule code/version, `EffectiveFrom`/`EffectiveTo`, authoritative provenance reference, SSC/statutory rate parameters, status `Draft`/`Active`/`Superseded`, and 8-byte `RowVersion`) | Composite FK to `core.Company`; unique `(CompanyId, RuleCode, VersionNumber)`; protected by **SQL Trigger `51037`** |
| 3 | `acct.PayrollStatutoryTaxBracket` | Ordered progressive income-tax brackets (`BracketOrder`, `LowerBound`, `UpperBound`, `TaxRatePercent`, fixed base amount) belonging to a statutory rule version | Composite FK to `acct.PayrollStatutoryRuleVersion`; unique `(CompanyId, PayrollStatutoryRuleVersionId, BracketOrder)`; protected by **SQL Trigger `51038`** (`AFTER INSERT, UPDATE, DELETE`) |
| 4 | `acct.PayrollRegimeActivation` | Fail-closed `PR-PAYROLL` production activation record linking company, active `PayrollStatutoryRuleVersionId`, official source verification metadata, `PR-PAYROLL` professional review reference, `ReviewedAtUtc`, `ReviewExpiresAtUtc` (`<= 366` days), status (`Active`/`Revoked`/`Superseded`), and 8-byte `RowVersion` | Composite FKs to `core.Company` and `acct.PayrollStatutoryRuleVersion`; CHECK enforcing bounded `<= 366`-day review validity; protected by **SQL Trigger `51039`** |
| 5 | `acct.PayrollRun` | Payroll run header (`DocumentNumber` with `"PAY"` prefix, `AccountingPeriodId`, pay-period dates, pinned `PayrollStatutoryRuleVersionId` and `PayrollRegimeActivationId`, status `Draft`/`Lines`/`Posted`/`Reversed`, aggregate totals, workflow approval metadata, `PostedJournalEntryId`, `ReversalJournalEntryId`, and 8-byte `RowVersion`) | Composite FKs to `core.Company`, `acct.AccountingPeriod`, `acct.PayrollStatutoryRuleVersion`, `acct.PayrollRegimeActivation`, and nullable posted/reversal `acct.JournalEntry`; protected by **SQL Trigger `51040`** |
| 6 | `acct.PayrollRunLine` | Per-employee immutable-once-posted payroll calculation snapshot (`Gross`, `EmployeeSSC`, `EmployerSSC`, `IncomeTax`, `OtherDeductions`, `NetPay`, organizational dimension snapshot, and pinned calculation metadata) | Composite FKs to `acct.PayrollRun`, `acct.PayrollEmployee`, and optional `org.*` dimension tables; unique `(CompanyId, PayrollRunId, PayrollEmployeeId)`; protected by **SQL Trigger `51041`** (`AFTER INSERT, UPDATE, DELETE`) |

### SQL Server immutability triggers (`51037`–`51041`)

- **Trigger `51037` (`acct.PayrollStatutoryRuleVersion`):** Rejects deletion and unauthorized mutation of `Active` or `Superseded` statutory rule versions (permitting only governed `Active -> Superseded` lifecycle transition).
- **Trigger `51038` (`acct.PayrollStatutoryTaxBracket`, `AFTER INSERT, UPDATE, DELETE`):** Rejects any `INSERT`, `UPDATE`, or `DELETE` on tax brackets belonging to an `Active` or `Superseded` `acct.PayrollStatutoryRuleVersion`.
- **Trigger `51039` (`acct.PayrollRegimeActivation`):** Rejects deletion and unauthorized mutation of persisted `PR-PAYROLL` regime activation and professional-review evidence records (permitting only governed revocation/supersession status transitions).
- **Trigger `51040` (`acct.PayrollRun`):** Rejects deletion and unauthorized mutation of `Posted` and `Reversed` payroll runs (permitting only the governed `Posted -> Reversed` transition with reversal journal attribution).
- **Trigger `51041` (`acct.PayrollRunLine`, `AFTER INSERT, UPDATE, DELETE`):** Rejects any `INSERT`, `UPDATE`, or `DELETE` on payroll run lines belonging to a `Posted` or `Reversed` `acct.PayrollRun`.
- All pre-existing SQL Server immutability triggers (`51002`–`51036`) remain completely untouched.

## API endpoints (`/api/v1/payroll/*`) and permissions (`Payroll.*`)

All endpoints enforce company-scoped authorization (`ADR-010`). Mutating endpoints attach `FinancialWriteMetadata.Instance` (returning HTTP `503` `MAINTENANCE_MODE_ACTIVE` during Maintenance Mode per `ADR-033`) and enforce idempotency keys (`ADR-013`):

| Endpoint | Method | Permission | Purpose |
|---|---|---|---|
| `/api/v1/payroll/employees` | `GET` / `POST` | `Payroll.Read` / `Payroll.Manage` | Lists company employees or creates an isolated `acct.PayrollEmployee` record (`FinancialWriteMetadata.Instance`) |
| `/api/v1/payroll/employees/{employeeId}` | `GET` / `PUT` | `Payroll.Read` / `Payroll.Manage` | Retrieves or updates employee payroll master data (`RowVersion` concurrency) |
| `/api/v1/payroll/statutory-rules` | `GET` / `POST` | `Payroll.Read` / `Payroll.ConfigureRegime` | Lists effective-dated statutory rule versions/brackets or creates a new `Draft` rule version |
| `/api/v1/payroll/statutory-rules/{ruleVersionId}/activate` | `POST` | `Payroll.ConfigureRegime` | Activates a validated statutory rule version and freezes its brackets (`51037`–`51038`) |
| `/api/v1/payroll/regime-activations` | `GET` / `POST` | `Payroll.Read` / `Payroll.ConfigureRegime` | Lists or records a fail-closed `PR-PAYROLL` regime activation with `<= 366`-day review validity |
| `/api/v1/payroll/runs` | `GET` / `POST` | `Payroll.Read` / `Payroll.Manage` | Lists payroll runs or creates a `Draft` run bound to an open period and active regime |
| `/api/v1/payroll/runs/{runId}` | `GET` | `Payroll.Read` | Retrieves payroll run header, lines, approval state, and GL reconciliation summary |
| `/api/v1/payroll/runs/{runId}/calculate` | `POST` | `Payroll.Manage` | Executes Step 2 (`Draft -> Lines`) server-side calculation using pinned statutory rule version and brackets |
| `/api/v1/payroll/runs/{runId}/submit` | `POST` | `Payroll.Manage` | Submits run to `WorkflowApprovalGate` (`ERP-013`, `ADR-030`) bound to 8-byte `RowVersion` + SHA-256 payload |
| `/api/v1/payroll/runs/{runId}/approve` | `POST` | `Payroll.Approve` | Completes maker/checker approval via `WorkflowApprovalGate` |
| `/api/v1/payroll/runs/{runId}/post` | `POST` | `Payroll.Post` | Executes Step 3 (`Lines -> Posted`), re-checking `PR-PAYROLL` gate (`<= 366` days) and posting `JournalType.PayrollRun (20)` (`PAY`) |
| `/api/v1/payroll/runs/{runId}/reverse` | `POST` | `Payroll.Reverse` | Executes governed payroll reversal posting `JournalType.Reversal (5)` and transitioning run to `Reversed` |
| `/api/v1/payroll/runs/{runId}/payslips/{employeeId}` | `GET` | `Payroll.Read` | Returns server-approved bilingual payslip DTO for deterministic `FixedDocument` + raster PDF rendering (`ADR-028`) |

## Privacy controls (`ERP-018`, `ADR-031`, `PR-PRIVACY`)

- **PDPL PII isolation:** Employee personal identifiers (national ID/passport, IBAN/bank account details, personal contact info) and individual pay details are stored exclusively in `acct.PayrollEmployee` and `acct.PayrollRunLine`, segregated behind `Payroll.*` permissions and registered with `[privacy]` classification (`Sensitive Personal` / `Restricted`), effective-dated retention, and legal-hold checks (`ADR-031`).
- **Retention & legal-hold compatibility:** Erasure or concealment requests under `[privacy]` evaluate active statutory accounting retention and legal holds before disposition and never mutate or delete posted `acct.PayrollRun`, `acct.PayrollRunLine`, or `acct.JournalEntry` records (`ADR-007`, `ADR-014`, `ADR-031`).
- **Non-plaintext `AuditEvent` policy:** All payroll `AuditEvent` entries (`ADR-012`), error responses, and diagnostic logs strip or omit plaintext employee PII, national IDs, IBANs, and individual salary/net-pay amounts, recording only opaque identifiers, company/run references, actor identity, lifecycle transitions, and non-identifying aggregate metadata.

## WPF Desktop workspace and bilingual payslip / register PDF pipeline (`ADR-028`)

The Desktop Payroll & Employee Accounting workspace communicates exclusively through `/api/v1/payroll/*` over the API boundary (`ADR-003`) and provides bilingual (English/Arabic, `ADR-024`) payroll operations:

- **Employee Payroll Master Console:** Company-scoped management of employee payroll records, organizational dimension assignments, and privacy-aware masked display of sensitive identifiers.
- **Statutory Rules & `PR-PAYROLL` Regime Gate View:** Administration of effective-dated statutory rule versions, progressive tax brackets, authoritative provenance references, and `PR-PAYROLL` review validity status (`<= 366` days countdown and fail-closed warning banner when expired or missing).
- **Payroll Run Workbench (`Draft -> Lines -> Posted`):** Step-by-step run creation, server-side calculation preview, `WorkflowApprovalGate` submission and maker/checker approval status, governed posting (`PAY`), and governed reversal.
- **Payslip & Payroll Register Print / Raster PDF Pipeline (`ADR-028`):**
  ```text
  server-approved Payslip or PayrollRegister DTO
  -> payroll template adapter
  -> PrintLayoutDocument
  -> FixedDocumentRenderer (WPF bilingual English/Arabic shaping)
  -> exact FixedPage visuals
  -> project-owned deterministic raster PDF writer (atomic temp-file swap)
  ```
  No third-party PDF packages are used, and the Desktop client performs zero payroll or statutory recalculation.

## Mandatory verification matrix (acceptance tests)

Every implementation and closure gate for Payroll & Employee Accounting (`ERP-016`) must verify all mandatory acceptance scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Mandatory Acceptance Test | Expected Verified Behavior |
|---|---|---|
| 1 | **Zero hardcoded statutory rates & effective-dated reproducibility (`ADR-021`)** | No statutory rates exist in code/UI; payroll calculation resolves `acct.PayrollStatutoryRuleVersion` and `acct.PayrollStatutoryTaxBracket` by effective date; activating a newer rule version does not alter prior posted run calculations. |
| 2 | **Fail-closed `PR-PAYROLL` activation gate (`<= 366` days validity)** | Posting fails closed when `acct.PayrollRegimeActivation` is missing, inactive, revoked, expired, or has a review validity window `> 366` days; valid active evidence (`<= 366` days) permits governed posting. |
| 3 | **3-step `Draft -> Lines -> Posted` lifecycle & `WorkflowApprovalGate` (`RowVersion` + SHA-256)** | Posting requires `Draft -> Lines` calculation and centralized maker/checker approval via `WorkflowApprovalGate` (`ERP-013`, `ADR-030`); stale `RowVersion`/payload edits after submission and maker self-approval fail closed. |
| 4 | **Double-entry balance (`0.000`) & `JournalType.PayrollRun = 20` / `"PAY"`** | Posted journal uses `JournalType.PayrollRun = 20`, `FinancialDocumentType.PayrollRun = 20`, prefix `"PAY"`, emits non-zero legs only, satisfies `Gross + EmployerSSC == NetPay + EmployeeSSC + EmployerSSC + IncomeTax + OtherDeductions` in `decimal(19,3)` (`MidpointRounding.ToEven`), and reconciles `0.000` to GL expense and liability control accounts. |
| 5 | **Governed reversal (`rejectPayrollLinkedSource = true`)** | Direct generic journal reversal of a payroll-linked `JournalEntry` fails closed; governed payroll reversal posts a balanced `JournalType.Reversal (5)` entry, links `ReversalJournalEntryId`, and transitions the run to `Reversed`. |
| 6 | **PDPL PII isolation & non-plaintext `AuditEvent` policy (`ADR-031`, `PR-PRIVACY`)** | Unauthorized users cannot access employee PII (`Payroll.*` enforcement); `AuditEvent` records and API error payloads contain zero plaintext employee names, national IDs, IBANs, or individual salary/net-pay values; `[privacy]` retention/legal-hold rules prevent destructive deletion of posted history. |
| 7 | **Day-1 SQL immutability (`51037`–`51041`), zero `AddColumn`, Maintenance Mode & `ADR-028` PDF** | Schema verification confirms zero `AddColumn` on all pre-existing tables; SQL `INSERT`/`UPDATE`/`DELETE` violations on active rules/brackets, regime activations, and posted/reversed runs/lines fail with SQL errors `51037`–`51041` (triggers `51002`–`51036` intact); mutating endpoints return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode; bilingual `FixedDocument` + raster PDF payslip and register exports succeed without client recalculation. |

## Compliance boundaries and local LAN constraints

- **Statutory payroll, privacy, and market compliance boundaries (`PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`):** Software implementation, calculation tests, and local rehearsal runs do **not** constitute statutory labor, social-security (SSC), income-tax, or Jordan PDPL compliance. Production activation and compliance claims require current authoritative source verification (`JOR-ISTD`, `JOR-PDPL`, official SSC/labor authorities) and signed independent professional review (`PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`).
- **Local Windows 11 x64 LAN deployment (`ADR-004`, `ADR-028`):** All 6 additive `acct` sidecar tables, composite tenant-safe foreign keys, Day-1 SQL Server immutability triggers (`51037`–`51041`), `WorkflowApprovalGate` payload bindings, `[privacy]` governance controls, `/api/v1/payroll/*` endpoints, and WPF `FixedDocument` + project-owned deterministic raster PDF payslip/register rendering operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express. No cloud payroll engines, third-party PDF packages, or Windows Server-only components are required.
