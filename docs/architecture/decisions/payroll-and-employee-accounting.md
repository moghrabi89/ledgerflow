# Payroll and employee accounting governance, statutory rule isolation, and PDPL privacy boundary

- **ID:** ADR-043
- **Status:** Accepted

## Context

Payroll & Employee Accounting (`ERP-016`) delivers company-scoped employee payroll master records, effective-dated statutory rule and progressive tax-bracket configuration, governed payroll calculation runs, maker/checker approval, balanced double-entry General Ledger posting, governed payroll reversal, and bilingual payslip and payroll register output. Its closure guarantee is that the payroll register, employee/statutory liabilities, and General Ledger control accounts reconcile with **zero unexplained difference (`0.000`)**, while enforcing strict regulatory-configuration separation (`ADR-021`), fail-closed professional-review activation (`PR-PAYROLL`), and Jordan PDPL personal-data protection (`ADR-031`, `PR-PRIVACY`).

LedgerFlow already provides the accounting, central posting, organizational dimension, approval workflow, privacy governance, regulated-rule, output rendering, immutability, and operational foundations that Payroll & Employee Accounting must consume rather than duplicate (`ADR-003`, `ADR-004`, `ADR-005`, `ADR-007`, `ADR-008`, `ADR-010`, `ADR-011`, `ADR-012`, `ADR-013`, `ADR-014`, `ADR-015`, `ADR-017`, `ADR-019`, `ADR-020`, `ADR-021`, `ADR-024`, `ADR-025`, `ADR-028`, `ADR-029`, `ADR-030`, `ADR-031`, `ADR-032`, `ADR-033`):

- **Core Accounting & General Ledger (`acct`)** owns `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, server-side document numbering (`ADR-008`), `CK_JournalEntry_PostedBalance`, and SQL Server storage-engine immutability triggers (`51002`–`51036`).
- **Central Financial Posting (`ADR-020`)** enforces balanced, idempotent, open-period double-entry posting and governed reversals (`FinancialReversalPersistence`).
- **Effective-Dated Regulatory Rules (`ADR-021`)** prohibits hardcoding tax or statutory payroll rates in code or UI and mandates versioned, effective-dated rules with provenance and fail-closed production activation gates.
- **Organizational Dimensions (`ERP-011`, `ADR-029`)** owns the company-scoped organizational dimensions (`Branch`, `CostCenter`, `Department`, `ProfitCenter`, `Project`) propagated onto posted payroll expense lines.
- **Approval Workflow Engine (`ERP-013`, `ADR-030`)** provides centralized maker/checker orchestration through `WorkflowApprovalGate` and `WorkflowPayloadBindingFactory` (8-byte SQL Server `RowVersion` + SHA-256 canonical payload binding).
- **Privacy & Data Governance Runtime (`ERP-018`, `ADR-031`)** owns the `[privacy]` schema for classification, effective-dated retention, legal holds, and data-subject request workflows aligned to Jordan PDPL (`JO-PDPL-FAQ`, `PR-PRIVACY`).
- **Output Rendering & PDF Export (`ADR-028`)** establishes WPF `FixedDocument` plus the project-owned deterministic raster PDF writer for bilingual payslips and payroll registers without third-party PDF packages.
- **Transport Security & Maintenance Mode (`ADR-033`)** enforces fail-closed write blocking (`FinancialWriteMetadata.Instance`) during maintenance windows.

Implementing payroll without explicit architectural boundaries introduces five severe failure modes:

1. **Hardcoded statutory rates & unverified compliance claims:** Embedding Jordan Social Security Corporation (SSC) percentages, Income Tax Law brackets, exemptions, or wage ceilings in application code makes historical runs non-reproducible when legislation changes and creates unauthorized statutory compliance claims (`ADR-021`, `PR-PAYROLL`, `PR-MARKET`).
2. **Unreviewed production activation:** Allowing payroll runs to post in production without current, signed professional payroll/legal review evidence (`PR-PAYROLL`) risks miscalculated statutory withholdings and employer liabilities.
3. **PDPL PII leakage into audit trails and logs:** Writing employee names, national IDs, passport numbers, IBANs, or individual compensation figures in plaintext into `AuditEvent` payloads, error responses, or diagnostic logs violates Jordan PDPL data-minimization and access-isolation principles (`ADR-031`, `PR-PRIVACY`).
4. **Subledger-to-GL drift via generic reversals:** Permitting direct generic journal reversal of a payroll-posted `acct.JournalEntry` would leave `acct.PayrollRun` in `Posted` status while reversing the GL liability and expense balances, permanently breaking payroll-to-GL reconciliation.
5. **Schema coupling & post-facto tampering:** Adding payroll columns to pre-existing `acct` or `core` tables (`AddColumn`) or omitting Day-1 SQL Server storage-engine triggers on payroll runs, lines, and activated statutory rule versions would expose posted payroll history and statutory calculation provenance to silent alteration.

## Decision

Payroll & Employee Accounting (`ERP-016`) is implemented as a dedicated domain and subledger module (`LedgerFlow.Domain.Payroll` and its persistence, application, API, and Desktop adapters) posting strictly through the single governed Financial Command boundary (`ADR-020`).

### Zero hardcoded statutory rates (`ADR-021`)

1. **Configuration-only statutory parameters:**
   - **Zero** statutory payroll percentages, Social Security (SSC) employee or employer contribution rates, wage ceilings/floors, income-tax progressive brackets, personal/family exemptions, or statutory labor-law parameters may be hardcoded in domain logic, application services, EF seeders, SQL migrations, or Desktop UI.
2. **Versioned, effective-dated rule persistence:**
   - Every statutory calculation parameter resides in company-scoped, effective-dated `acct.PayrollStatutoryRuleVersion` headers and ordered `acct.PayrollStatutoryTaxBracket` child rows carrying authoritative source/provenance references, effective intervals (`EffectiveFrom` / `EffectiveTo`), and immutable activation attribution.
   - Each `acct.PayrollRun` stamps the exact `PayrollStatutoryRuleVersionId` that governed its calculation so historical payroll runs remain deterministically reproducible even after newer statutory rule versions take effect.

### Fail-closed `PR-PAYROLL` activation gate (`<= 366` days review validity)

1. **Explicit regime activation record (`acct.PayrollRegimeActivation`):**
   - Production payroll calculation and posting are guarded by a fail-closed activation gate persisted in `acct.PayrollRegimeActivation` linking the company, the active `PayrollStatutoryRuleVersionId`, the authoritative statutory source reference, and signed professional review metadata (`PR-PAYROLL`).
2. **Bounded `<= 366` days review validity:**
   - Activation and every payroll posting check verify that:
     1. an active, non-revoked `acct.PayrollRegimeActivation` exists for the company and pay period;
     2. the referenced `acct.PayrollStatutoryRuleVersion` is active and effective for the payroll period; and
     3. the recorded `PR-PAYROLL` professional review has a valid review date and expiry window **not exceeding `366` calendar days** (`ReviewExpiresAtUtc <= ReviewedAtUtc + 366 days`) and is not expired at execution time.
   - Missing, inactive, revoked, stale, or `> 366`-day validity review evidence **fails closed** with a deterministic domain/gate error before any payroll run can be posted.
3. **Strict compliance boundary (`PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`):**
   - Software implementation, deterministic calculation tests, and local rehearsal runs NEVER constitute statutory labor, social-security, income-tax, or privacy compliance. Compliance claims require current, independent professional sign-off under `PR-PAYROLL`, `PR-PRIVACY`, and `PR-MARKET`.

### Jordan PDPL PII isolation and non-plaintext `AuditEvent` policy (`ADR-031`, `PR-PRIVACY`)

1. **PII isolation in dedicated payroll tables:**
   - Employee personal and financial identifiers (legal name, national ID / passport reference, IBAN / bank account metadata, employment terms, and base salary) are isolated inside `acct.PayrollEmployee`, and per-period earnings/deductions are isolated inside `acct.PayrollRunLine`, protected by company-scoped `Payroll.*` authorization (`ADR-010`) and `[privacy]` runtime classification (`Sensitive Personal` / `Restricted`), retention, and legal-hold controls (`ADR-031`).
2. **Non-plaintext `AuditEvent` policy:**
   - `AuditEvent` records (`ADR-012`), integration/application logs, and API validation error details MUST NEVER contain plaintext employee PII, national IDs, IBANs, personal contact details, or individual employee salary/net-pay values.
   - Payroll audit events record only non-PII operational metadata: `CompanyId`, opaque `PayrollEmployeeId` / `PayrollRunId`, `DocumentNumber`, lifecycle transition, actor identity, timestamp, and non-identifying aggregate run counts or cryptographic hashes.

### Lockstep `JournalType.PayrollRun = 20`, `FinancialDocumentType.PayrollRun = 20`, and `"PAY"` numbering

- `FinancialDocumentType` and `JournalType` are extended additively in lockstep with value **`20`**:
  - **`JournalType.PayrollRun = 20`**
  - **`FinancialDocumentType.PayrollRun = 20`**
- Matching updates extend SQL Server `CK_DocumentSequence_Type` and `CK_JournalEntry_Type` CHECK constraints and `LedgerReportingService.SourceType` mappings.
- Server-side document numbering (`ADR-008`) allocates sequential payroll run document numbers per company using the deterministic `<= 3`-character ASCII prefix **`"PAY"`**.

### Three-step `Draft -> Lines -> Posted` lifecycle, centralized approval, and double-entry balancing

1. **Three-step posting lifecycle (`Draft -> Lines -> Posted`):**
   - **Step 1 (`Draft`):** Create the company-scoped `acct.PayrollRun` header bound to an open `acct.AccountingPeriod`, pay-period dates, and active `PayrollStatutoryRuleVersionId` + `PayrollRegimeActivationId`.
   - **Step 2 (`Lines`):** Compute and persist per-employee `acct.PayrollRunLine` snapshots (`Gross`, `EmployeeSSC`, `EmployerSSC`, `IncomeTax`, `OtherDeductions`, `NetPay`, and organizational dimensions) server-side in `decimal(19,3)` base currency using `CurrencyMath` (`MidpointRounding.ToEven`, `ADR-011`).
   - **Centralized Maker/Checker Approval (`WorkflowApprovalGate`, `ERP-013`, `ADR-030`):** Before posting, payroll runs pass through `WorkflowApprovalGate` bound via `WorkflowPayloadBindingFactory` to the persisted **8-byte SQL Server `RowVersion`** and **SHA-256 canonical payload hash**, enforcing maker/checker segregation of duties and failing closed on stale payloads.
   - **Step 3 (`Posted`):** Re-verify the `PR-PAYROLL` activation gate (`<= 366` days validity), open-period status, and approval binding, then atomically post a single balanced `JournalType.PayrollRun (20)` (`PAY`) journal entry through the central financial posting boundary (`ADR-020`) with command idempotency (`ADR-013`), transitioning the run to `Posted`.
2. **Double-entry balancing equation (`0.000` difference):**
   - Every posted payroll journal entry MUST satisfy the exact double-entry balancing equation in `decimal(19,3)` base currency (`CurrencyMath`, `MidpointRounding.ToEven`):
     $$\text{Gross} + \text{EmployerSSC} = \text{NetPay} + \text{EmployeeSSC} + \text{EmployerSSC} + \text{IncomeTax} + \text{OtherDeductions}$$
   - **Debit legs** (emitting non-zero legs only):
     - **Dr Gross Payroll / Salaries & Wages Expense** = `Sum(Gross)` (sliced by employee organizational dimensions per `ERP-011` / `ADR-029`)
     - **Dr Employer Social Security (SSC) Expense** = `Sum(EmployerSSC)`
   - **Credit legs** (emitting non-zero legs only):
     - **Cr Net Salaries Payable** = `Sum(NetPay)`
     - **Cr Employee Social Security (SSC) Payable** = `Sum(EmployeeSSC)`
     - **Cr Employer Social Security (SSC) Payable** = `Sum(EmployerSSC)`
     - **Cr Income Tax Withholding Payable** = `Sum(IncomeTax)`
     - **Cr Other Payroll Deductions Payable** = `Sum(OtherDeductions)`
   - Because `NetPay = Gross - EmployeeSSC - IncomeTax - OtherDeductions`, total debits equal total credits identically (`TotalDebits == TotalCredits`), satisfying `CK_JournalEntry_PostedBalance` with exact `0.000` variance.

### Governed payroll reversal (`rejectPayrollLinkedSource = true`)

- `FinancialReversalPersistence` enforces **`rejectPayrollLinkedSource = true`**, blocking direct generic journal reversal of any `acct.JournalEntry` linked to a `PayrollRun` (`JournalType.PayrollRun = 20`) fail-closed.
- Reversing a posted payroll run MUST execute through the governed Payroll Reversal Financial Command, which validates open-period rules and permissions, posts a balanced `JournalType.Reversal (5)` entry referencing the original `PAY` journal, links `ReversalJournalEntryId` on `acct.PayrollRun`, and transitions the run from `Posted` to `Reversed` atomically.

### Additive sidecar persistence (6 tables) and Day-1 SQL immutability triggers (`51037`–`51041`)

1. **Zero `AddColumn` on pre-existing tables:**
   - Payroll & Employee Accounting persistence MUST NOT execute `AddColumn` or alter `core.Company`, `acct.Account`, `acct.FiscalYear`, `acct.AccountingPeriod`, `acct.JournalEntry`, `acct.JournalEntryLine`, `org.*`, `[wf].*`, `[privacy].*`, or any other pre-existing table.
   - All payroll state resides in **6 dedicated additive sidecar tables** in the `acct` schema linked via composite `(CompanyId, TargetId)` tenant-safe foreign keys:
     1. **`acct.PayrollEmployee`**
     2. **`acct.PayrollStatutoryRuleVersion`**
     3. **`acct.PayrollStatutoryTaxBracket`**
     4. **`acct.PayrollRegimeActivation`**
     5. **`acct.PayrollRun`**
     6. **`acct.PayrollRunLine`**
2. **Day-1 SQL Server immutability triggers (`51037`–`51041`):**
   - Storage-engine immutability is enforced from Day 1 via five dedicated SQL Server triggers (explicitly covering `AFTER INSERT, UPDATE, DELETE` on immutable child tables), leaving all pre-existing SQL Server immutability triggers (`51002`–`51036`) completely unmodified:
     - **Trigger `51037` (`acct.PayrollStatutoryRuleVersion`):** Rejects deletion and unauthorized mutation of activated/published/superseded statutory rule versions so historical calculation rules remain reproducible (`ADR-021`).
     - **Trigger `51038` (`acct.PayrollStatutoryTaxBracket`, `AFTER INSERT, UPDATE, DELETE`):** Rejects any `INSERT`, `UPDATE`, or `DELETE` on tax brackets belonging to an activated/published/superseded `acct.PayrollStatutoryRuleVersion`.
     - **Trigger `51039` (`acct.PayrollRegimeActivation`):** Rejects deletion and unauthorized mutation of persisted `PR-PAYROLL` regime activation and professional-review evidence records (permitting only governed status transitions such as revocation or supersession).
     - **Trigger `51040` (`acct.PayrollRun`):** Rejects deletion and unauthorized mutation of `Posted` and `Reversed` payroll run headers (permitting only the governed `Posted -> Reversed` transition with reversal journal linkage).
     - **Trigger `51041` (`acct.PayrollRunLine`, `AFTER INSERT, UPDATE, DELETE`):** Rejects any `INSERT`, `UPDATE`, or `DELETE` on payroll run lines belonging to a `Posted` or `Reversed` `acct.PayrollRun`.

## Invariants

- **Zero hardcoded statutory rates:** No SSC percentage, income-tax bracket, exemption, or statutory ceiling exists in application code, seeders, or UI (`ADR-021`).
- **Fail-closed `PR-PAYROLL` gate (`<= 366` days):** Payroll posting fails closed unless an active `acct.PayrollRegimeActivation` with valid `PR-PAYROLL` professional review (`<= 366` days validity, non-expired, non-revoked) and active effective-dated `acct.PayrollStatutoryRuleVersion` exist.
- **Zero-difference double-entry balance:** Every posted payroll run satisfies `Gross + EmployerSSC == NetPay + EmployeeSSC + EmployerSSC + IncomeTax + OtherDeductions` in `decimal(19,3)` (`MidpointRounding.ToEven`) and reconciles `0.000` to GL expense and liability control accounts.
- **Non-plaintext `AuditEvent` policy:** No employee PII, national ID, IBAN, or individual salary/net-pay figure is ever written in plaintext to `AuditEvent` payloads or diagnostic logs (`ADR-031`, `PR-PRIVACY`).
- **Governed reversal exclusivity:** Direct generic journal reversal of payroll-linked journals is rejected fail-closed (`rejectPayrollLinkedSource = true`).
- **Schema and trigger isolation:** Zero `AddColumn` on pre-existing tables; Day-1 SQL triggers `51037`–`51041` enforce storage-engine immutability while triggers `51002`–`51036` remain untouched.
- **No implicit compliance claim:** Software correctness never implies statutory compliance without signed `PR-PAYROLL`, `PR-PRIVACY`, and `PR-MARKET` review.

## Consequences

- Statutory payroll rule updates become governed, effective-dated configuration changes with full provenance rather than emergency code deployments, and historical payroll runs remain reproducible forever.
- Production posting is structurally prevented from running on unreviewed or stale statutory rules beyond the `366`-day `PR-PAYROLL` review window.
- Employee PII remains isolated under company-scoped `Payroll.*` permissions and `[privacy]` governance without leaking into append-only audit logs.
- Payroll subledger totals and GL expense/liability control accounts cannot drift out of reconciliation via ad-hoc journal reversals or direct table mutations.
- **Local Windows 11 x64 LAN deployment constraints:** All 6 additive `acct` sidecar tables, composite tenant-safe FKs, SQL Server immutability triggers (`51037`–`51041`), `WorkflowApprovalGate` payload bindings, `[privacy]` governance hooks, `/api/v1/payroll/*` endpoints, and WPF `FixedDocument` + project-owned deterministic raster PDF payslip/register rendering (`ADR-028`) operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server 2025 Express (`ADR-004`). No cloud payroll services, third-party PDF packages, or Windows Server-only components are required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients manage employees, statutory rule versions, regime activations, payroll runs, approvals, reversals, and payslips exclusively through `/api/v1/payroll/*` REST endpoints.
- **ADR-004 (SQL Server 2025 Express):** All 6 sidecar `acct` tables, composite `(CompanyId, TargetId)` foreign keys, CHECK constraints (`CK_DocumentSequence_Type`, `CK_JournalEntry_Type`), and triggers `51037`–`51041` run natively on SQL Server 2025 Express on Windows 11 x64.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** Posted payroll runs emit a single balanced `JournalType.PayrollRun (20)` (`PAY`) entry atomically through the central financial posting boundary, reconciling `0.000` to GL control accounts.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Day-1 SQL triggers `51037`–`51041` (including `AFTER INSERT, UPDATE, DELETE` on child tables) and `rejectPayrollLinkedSource = true` preserve end-to-end immutability without altering triggers `51002`–`51036`.
- **ADR-008 (Server-side number allocation):** Payroll runs allocate sequential document numbers server-side per company using prefix `"PAY"` (`FinancialDocumentType.PayrollRun = 20`).
- **ADR-010 (Policy authorization):** All payroll operations are gated by granular company-scoped `Payroll.*` permissions.
- **ADR-011 & ADR-025 (Decimal precision):** All gross pay, SSC, income tax, deductions, net pay, and journal legs use `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`); floating-point arithmetic is prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Mutating payroll commands enforce idempotency keys, non-plaintext audit attribution, and permanent retention of posted/reversed payroll history.
- **ADR-015 & ADR-024 (Bilingual collation & localization):** Employee labels, statutory rule names, payroll registers, and payslips support English and Arabic natively.
- **ADR-017 (Responsibility-based naming):** All domain types, sidecar tables, API routes, permissions, and permanent documentation use responsibility-based domain names without planning-stage identifiers.
- **ADR-021 (Effective-dated regulatory rules):** Zero hardcoded statutory rates; effective-dated rule versions and brackets with source provenance and fail-closed `PR-PAYROLL` activation (`<= 366` days).
- **ADR-028 (PDF export renderer):** Bilingual payslips and payroll registers render through WPF `FixedDocument` + the project-owned deterministic raster PDF writer with zero third-party PDF packages and zero client-side recalculation.
- **ADR-029 (Organizational dimensions):** Employee cost-center/branch/department/profit-center/project dimensions propagate onto posted payroll expense journal lines.
- **ADR-030 (Approval workflow engine):** Payroll run approvals reuse `WorkflowApprovalGate` with 8-byte `RowVersion` + SHA-256 canonical payload binding and maker/checker segregation of duties.
- **ADR-031 (Privacy & data governance):** Employee PII is isolated, governed by `[privacy]` classification, retention, and legal-hold controls, and excluded in plaintext from `AuditEvent` payloads (`PR-PRIVACY`).
- **ADR-033 (Maintenance Mode):** All mutating `/api/v1/payroll/*` endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.

## Related requirements

- `ERP-016` (Payroll & Employee Accounting)
- `ERP-011` (Organizational Dimensions), `ERP-013` (Maker/Checker Workflow), `ERP-018` (Privacy & Data Governance)
- `ADR-021`, `ADR-028`, `ADR-030`, `ADR-031`, `ADR-032`, `ADR-033`
- Compliance & professional review gates: `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`

## Verification

Automated domain, persistence, SQL Server, API, and end-to-end acceptance tests must verify:

1. Zero hardcoded statutory rates and deterministic calculation across effective-dated `PayrollStatutoryRuleVersion` and `PayrollStatutoryTaxBracket` intervals (including prior-version reproducibility).
2. Fail-closed `PR-PAYROLL` activation gate rejecting missing, inactive, revoked, expired, or `> 366`-day validity review evidence.
3. Exact double-entry balance (`Gross + EmployerSSC == NetPay + EmployeeSSC + EmployerSSC + IncomeTax + OtherDeductions`) in `decimal(19,3)` (`MidpointRounding.ToEven`) posting `JournalType.PayrollRun = 20` / `FinancialDocumentType.PayrollRun = 20` (`PAY`) via the 3-step `Draft -> Lines -> Posted` workflow with `WorkflowApprovalGate` (`RowVersion` + SHA-256) binding.
4. Direct generic journal reversal blocked fail-closed (`rejectPayrollLinkedSource = true`), while governed payroll reversal posts a balanced `JournalType.Reversal (5)` entry and transitions the run to `Reversed`.
5. PDPL PII isolation and non-plaintext `AuditEvent` verification confirming zero plaintext employee PII, national IDs, IBANs, or salary amounts in `AuditEvent` records or error responses.
6. Zero `AddColumn` on pre-existing tables, Day-1 SQL Server trigger enforcement (`51037`–`51041`, with triggers `51002`–`51036` untouched), Maintenance Mode HTTP `503` blocking, and bilingual `FixedDocument` + raster PDF payslip/register rendering (`ADR-028`).
