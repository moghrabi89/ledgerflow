# Cash, banking and treasury subledger boundary

- **ID:** ADR-036
- **Status:** Accepted

## Context

Cash, Banking and Treasury (`ERP-007`) governs bank accounts, cashboxes, bank statement import and reconciliation, inter-account transfers, bank charges and interest, post-dated cheques (PDCs), petty cash imprest replenishments, real-time cash position reporting, and short-horizon liquidity forecasting. Its closure guarantee is that every bank-book balance and reconciliation statement is reproducible from immutable evidence.

LedgerFlow already provides the accounting, multi-currency, approval, integration, document-evidence, privacy, immutability, and operational foundations that Treasury must consume rather than duplicate (ADR-005, ADR-007, ADR-008, ADR-011, ADR-012, ADR-013, ADR-014, ADR-019, ADR-020, ADR-021, ADR-022, ADR-023, ADR-025, ADR-026, ADR-030, ADR-031, ADR-032, ADR-033):

- **Core Accounting & Vouchers** owns `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.Voucher`, `acct.VoucherLine`, Chart of Accounts cash/bank flags, server-side document numbering, and SQL Server storage-engine immutability triggers (`51002`–`51009`).
- **Central Financial Posting** (ADR-020) enforces balanced, idempotent, period-checked double-entry posting and governed reversals (`FinancialReversalPersistence`).
- **Multi-Currency & FX** (ADR-025) provides `CurrencyRules`, `CurrencyMath` (`MidpointRounding.ToEven` at currency scale), and append-only `JournalLineCurrencyFact` persistence.
- **Approval Workflow Engine** (ADR-030) provides `WorkflowApprovalGate` and `WorkflowPayloadBindingFactory` in the `[wf]` schema for maker/checker routing, delegation, and exact payload binding.
- **Integration Platform** (ADR-022) provides tabular import staging and idempotent inbox processing (`IntegrationImportStagingService`, `CsvIntegrationTabularReader`, `XlsxIntegrationTabularReader`, `IntegrationInboxMessage`).
- **Transport Security & Maintenance Mode** (ADR-033) enforces fail-closed write blocking during maintenance windows across financial write endpoints.

Without an explicit subledger boundary, bank reconciliation could silently mutate posted general ledger rows, Treasury could duplicate voucher posting or statement parsing pipelines, reversals could invalidate finalized bank reconciliations or bypass treasury state, foreign-currency bank accounts could be corrupted by unpriced base-currency postings, or shared GL accounts could make bank-book balances irreproducible.

## Decision

Cash, Banking and Treasury is implemented as a dedicated domain and subledger module (`LedgerFlow.Domain.Treasury` and its persistence, application, API, and Desktop adapters) strictly bounded from core ledger posting.

### Separation of bank reconciliation evidence from general ledger posting

- **Reconciliation never mutates the GL silently:** Importing bank statements, matching statement lines to book lines, and finalizing a bank reconciliation produce immutable reconciliation evidence only. They never alter, backdate, or silently adjust posted `acct.JournalEntry` or `acct.JournalEntryLine` rows.
- **Atomic governed Financial Commands for all economic events:** Every treasury event that changes cash or bank balances — bank charges, bank interest, cheque clearings and bounces, inter-account transfers, and petty cash replenishments — MUST execute through governed Financial Commands routed through the central financial posting boundary (ADR-020) with command idempotency (ADR-013), server-side numbering (ADR-008), and audit logging (ADR-012).

### Mandatory reuse of existing platform capabilities

Treasury MUST reuse existing LedgerFlow capabilities rather than introducing parallel engines:

- **Vouchers & Account Flags:** Standard cash/bank receipts and payments continue to use existing Receipt/Payment Vouchers (`acct.Voucher`) and Chart of Accounts cash/bank account classifications. Treasury does not create a shadow receipt/payment voucher subsystem.
- **Multi-Currency & FX Engine:** Foreign-currency bank accounts, cross-currency transfers, FX bank charges/interest, and FX cheque clearings MUST use `CurrencyRules`, `CurrencyMath`, and append-only `JournalLineCurrencyFact` records (ADR-025).
- **Approval Workflow Engine:** Maker/checker gating for treasury transactions MUST delegate to `WorkflowApprovalGate` and `WorkflowPayloadBindingFactory` (ADR-030) rather than embedding custom approval state machines.
- **Integration Platform Tabular Import:** Bank statement CSV and XLSX ingestion MUST reuse `IntegrationImportStagingService`, `CsvIntegrationTabularReader`, `XlsxIntegrationTabularReader`, and `IntegrationInboxMessage` (ADR-022) for file parsing, staging, idempotent deduplication, and import telemetry.

### Resolution of the seven core architectural invariants

1. **Sidecar reconciliation tables and SQL immutability trigger (`51013`):**
   - Bank reconciliation state and line matches are stored in dedicated sidecar tables (`BankReconciliation`, `BankReconciliationMatch`) rather than adding mutable reconciliation columns to posted `acct.JournalEntry`, `acct.JournalEntryLine`, or `acct.Voucher` tables.
   - A dedicated SQL Server immutability trigger raising error `51013` blocks updates and deletes on finalized `BankReconciliation` and `BankReconciliationMatch` records at the storage engine.
   - Existing posted `JournalEntry`, `JournalEntryLine`, `Voucher`, and `VoucherLine` SQL Server immutability triggers (`51002`–`51007`, ADR-032) remain completely untouched and fail-closed.

2. **Dual reversal guards in `FinancialReversalPersistence`:**
   - **Bank-reconciled guard (`JOURNAL_BANK_RECONCILED`):** Before reversing any posted `JournalEntry` or `Voucher`, `FinancialReversalPersistence` verifies whether any of its lines participate in an active or finalized bank reconciliation. If reconciled, reversal fails closed with error code `JOURNAL_BANK_RECONCILED`, preserving reconciled bank statement integrity.
   - **Treasury-owned direct-bypass guard:** `FinancialReversalPersistence` blocks direct general-ledger journal reversal of journals owned by Treasury (transfers, bank charges/interest, cheque postings, petty cash replenishments). Reversals of treasury-owned postings MUST execute through the owning treasury reversal command so treasury subledger state and the GL reverse atomically together.

3. **Multi-currency treasury protection:**
   - Posting a base-currency voucher to a non-base-currency bank account is rejected fail-closed at the application and posting boundary, preventing unpriced base-only entries from corrupting foreign-currency bank-book balances.
   - Every FX treasury posting validates currency compatibility via `CurrencyRules`, computes base-currency equivalents via `CurrencyMath` (`MidpointRounding.ToEven` at currency business scale), and emits append-only `JournalLineCurrencyFact` rows atomically with the posted `JournalEntryLine` rows.

4. **Strict 1:1 `UNIQUE (CompanyId, GlAccountId)` mapping and GL-anchored reconciliation:**
   - Every `BankAccount` and `Cashbox` enforces a database-level `UNIQUE (CompanyId, GlAccountId)` constraint (and prevents the same GL account from being mapped to both a bank account and a cashbox), guaranteeing unambiguous ownership of each cash/bank GL account.
   - Bank reconciliation anchors its book side to **all** posted `acct.JournalEntryLine` rows for the bank account's mapped `GlAccountId` — regardless of whether the line originated from a Receipt/Payment Voucher, AR/AP settlement, Treasury transfer, bank charge, cheque clearing, or governed manual journal — ensuring the reconciliation book balance reconciles identically to the GL trial balance.

5. **Additive extension of `FinancialDocumentType` and `JournalType` with bounded ASCII prefixes:**
   - `FinancialDocumentType` and `JournalType` are extended additively to represent treasury documents and journals, accompanied by matching updates to SQL Server `CK_DocumentSequence_Type` and `CK_JournalEntry_Type` CHECK constraints.
   - Server-side document sequence allocation (ADR-008) uses deterministic, `<= 3`-character ASCII prefixes:
     - `TRF` — Inter-account and bank/cash transfers
     - `BCH` — Bank charges and bank interest
     - `PCR` — Petty cash replenishments
     - `CHQ` — Post-dated cheque lifecycle postings

6. **Base-currency threshold conversion, 8-byte `RowVersion`, and centralized `BIN2` constants for `WorkflowApprovalGate`:**
   - When evaluating approval routes in `WorkflowApprovalGate`, foreign-currency treasury transaction amounts are converted to company base currency as `decimal(19,3)` via `CurrencyMath` before route-threshold comparison.
   - Every workflow-gated treasury entity maintains an 8-byte SQL Server `RowVersion` concurrency token used by `WorkflowPayloadBindingFactory` to detect post-approval tampering fail-closed (ADR-030).
   - `PolicyKey` and `SubjectType` values are defined as centralized constants aligned with `BIN2` binary collation semantics so policy resolution and route matching are deterministic across SQL Server and application layers.

7. **Maintenance Mode compliance via `FinancialWriteMetadata.Instance`:**
   - Every mutating Treasury API endpoint explicitly attaches `FinancialWriteMetadata.Instance` in addition to inheriting method-level `MaintenanceModeMiddleware` enforcement (ADR-033), guaranteeing uniform Maintenance Mode blocking (HTTP `503` `MAINTENANCE_MODE_ACTIVE`), write-endpoint classification, and contract test coverage.

## Consequences

- Bank-book balances and finalized reconciliation statements are provably reproducible from posted GL lines and immutable sidecar reconciliation evidence without weakening any existing `acct` SQL Server immutability trigger.
- Reusing Vouchers, Multi-Currency/FX, Approval Workflow, and Integration Platform tabular staging prevents duplicated accounting logic, duplicate parsers, and divergent approval semantics.
- Treasury reversals and bank-reconciled records remain strictly synchronized between the treasury subledger and the general ledger.
- **Local Windows 11 x64 LAN deployment constraints:** All treasury tables, SQL Server triggers, CSV/XLSX bank statement imports, matching execution, PDF/report exports, and API/Desktop workflows operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server Express (ADR-004). No cloud banking APIs, hosted SaaS aggregators, external message brokers, or Windows Server-only services are required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients manage bank accounts, cashboxes, statement imports, reconciliations, transfers, cheques, petty cash, and liquidity views exclusively through REST API endpoints.
- **ADR-004 (SQL Server Express):** All sidecar tables, `UNIQUE` constraints, CHECK constraints, and trigger `51013` run natively on SQL Server Express on Windows 11 x64.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** Cash position and bank-book balances derive from posted `acct.JournalEntryLine` rows; all monetary treasury events post atomically through the central financial posting boundary.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Sidecar reconciliation tables, trigger `51013`, and dual reversal guards in `FinancialReversalPersistence` preserve posted `JournalEntry` and `Voucher` immutability triggers (`51002`–`51007`).
- **ADR-008 (Server-side numbering):** Treasury documents allocate sequential numbers server-side using `TRF`, `BCH`, `PCR`, and `CHQ` prefixes.
- **ADR-011 & ADR-025 (Decimal precision & FX):** All monetary values, FX conversions, and base-currency approval thresholds use `decimal` (`decimal(19,3)` base currency, `MidpointRounding.ToEven`) and append-only `JournalLineCurrencyFact` rows; floating-point arithmetic is prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Governed Financial Commands enforce idempotent execution and retain posted treasury and reconciliation history permanently.
- **ADR-017 (Responsibility-based naming):** All domain types, tables, endpoints, and permanent documentation use responsibility-based domain names.
- **ADR-021 & ADR-026 (Regulated rules & tax engine):** Taxable bank charges or VAT-bearing petty cash expenses conditionally invoke the Jordan Tax Engine under effective-dated `PR-TAX` governance without hard-coding statutory tax rates.
- **ADR-022 (External integration boundary):** Bank statement CSV/XLSX ingestion reuses `IntegrationImportStagingService`, tabular readers, and `IntegrationInboxMessage` with idempotent deduplication.
- **ADR-023 & ADR-031 (Document evidence & privacy):** Bank statements, cheque scans, and receipts use hash-verified Document Management and `[privacy]` classification/retention/legal-hold controls (`JO-PDPL-FAQ`).
- **ADR-030 (Approval workflow):** Treasury approvals reuse `WorkflowApprovalGate` with base-currency `decimal(19,3)` thresholds, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.
- **ADR-033 (Maintenance Mode):** All Treasury mutating endpoints attach `FinancialWriteMetadata.Instance` and fail closed during Maintenance Mode.
