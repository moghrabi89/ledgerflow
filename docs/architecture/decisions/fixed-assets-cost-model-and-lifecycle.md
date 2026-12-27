# Fixed assets cost-model accounting, depreciation engine and lifecycle boundary

- **ID:** ADR-038
- **Status:** Accepted

## Context

Fixed Assets Management (`ERP-009`) governs asset classes, the fixed asset register, componentization, asset capitalization (manual or linked to supplier bills), effective-dated cost-model depreciation policy, period batch depreciation runs, asset transfers (location, custodian, and organizational dimensions), impairment adjustments, asset disposals, and fixed-assets-to-GL reconciliation. Its closure guarantee is that asset register cost, accumulated depreciation, and net book value reconcile to general ledger control accounts with zero unexplained difference at all times.

LedgerFlow already provides the accounting, multi-currency, purchasing, tax, approval, document-evidence, privacy, immutability, and operational foundations that Fixed Assets Management must consume rather than duplicate (ADR-005, ADR-007, ADR-008, ADR-011, ADR-012, ADR-013, ADR-014, ADR-019, ADR-020, ADR-021, ADR-023, ADR-025, ADR-026, ADR-027, ADR-029, ADR-030, ADR-031, ADR-032, ADR-033, ADR-034, ADR-036, ADR-037):

- **Core Accounting & General Ledger** owns `acct.JournalEntry`, `acct.JournalEntryLine`, Chart of Accounts control accounts, accounting periods, server-side document numbering, and SQL Server storage-engine immutability triggers (`51002`–`51016`).
- **Central Financial Posting** (ADR-020) enforces balanced, idempotent, period-checked double-entry posting, `CK_JournalEntry_PostedBalance`, and governed reversals (`FinancialReversalPersistence`).
- **Multi-Currency & FX** (ADR-025) provides `CurrencyRules`, `CurrencyMath` (`MidpointRounding.ToEven` at currency business scale), and append-only `JournalLineCurrencyFact` persistence.
- **Jordan Tax Engine** (ADR-026) distinguishes recoverable input VAT from non-recoverable input tax eligible for capitalization into asset acquisition cost under effective-dated rules (`PR-TAX`).
- **Purchasing & AP** (ADR-027) owns supplier documents and lines (`SupplierDocumentLine`) without embedding fixed-asset lifecycle columns inside commercial source tables.
- **Document Management** (ADR-023) provides hash-verified evidence storage governed by `EfDocumentEvidenceGovernanceProvisioner`.
- **Approval Workflow Engine** (ADR-030) provides `WorkflowApprovalGate` and `WorkflowPayloadBindingFactory` in the `[wf]` schema for maker/checker routing, delegation, and exact payload binding.
- **Organizational Dimensions** (ADR-029) provides branch, cost-center, and project tagging across posted financial lines.
- **Transport Security & Maintenance Mode** (ADR-033) enforces fail-closed write blocking (`FinancialWriteMetadata.Instance`) during maintenance windows across financial write endpoints.

Without an explicit cost-model and lifecycle boundary, casual revaluation or fair-value behavior could be introduced without statutory governance, rounding drift could push net book value below salvage value, duplicate or empty period depreciation runs could either double-depreciate assets or violate `CK_JournalEntry_PostedBalance`, out-of-order reversals or supplier bill voids could orphan capitalized assets, direct manual journal postings to active Asset Cost or Accumulated Depreciation GL accounts could permanently break subledger-to-GL reconciliation, or `AddColumn` migrations could couple pre-existing tables to fixed-asset persistence.

## Decision

Fixed Assets Management is implemented as a dedicated domain and subledger module (`LedgerFlow.Domain.FixedAssets` and its persistence, application, API, and Desktop adapters) enforcing perpetual asset lifecycle accounting through the single governed Financial Command boundary (ADR-020).

### Strict Cost-Model baseline and prohibition on casual revaluation

- **Supported depreciation methods:** LedgerFlow implements the strict **Cost Model** baseline supporting **Straight-Line** and **Declining Balance** depreciation methods, governed by configured useful life, salvage/residual value floor, and **componentization support** (allowing major separable components of a parent asset to carry independent useful lives, salvage values, and depreciation schedules).
- **Effective-dated and configuration-controlled:** Asset-class defaults and depreciation policies are configuration-controlled per company and stamped onto each asset and posted lifecycle event.
- **Explicit prohibition on casual revaluation / fair-value behavior:** Ad-hoc upward revaluations, revaluation surplus postings, or fair-value model adjustments are strictly prohibited in this baseline. Any future revaluation-model capability requires a separate Architecture Decision Record, dedicated professional accounting review governance (`PR-IFRS`), and explicit revaluation-reserve and impairment-reversal controls.

### Perpetual asset lifecycle accounting via the single Financial Command boundary

Every fixed-asset lifecycle event with financial impact MUST execute atomically through a governed Financial Command routed through the central financial posting boundary (ADR-020) with command idempotency (ADR-013), server-side numbering (ADR-008), and audit logging (ADR-012):

- **Asset Capitalization (`FAC`):** Posts **Dr Fixed Asset Cost / Cr Acquisition Clearing, AP Liability, or Offset**, optionally linking a `SupplierDocumentLineId` via a nullable composite `(CompanyId, SupplierDocumentLineId)` foreign key. Eligible non-recoverable input tax is capitalized into gross asset cost while recoverable input VAT remains separated per the Jordan Tax Engine (ADR-026). Foreign-currency acquisition costs convert to company base currency (`decimal(19,3)`) via `CurrencyMath` (`MidpointRounding.ToEven`) with append-only `JournalLineCurrencyFact` emission.
- **Period Batch Depreciation (`FAD`):** Posts **Dr Depreciation Expense / Cr Accumulated Depreciation** across all eligible active assets for a target open accounting period, honoring pro-rata placement-in-service rules, organizational dimensions, and final-period salvage capping.
- **Asset Disposal (`FDS`):** Posts an exact **4-leg balanced journal** emitting **non-zero legs only**:
  1. **Dr Proceeds Receivable / Cash / Disposal Clearing** (emitted only when disposal proceeds > `0.000`)
  2. **Dr Accumulated Depreciation** (emitted only when accumulated depreciation > `0.000`)
  3. **Cr Fixed Asset Cost** (gross capitalized cost of the disposed asset)
  4. **Dr Loss on Disposal** OR **Cr Gain on Disposal** (emitted only when disposal proceeds differ from Net Book Value; omitted when proceeds equal Net Book Value)
- **Impairment Adjustment (`FAA`):** Posts **Dr Impairment Loss / Cr Accumulated Impairment (or Accumulated Depreciation / Impairment Contra-Asset)** reducing carrying amount to recoverable amount (never below `0.000`), strictly governed through `WorkflowApprovalGate` (ADR-030) using base-currency `decimal(19,3)` threshold conversion, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.
- **Asset Transfers:** Records immutable location, custodian, and organizational dimension (branch, cost-center, and project via ADR-029) reassignments. Transfers preserve gross cost and accumulated depreciation continuity and propagate updated organizational dimensions onto all subsequent depreciation and disposal postings (emitting balanced dimension reclassification entries where cross-dimension or cross-control-account reassignment applies).

### Zero-difference reconciliation invariant and final-period salvage capping

- **Zero-difference reconciliation invariant:** At all times across every company and fixed-asset GL control account:
  $$\sum \text{Asset Register Cost} = \text{Fixed Asset Cost Control GL Account Balance}$$
  $$\sum \text{Asset Register Accumulated Depreciation} = \text{Accumulated Depreciation Control GL Account Balance}$$
  $$\sum \text{Asset Register Net Book Value} = \text{Fixed Asset Cost GL} - \text{Accumulated Depreciation GL}$$
  with `0.000 JOD` unexplained variance.
- **Final-period salvage capping:** All monetary amounts use `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`). Whenever a period's computed depreciation (under Straight-Line or Declining Balance) would cause an asset's carrying amount to fall below its configured `SalvageValue`, or in the final depreciable period, the depreciation amount is capped at `CurrentNetBookValue - SalvageValue` so that:
  $$\text{NetBookValue} = \text{SalvageValue} \quad \text{and never} \quad \text{NetBookValue} < \text{SalvageValue}$$

### Resolution of the four core architectural invariants

1. **Zero `AddColumn` on pre-existing tables, composite `(CompanyId, TargetId)` tenant-safe FKs, and `EfDocumentEvidenceGovernanceProvisioner` allowlist extension:**
   - Fixed-assets persistence MUST NOT execute `AddColumn` or alter any pre-existing tables (`Company`, `Party`, `Account`, `AccountingPeriod`, `SupplierDocument`, `SupplierDocumentLine`, `JournalEntry`, or Document Management tables).
   - Every reference from new `acct` fixed-assets tables to pre-existing entities is modeled as a composite `(CompanyId, TargetId)` tenant-safe foreign key, preventing cross-tenant references at the relational layer.
   - Supporting evidence attachments (vendor invoices, warranties, handover forms, impairment appraisals) are enabled by extending the `EfDocumentEvidenceGovernanceProvisioner` allowlist to include `"FixedAsset"` without any schema mutation.

2. **SQL immutability triggers (`51017`–`51019`), `rejectFixedAssetLinkedSource`, strict LIFO reversal invariant, `EfSupplierDocumentStore` guard, and `EfJournalStore` direct manual posting guard:**
   - Dedicated SQL Server storage-engine immutability triggers raising errors `51017`–`51019` block `UPDATE` and `DELETE` on append-only fixed-asset ledger, depreciation-run, and posted lifecycle tables while leaving all existing `acct` triggers (`51002`–`51016`, ADR-032, ADR-036, ADR-037) completely untouched.
   - `FinancialReversalPersistence` enforces `rejectFixedAssetLinkedSource`, blocking direct generic journal reversal of any journal linked to a fixed-asset lifecycle event (`FAC`, `FAD`, `FDS`, `FAA`) so subledger register state and GL control accounts can never diverge.
   - **Strict LIFO reversal invariant:** Fixed-asset lifecycle events MUST be reversed strictly in Last-In, First-Out chronological order (for example, a disposal must be reversed before reversing the preceding depreciation or impairment; a later depreciation run must be reversed before an earlier depreciation run; and capitalization cannot be reversed while any posted depreciation, impairment, or disposal exists for that asset).
   - **`EfSupplierDocumentStore` capitalized-asset reversal guard:** Reversing or voiding a posted supplier document is rejected fail-closed whenever any of its `SupplierDocumentLineId` rows is linked to an active (non-reversed) capitalized fixed asset.
   - **`EfJournalStore` direct manual posting guard:** `EfJournalStore` rejects direct manual journal postings targeting any active Fixed Asset Cost or Accumulated Depreciation GL control account fail-closed; only governed Fixed Asset Financial Commands (`FAC`, `FAD`, `FDS`, `FAA`) may post to those accounts.

3. **Filtered unique index `WHERE [Status] = 1` on `(CompanyId, AccountingPeriodId)` and empty-run rejection (`FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD`):**
   - The period batch depreciation run table enforces a SQL Server filtered unique index on `(CompanyId, AccountingPeriodId) WHERE [Status] = 1` (Posted). This prevents duplicate posted depreciation runs for the same company and accounting period while allowing a clean re-run after a governed LIFO reversal transitions the prior run out of `Status = 1`.
   - **Empty-run rejection:** Executing a period depreciation batch when zero eligible assets have a positive depreciable amount fails closed with `FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD`, preventing zero-line or zero-amount posted journals and preserving the SQL Server `CK_JournalEntry_PostedBalance` constraint.

4. **Lockstep extension of `FinancialDocumentType`, `JournalType`, and `LedgerReportingService.SourceType`:**
   - `FinancialDocumentType` and `JournalType` are extended additively in lockstep across integer values `15..18`, accompanied by matching updates to SQL Server `CK_DocumentSequence_Type` and `CK_JournalEntry_Type` CHECK constraints and `LedgerReportingService.SourceType` mappings.
   - Server-side document numbering (ADR-008) uses deterministic, `<= 3`-character ASCII prefixes:
     - `15` / `FAC` — Fixed Asset Capitalization
     - `16` / `FAD` — Fixed Asset Period Depreciation
     - `17` / `FDS` — Fixed Asset Disposal
     - `18` / `FAA` — Fixed Asset Impairment Adjustment

## Consequences

- Asset register gross cost, accumulated depreciation, and net book value reconcile deterministically to Fixed Asset Cost and Accumulated Depreciation GL control accounts with `0.000 JOD` variance, and depreciation never breaches the salvage value floor.
- Pre-existing accounting, purchasing, sales, treasury, inventory, and document-management tables and SQL Server immutability triggers (`51002`–`51016`) remain completely unmodified.
- Active Fixed Asset Cost and Accumulated Depreciation GL accounts are protected against unbacked manual journals at the persistence boundary (`EfJournalStore`), supplier bills linked to capitalized assets cannot be reversed out from under the register (`EfSupplierDocumentStore`), and lifecycle reversals enforce strict LIFO ordering.
- Filtered unique indexing (`WHERE [Status] = 1`) guarantees single-posting idempotency per period while permitting clean re-runs after governed reversal, and `FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD` protects `CK_JournalEntry_PostedBalance`.
- **Local Windows 11 x64 LAN deployment constraints:** All fixed-asset tables, composite tenant-safe foreign keys, filtered unique indexes, SQL Server immutability triggers (`51017`–`51019`), batch depreciation calculations, reconciliation queries, and API/Desktop workflows operate entirely on-premises on Windows 11 x64 workstations/LAN hosts with SQL Server Express (ADR-004). No cloud services, external schedulers, or Windows Server-only components are required.

## Compliance with platform invariants

- **ADR-003 (API-mediated access):** Desktop clients manage asset classes, the asset register, capitalizations, depreciation runs, transfers, impairments, disposals, and reconciliation reports exclusively through REST API endpoints.
- **ADR-004 (SQL Server Express):** All new `acct` fixed-assets tables, composite `(CompanyId, TargetId)` foreign keys, filtered unique index `WHERE [Status] = 1`, CHECK constraints, and triggers `51017`–`51019` run natively on SQL Server Express on Windows 11 x64.
- **ADR-005 & ADR-020 (Journal source of truth & central posting):** All financial fixed-asset events (`FAC`, `FAD`, `FDS`, `FAA`) post atomically through the central financial posting boundary; asset register totals reconcile identically to posted `acct.JournalEntryLine` balances on Fixed Asset Cost and Accumulated Depreciation control accounts.
- **ADR-007 & ADR-032 (Posted immutability & SQL guards):** Append-only fixed-asset ledger tables, triggers `51017`–`51019`, `rejectFixedAssetLinkedSource`, strict LIFO reversal, the `EfSupplierDocumentStore` capitalized-asset guard, and the `EfJournalStore` manual posting guard preserve end-to-end immutability without altering triggers `51002`–`51016`.
- **ADR-008 (Server-side numbering):** Fixed-asset documents allocate sequential numbers server-side using `<= 3`-character ASCII prefixes `FAC`, `FAD`, `FDS`, and `FAA`.
- **ADR-011 & ADR-025 (Decimal precision & FX):** Acquisition costs, non-recoverable tax capitalization, depreciation, impairment, salvage floors, and 4-leg disposal math use `decimal(19,3)` base currency with `CurrencyMath` (`MidpointRounding.ToEven`) and append-only `JournalLineCurrencyFact` persistence; floating-point arithmetic is prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Governed Fixed Asset Financial Commands enforce idempotent execution, full audit trails, and permanent retention of posted lifecycle history.
- **ADR-017 (Responsibility-based naming):** All domain types, tables, endpoints, and permanent documentation use responsibility-based domain names without stage or phase identifiers.
- **ADR-021 & ADR-026 (Regulated rules & tax engine):** Non-recoverable input tax capitalization and useful-life/depreciation-rate governance rely on effective-dated rules (`PR-TAX`, `PR-IFRS`) without hard-coding statutory tax depreciation schedules.
- **ADR-023 & ADR-031 (Document evidence & privacy):** Supporting invoices, handover records, and appraisal reports attach via the `"FixedAsset"` allowlist entry in `EfDocumentEvidenceGovernanceProvisioner` without schema mutation, and custodian identities respect `[privacy]` retention and legal-hold controls.
- **ADR-027 (Purchasing integration):** Optional `SupplierDocumentLineId` links reside strictly as nullable composite `(CompanyId, SupplierDocumentLineId)` FKs on new `acct` fixed-assets tables with zero `AddColumn` on pre-existing tables, paired with the `EfSupplierDocumentStore` capitalized-asset reversal guard.
- **ADR-029 (Organizational dimensions):** Asset capitalizations, transfers, depreciation runs, impairments, and disposals propagate branch, cost-center, and project dimensions onto posted journal lines.
- **ADR-030 (Approval workflow):** Impairment adjustments (`FAA`) delegate maker/checker approval to `WorkflowApprovalGate` with base-currency `decimal(19,3)` thresholds, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants.
- **ADR-033 (Maintenance Mode):** All mutating Fixed Assets API endpoints attach `FinancialWriteMetadata.Instance` and fail closed with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode.
