# Cash, Banking and Treasury — architecture and governance

Requirement: `ERP-007` Cash & Treasury. Closure condition: Bank-book balance and reconciliation statement are reproducible from evidence, while every monetary treasury event posts atomically through governed Financial Commands, preserves SQL Server immutability guards, enforces multi-currency integrity, and complies with Maker/Checker approval and Maintenance Mode invariants.

Decision authority: ADR-036, within ADR-003 (API-mediated access), ADR-004 (SQL Server Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-008 (server-side number allocation), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-020 (central financial posting), ADR-021 (effective-dated regulatory rules), ADR-022 (external integration boundary), ADR-023 (document evidence integrity), ADR-025 (currency precision & FX), ADR-026 (Jordan Tax Engine), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), and ADR-033 (transport security & Maintenance Mode).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Standard cash/bank receipts & payments | Core Accounting Vouchers (`acct.Voucher`, `acct.VoucherLine`) & Account flags | Reused directly for customer/supplier/general cash and bank receipts and payments; no parallel voucher engine |
| Atomic double-entry posting & reversals | Central Financial Posting (ADR-020) & `FinancialReversalPersistence` | Posts all treasury economic events (`TRF`, `BCH`, `PCR`, `CHQ`) and enforces dual reversal guards |
| Multi-currency rules, math & FX facts | Multi-Currency & FX (`CurrencyRules`, `CurrencyMath`, `JournalLineCurrencyFact`) | Validates bank/cashbox currency rules, performs `MidpointRounding.ToEven` conversions, and persists append-only FX facts |
| Bank statement file ingestion | Integration Platform (`IntegrationImportStagingService`, `CsvIntegrationTabularReader`, `XlsxIntegrationTabularReader`, `IntegrationInboxMessage`) | Parses, stages, deduplicates, and audits imported CSV/XLSX bank statements |
| Maker/checker approvals | Approval Workflow Engine (`WorkflowApprovalGate`, `WorkflowPayloadBindingFactory`, `[wf]` schema) | Governs high-value transfers, replenishments, cheque actions, and reconciliations with base-currency `decimal(19,3)` thresholds and 8-byte `RowVersion` binding |
| Supporting documentary evidence | Document Management (ADR-023) | Stores hash-verified bank statement files, cheque scans, deposit slips, and petty cash receipts |
| Conditional tax calculation | Jordan Tax Engine (`LedgerFlow.Domain.Taxes`, `JournalLineTaxFact`) | Applied conditionally when bank charges/fees or petty cash expenses carry VAT/GST under `PR-TAX` governance |
| Posted record immutability | SQL Server storage-engine triggers (`51002`–`51007`) | Preserved unmodified on `acct` tables; complemented by trigger `51013` on finalized sidecar reconciliation tables |
| Maintenance Mode protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` | Blocks all mutating Treasury API endpoints with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during maintenance windows |

## Functional capabilities

Cash, Banking and Treasury delivers fifteen cohesive capabilities within `LedgerFlow.Domain.Treasury` and its persistence, application, API, and Desktop adapters:

| # | Capability | Scope & Governance Rule |
|---|---|---|
| 1 | **Bank account master registry** | Company-scoped bank accounts with bank/branch metadata, account number/IBAN, currency code, active status, and mandatory `1:1` `UNIQUE (CompanyId, GlAccountId)` mapping to a Chart of Accounts bank GL account. |
| 2 | **Cashbox & petty cash register** | Company-scoped cashboxes with custodian identity, currency code, imprest ceiling, and mandatory `1:1` `UNIQUE (CompanyId, GlAccountId)` mapping (disjoint from bank account GL mappings). |
| 3 | **Bank statement tabular import** | Imports CSV and XLSX bank statements exclusively through `IntegrationImportStagingService`, `CsvIntegrationTabularReader`, `XlsxIntegrationTabularReader`, and `IntegrationInboxMessage` with idempotent duplicate detection and statement balance validation. |
| 4 | **Automated & manual matching engine** | Matches imported bank statement lines against posted `acct.JournalEntryLine` rows for the bank account's `GlAccountId` using deterministic rules (`1:1`, `1:N`, and `N:1` groups) without mutating posted GL rows. |
| 5 | **Bank reconciliation statement & finalization** | Computes the reproducible reconciliation proof (statement closing balance, deposits in transit, outstanding payments, and GL book balance), locks finalized `BankReconciliation` and `BankReconciliationMatch` records via SQL trigger `51013`, and produces auditable reconciliation statements. |
| 6 | **Bank charges & bank interest posting** | Posts bank fees, service charges, and earned/charged interest atomically through governed Financial Commands (`BCH` prefix), with optional conditional tax decomposition when VAT/GST applies. |
| 7 | **Inter-account & bank/cash transfers** | Posts bank-to-bank, bank-to-cash, and cash-to-bank transfers atomically via governed Financial Commands (`TRF` prefix), supporting same-currency and cross-currency transfers with `CurrencyRules`, `CurrencyMath`, and `JournalLineCurrencyFact`. |
| 8 | **Post-dated cheques (PDCs) lifecycle** | Tracks incoming (customer) and outgoing (supplier) cheques across registration, deposit/presentation, clearing, bounce/dishonor, and pre-clearing cancellation, posting every accounting state transition atomically via `CHQ` Financial Commands. |
| 9 | **Petty cash imprest & replenishments** | Manages custodian petty cash floats, tracks expense vouchers against imprest ceilings, and posts replenishments atomically from a funding bank/cash account via governed Financial Commands (`PCR` prefix). |
| 10 | **Multi-currency treasury protection** | Rejects base-currency voucher postings targeting non-base-currency bank accounts fail-closed and emits append-only `JournalLineCurrencyFact` records on all FX treasury postings. |
| 11 | **Maker/checker workflow gating** | Routes governed treasury commands through `WorkflowApprovalGate` using base-currency `decimal(19,3)` threshold conversion, 8-byte `RowVersion` exact payload binding, and centralized `BIN2` `PolicyKey`/`SubjectType` constants. |
| 12 | **Dual reversal & immutability guards** | Enforces `JOURNAL_BANK_RECONCILED` in `FinancialReversalPersistence` to block reversing bank-reconciled journals/vouchers and blocks direct journal bypass reversals of treasury-owned journals. |
| 13 | **Evidence attachment & audit traceability** | Links bank statement files, cheque images, transfer confirmations, and petty cash receipts via Document Management (ADR-023) with immutable hashes and full audit trails (ADR-012). |
| 14 | **Real-time cash position** | Aggregates current liquidity strictly from posted `acct.JournalEntryLine` balances per mapped `BankAccount` and `Cashbox`, broken down by account and currency with base-currency equivalents. |
| 15 | **Short-horizon cash flow forecast** | Projects expected short-term liquidity (e.g., 7/14/30/60/90-day buckets) by combining current posted cash/bank balances with scheduled PDC maturities, open AR/AP due dates, and approved pending treasury transfers/replenishments. |

## Persistence isolation

To uphold ADR-005, ADR-007, ADR-020, and ADR-032, treasury persistence is strictly isolated from mutable edits on posted accounting tables:

1. **Sidecar reconciliation tables & SQL trigger `51013`**:
   - Reconciliation headers (`BankReconciliation`) and line-level match links (`BankReconciliationMatch`) reside in dedicated sidecar tables referencing `(CompanyId, BankAccountId)`, imported statement lines, and posted `acct.JournalEntryLine` rows.
   - Once a `BankReconciliation` is finalized, a dedicated SQL Server immutability trigger raising error `51013` blocks any `UPDATE` or `DELETE` on the finalized reconciliation header and its `BankReconciliationMatch` rows.
   - Posted `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.Voucher`, and `acct.VoucherLine` tables are **never** updated to record reconciliation status; existing SQL Server immutability triggers (`51002`–`51007`) remain intact and unmodified.
2. **1:1 GL account ownership**:
   - `BankAccount` and `Cashbox` enforce `UNIQUE (CompanyId, GlAccountId)` at the database layer (and domain/persistence validation guarantees no GL account is mapped to both a bank account and a cashbox), preventing ambiguous or overlapping bank-book balances.
3. **Additive document and journal types**:
   - `FinancialDocumentType` and `JournalType` are extended additively, updating `CK_DocumentSequence_Type` and `CK_JournalEntry_Type` without altering historical enum values or existing posted records.
   - Server-side numbering (ADR-008) allocates `<= 3`-character ASCII prefixes: `TRF`, `BCH`, `PCR`, and `CHQ`.
4. **Dual reversal guards in `FinancialReversalPersistence`**:
   - **Reconciled guard:** Any attempt to reverse a posted `JournalEntry` or `Voucher` whose lines are linked to an active or finalized `BankReconciliationMatch` fails closed with `JOURNAL_BANK_RECONCILED`.
   - **Treasury ownership guard:** Any attempt to reverse a treasury-owned journal (`TRF`, `BCH`, `PCR`, `CHQ`) directly through the generic journal reversal path is blocked fail-closed; reversal must proceed through the owning treasury command so subledger status and GL reverse atomically.
5. **Concurrency & Maintenance Mode**:
   - Workflow-gated treasury records carry an 8-byte SQL Server `RowVersion` column for `WorkflowPayloadBindingFactory` exact payload binding (ADR-030).
   - Every mutating Treasury API endpoint attaches `FinancialWriteMetadata.Instance` for Maintenance Mode compliance (ADR-033).

## Bank statement import and matching engine

### Tabular ingestion via Integration Platform

Bank statements arrive as local CSV or XLSX exports downloaded from commercial banks and are ingested without any cloud dependency:

1. The API endpoint accepts the uploaded file and delegates parsing and staging to `IntegrationImportStagingService` using `CsvIntegrationTabularReader` or `XlsxIntegrationTabularReader`.
2. Each statement payload is deduplicated idempotently through `IntegrationInboxMessage` (keyed by company, bank account, statement period/number, and content hash) so re-uploading the same file cannot duplicate statement lines.
3. Staged lines are validated for currency match against `BankAccount.CurrencyCode`, valid dates, decimal monetary precision (`CurrencyRules`), and running/closing balance consistency before committing the `BankStatement` and `BankStatementLine` records.

### GL-anchored matching and reconciliation proof

- **Book population:** The reconciliation workspace loads **all** posted `acct.JournalEntryLine` rows for the bank account's mapped `GlAccountId` up to the reconciliation statement date (covering Receipt/Payment Vouchers, AR/AP settlements, `TRF` transfers, `BCH` charges/interest, `CHQ` cheque clearings, and governed manual journals).
- **Deterministic matching:** The matching engine supports:
  - **1:1 exact and rule-assisted matching** (same signed amount, matching cheque/reference number, and date within configured tolerance);
  - **1:N and N:1 group matching** (e.g., batched deposit slips or split settlement vouchers matching a single statement line, or vice versa) where the sum of statement-line amounts equals the sum of matched GL-line amounts to the exact currency scale (`0.000` variance).
- **No double-matching:** Database uniqueness and domain invariants prevent any `BankStatementLine` or `acct.JournalEntryLine` from being matched twice across active or finalized reconciliations.
- **Reproducible proof:** Finalization verifies that:
  $$\text{Statement Closing Balance} + \text{Deposits in Transit} - \text{Outstanding Payments} = \text{GL Book Balance}$$
  Unrecorded bank charges or interest discovered during reconciliation are never injected silently; the operator posts them through the governed `BCH` Financial Command, after which the resulting posted `acct.JournalEntryLine` becomes eligible for matching.

## Post-dated cheque (PDC) lifecycle

Post-dated cheques are tracked as governed treasury instruments with distinct incoming (customer receipt) and outgoing (supplier payment) flows. Every accounting transition posts a balanced `CHQ` journal atomically through the central financial posting boundary without mutating prior posted journals:

```mermaid
stateDiagram-v2
    [*] --> Registered : PDC recorded (Incoming or Outgoing)
    Registered --> Cancelled : Cancelled prior to deposit/presentation
    Registered --> DepositedOrPresented : Submitted to bank on/after maturity
    DepositedOrPresented --> Cleared : Bank clears cheque (CHQ clearing journal)
    DepositedOrPresented --> Bounced : Bank dishonors cheque (CHQ bounce journal)
    Bounced --> DepositedOrPresented : Governed re-presentation (if permitted)
    Bounced --> Cancelled : Written off / replaced via governed settlement
```

### Lifecycle accounting guarantees

- **Clearing (`Cleared`):** Moves the cheque amount atomically between the PDC clearing/receivable-payable control account and the mapped `BankAccount.GlAccountId` via a governed `CHQ` Financial Command (emitting `JournalLineCurrencyFact` when in a foreign currency).
- **Dishonor / Bounce (`Bounced`):** Posts an explicit, balanced `CHQ` bounce/reversal entry restoring the party receivable or payable exposure and recording any separately governed bank return fee (`BCH`) without mutating the original posted receipt or payment journal.
- **Immutability & audit:** Every transition records actor identity, timestamp, bank reference, and optional cheque-scan evidence in Document Management (ADR-023).

## Cash position and short-horizon forecast

### Real-time cash position

- **Source of truth:** Derived exclusively from posted `acct.JournalEntryLine` rows across every active `BankAccount` and `Cashbox` mapped via `UNIQUE (CompanyId, GlAccountId)` (ADR-005).
- **Multi-currency presentation:** Displays native currency balances alongside base-currency (`JOD`, `decimal(19,3)`) equivalents computed via `CurrencyMath` using posted `JournalLineCurrencyFact` and effective exchange rates.
- **Reproducibility:** Because cash position queries posted GL lines directly, the sum of all mapped bank and cashbox positions reconciles identically to the Cash and Bank section of the Trial Balance.

### Short-horizon cash flow forecast

- **Operational projection boundary:** The short-horizon forecast is explicitly labeled as an operational liquidity projection — never a statutory ledger balance.
- **Deterministic inputs:** Starts from the current posted cash position and projects net liquidity across configurable short-term horizons (e.g., 7, 14, 30, 60, and 90 days) using:
  - **Expected inflows:** Maturing incoming PDCs (`Registered` / `DepositedOrPresented`) and open AR customer invoices by due date;
  - **Expected outflows:** Maturing outgoing PDCs, open AP supplier bills by due date, and approved pending treasury transfers or petty cash replenishments.
- **Currency normalization:** Foreign-currency projected items are translated to base currency (`decimal(19,3)`) via `CurrencyMath` using the latest active effective-dated rate, with source currency amounts preserved for per-currency liquidity inspection.

## Mandatory verification scenarios

Every implementation and closure gate for Cash, Banking and Treasury must verify all eight scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Verification Scenario | Expected Fail-Closed Behavior |
|---|---|---|
| 1 | **Reconciliation immutability & SQL trigger `51013`** | Finalized `BankReconciliation` and `BankReconciliationMatch` rows reject direct SQL `UPDATE`/`DELETE` with error `51013`; existing posted `JournalEntry`, `JournalEntryLine`, `Voucher`, and `VoucherLine` triggers (`51002`–`51007`) remain intact and unmodified. |
| 2 | **Dual reversal guards (`JOURNAL_BANK_RECONCILED` & treasury-owned bypass)** | Attempting to reverse a bank-reconciled journal or voucher fails closed with `JOURNAL_BANK_RECONCILED`; attempting direct generic journal reversal of a treasury-owned journal (`TRF`, `BCH`, `PCR`, `CHQ`) is blocked in `FinancialReversalPersistence`. |
| 3 | **Multi-currency bank protection & FX fact emission** | Posting a base-currency voucher to a non-base-currency bank account fails closed; posting a valid FX treasury transaction validates via `CurrencyRules`, computes exact `CurrencyMath` (`MidpointRounding.ToEven`) amounts, and persists append-only `JournalLineCurrencyFact` rows. |
| 4 | **1:1 GL account uniqueness & GL-anchored reconciliation completeness** | Binding a second `BankAccount` or `Cashbox` to an already-mapped `(CompanyId, GlAccountId)` fails via `UNIQUE (CompanyId, GlAccountId)`; bank reconciliation includes all posted `acct.JournalEntryLine` rows for that GL account and reproduces the exact GL trial balance. |
| 5 | **Idempotent tabular statement import & balanced matching** | Re-importing an identical CSV/XLSX bank statement via `IntegrationImportStagingService` and `IntegrationInboxMessage` deduplicates cleanly without duplicate lines; `1:1`, `1:N`, and `N:1` matched groups require zero variance and reject double-matching. |
| 6 | **PDC full lifecycle (clearing & bounce/dishonor)** | Incoming and outgoing PDCs transition through deposit/presentation to `Cleared` or `Bounced` via governed `CHQ` Financial Commands with balanced GL entries, atomic subledger state, and zero mutation of prior posted journals. |
| 7 | **Workflow approval threshold conversion & stale-payload rejection** | Foreign-currency treasury drafts convert to base currency `decimal(19,3)` for `WorkflowApprovalGate` routing using centralized `BIN2` `PolicyKey`/`SubjectType` constants; modifying a draft after approval invalidates its 8-byte `RowVersion` payload binding and blocks posting fail-closed. |
| 8 | **Maintenance Mode enforcement on all Treasury mutating endpoints** | Every Treasury mutating API endpoint carries `FinancialWriteMetadata.Instance` and returns HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) when `Operations:MaintenanceMode` is enabled, while read-only cash position, forecast, and reconciliation queries remain available. |

## Compliance, privacy, and local LAN constraints

- **Jordan PDPL privacy governance (`JO-PDPL-FAQ`, ADR-031):** Bank account numbers, IBANs, counterparty names, cheque drawer/payee details, petty cash custodian identities, and attached documentary evidence (bank statements, cheque scans, receipts) are governed by the `[privacy]` runtime. Records carry appropriate classification tiers (such as `Confidential` or `Sensitive Personal`), inherit retention rules that transition to `EligibleForDispositionReview` rather than auto-deleting immutable posted accounting history, and honor active legal holds and governed data-subject request workflows.
- **Conditional tax governance (`PR-TAX`, ADR-021, ADR-026):** Pure liquidity movements (inter-account transfers, cheque clearings, and cash replenishments) are non-taxable. Whenever a bank charge/fee or petty cash expense carries VAT/GST, Treasury delegates calculation and provenance to the Jordan Tax Engine (`LedgerFlow.Domain.Taxes`, `JournalLineTaxFact`), which remains subject to effective-dated `PR-TAX` professional review governance before statutory production use.
- **Local Windows 11 x64 LAN deployment (ADR-004):** All treasury persistence, SQL Server triggers (`51013` and `51002`–`51007`), CSV/XLSX statement import staging, reconciliation matching, Document Management storage, and API/WPF Desktop workflows run entirely on-premises on Windows 11 x64 with SQL Server Express. No cloud banking connectors, hosted aggregators, or Windows Server-only dependencies are required.
