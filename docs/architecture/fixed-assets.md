# Fixed Assets Management — architecture and governance

Requirement: `ERP-009` Fixed Assets. Closure condition: Asset register cost, accumulated depreciation, and net book value reconcile to general ledger control accounts with zero unexplained difference (`0.000 JOD`), while every capitalization, period batch depreciation run, impairment adjustment, and disposal posts atomically through governed Financial Commands, preserves SQL Server immutability guards, enforces strict LIFO reversal ordering, and complies with Maker/Checker approval and Maintenance Mode invariants.

Decision authority: ADR-038, within ADR-003 (API-mediated access), ADR-004 (SQL Server Express), ADR-005 (journal lines as financial source of truth), ADR-007 (posted immutability & reversal), ADR-008 (server-side number allocation), ADR-011 (JOD precision), ADR-012 (audit separation), ADR-013 (financial command idempotency), ADR-014 (posted history retention), ADR-017 (responsibility-based naming), ADR-019 (ERP module boundaries), ADR-020 (central financial posting), ADR-021 (effective-dated regulatory rules), ADR-023 (document evidence integrity), ADR-025 (currency precision & FX), ADR-026 (Jordan Tax Engine), ADR-027 (purchasing source lifecycle), ADR-029 (organizational dimensions), ADR-030 (approval workflow engine), ADR-031 (privacy & data governance), ADR-032 (database financial immutability guards), ADR-033 (transport security & Maintenance Mode), ADR-034 (sales source lifecycle), ADR-036 (cash & treasury), and ADR-037 (inventory & warehousing).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Atomic double-entry posting & reversals | Central Financial Posting (ADR-020), `FinancialReversalPersistence`, `EfJournalStore` | Posts all fixed-asset lifecycle events (`FAC`, `FAD`, `FDS`, `FAA`), enforces `rejectFixedAssetLinkedSource`, protects `CK_JournalEntry_PostedBalance`, and blocks unbacked manual postings to active Asset Cost and Accumulated Depreciation GL accounts |
| Multi-currency rules, math & FX facts | Multi-Currency & FX (`CurrencyRules`, `CurrencyMath`, `JournalLineCurrencyFact`) | Converts foreign-currency asset acquisitions and disposal proceeds to base currency (`decimal(19,3)`, `MidpointRounding.ToEven`) and persists append-only FX facts |
| Supplier bill acquisition linkage | Purchasing & AP (ADR-027), `EfSupplierDocumentStore` | Links optional `SupplierDocumentLineId` exclusively via nullable composite `(CompanyId, SupplierDocumentLineId)` FKs on new `acct` fixed-assets tables with zero `AddColumn` on pre-existing tables, guarded against reversing bills tied to active capitalized assets |
| Non-recoverable tax capitalization | Jordan Tax Engine (`LedgerFlow.Domain.Taxes`, ADR-026) | Separates recoverable input VAT from non-recoverable input tax eligible for capitalization into gross asset cost under `PR-TAX` governance |
| Maker/checker approvals | Approval Workflow Engine (`WorkflowApprovalGate`, `WorkflowPayloadBindingFactory`, `[wf]` schema, ADR-030) | Governs impairment adjustments (`FAA`) with base-currency `decimal(19,3)` thresholds, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants |
| Organizational dimension tagging | Organizational Dimensions (ADR-029) | Tracks branch, cost-center, and project assignments across capitalizations, asset transfers, period depreciation runs, impairments, and disposals |
| Supporting documentary evidence | Document Management (`EfDocumentEvidenceGovernanceProvisioner`, ADR-023) | Extends the entity-type allowlist with `"FixedAsset"` without schema mutation to store hash-verified invoices, warranties, handover forms, and impairment appraisals |
| Posted record immutability | SQL Server storage-engine triggers (`51002`–`51016`) | Preserved unmodified on existing `acct` tables; complemented by triggers `51017`–`51019` on append-only fixed-asset ledger, depreciation-run, and lifecycle tables |
| Maintenance Mode protection | `MaintenanceModeMiddleware` & `FinancialWriteMetadata.Instance` (ADR-033) | Blocks all mutating Fixed Assets API endpoints with HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during maintenance windows |
| Reporting source classification | `LedgerReportingService.SourceType` | Classifies `FAC`, `FAD`, `FDS`, and `FAA` posted journals in General Journal, General Ledger, and Trial Balance reporting |

## Functional capabilities

Fixed Assets Management (`ERP-009`) delivers thirteen cohesive capabilities within `LedgerFlow.Domain.FixedAssets` and its persistence, application, API, and Desktop adapters:

| # | Capability | Scope & Governance Rule |
|---|---|---|
| 1 | **Asset class & category master** | Company-scoped asset classes with bilingual names/descriptions, default depreciation method (`Straight-Line` or `Declining Balance`), default useful life, salvage policy, active status, and GL account mappings (Fixed Asset Cost, Accumulated Depreciation, Depreciation Expense, Impairment Loss, Gain/Loss on Disposal). |
| 2 | **Fixed asset register & componentization** | Company-scoped asset master cards with asset code/tag, bilingual metadata, serial number, acquisition and in-service dates, gross cost, salvage value floor, useful life, lifecycle status, and parent-component hierarchy supporting componentization with independent depreciation schedules. |
| 3 | **Effective-dated cost-model policy** | Configuration-controlled strict Cost-Model policy per company governing Straight-Line and Declining Balance methods and explicitly prohibiting casual revaluation or fair-value adjustments until separate `PR-IFRS` governance. |
| 4 | **Asset capitalization (`FAC`) & non-recoverable tax capitalization** | Posts atomic capitalization journals (`Dr Fixed Asset Cost / Cr Clearing, AP Liability, or Offset`), optionally linking `SupplierDocumentLineId` via composite `(CompanyId, SupplierDocumentLineId)` FK, capitalizing eligible non-recoverable input tax while separating recoverable VAT, and converting FX amounts via `CurrencyMath` + `JournalLineCurrencyFact`. |
| 5 | **Depreciation schedule projection & pro-rata engine** | Deterministic period-by-period schedule calculation for Straight-Line and Declining Balance methods honoring placement-in-service pro-rata conventions and strict final-period salvage capping (`NetBookValue == SalvageValue`, never `< SalvageValue`). |
| 6 | **Period batch depreciation run (`FAD`)** | Executes atomic company-period depreciation posting (`Dr Depreciation Expense / Cr Accumulated Depreciation`) for all eligible active assets, guarded by filtered unique index `WHERE [Status] = 1` on `(CompanyId, AccountingPeriodId)` and empty-run rejection (`FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD`). |
| 7 | **Asset transfers (location, custodian & dimensions)** | Records immutable custody, physical location, and organizational dimension (branch, cost-center, project via ADR-029) transfers, propagating updated dimensions to subsequent depreciation and disposal postings. |
| 8 | **Impairment adjustment (`FAA`) & maker/checker approval** | Posts downward carrying-amount adjustments (`Dr Impairment Loss / Cr Accumulated Impairment / Contra-Asset`) strictly gated via `WorkflowApprovalGate` with base-currency `decimal(19,3)` threshold conversion, 8-byte `RowVersion` payload binding, and centralized `BIN2` constants. |
| 9 | **Asset disposal (`FDS`) & exact 4-leg balancing** | Posts sale, retirement, or scrap disposals with exact 4-leg balancing (emitting non-zero legs only), derecognizing gross cost and accumulated depreciation and recognizing exact gain or loss on disposal. |
| 10 | **Strict LIFO reversal & cross-module integrity guards** | Enforces chronological Last-In, First-Out reversal across `FAC`, `FAD`, `FDS`, and `FAA`; blocks generic journal reversal (`rejectFixedAssetLinkedSource`); prevents reversing supplier bills tied to active capitalized assets (`EfSupplierDocumentStore`); and blocks direct manual journals to active Asset Cost and Accumulated Depreciation GL accounts (`EfJournalStore`). |
| 11 | **Append-only fixed-asset ledger & SQL immutability (`51017`–`51019`)** | Persists immutable lifecycle and depreciation ledger entries protected at the SQL Server storage engine by triggers `51017`–`51019` without modifying pre-existing triggers (`51002`–`51016`). |
| 12 | **Asset register rollforward & GL reconciliation proof** | Produces per-class and consolidated rollforward reports (Opening Cost, Additions, Disposals, Impairments, Closing Cost, Accumulated Depreciation, Net Book Value) reconciling directly to GL control accounts with `0.000 JOD` variance. |
| 13 | **Evidence attachment, audit trail & operational governance** | Attaches hash-verified supporting evidence via the `"FixedAsset"` allowlist entry in `EfDocumentEvidenceGovernanceProvisioner` (zero schema mutation), logs immutable audit trails (ADR-012), enforces Maintenance Mode (`FinancialWriteMetadata.Instance`), and respects `[privacy]` custodian retention and legal-hold controls (ADR-031). |

## Cost-model policy

Fixed Assets Management enforces a strict **Cost Model** accounting baseline aligned with IAS 16 cost-model principles:

- **Initial measurement:** Assets are capitalized at acquisition cost plus directly attributable costs and eligible non-recoverable input taxes/duties (excluding recoverable input VAT per ADR-026), converted to company base currency (`decimal(19,3)`) via `CurrencyMath` (`MidpointRounding.ToEven`).
- **Componentization:** Major parts of an asset with distinct useful lives or consumption patterns may be registered as linked component assets under a parent asset, each maintaining its own cost, salvage value, useful life, depreciation schedule, and disposal/impairment lifecycle while rolling up for operational visibility.
- **Explicit prohibition on casual revaluation / fair-value behavior:** LedgerFlow does NOT permit ad-hoc upward revaluations, revaluation-surplus postings, or fair-value measurement overrides within this module. Introducing a revaluation model requires a separate ADR, professional accounting sign-off (`PR-IFRS`), and dedicated revaluation-reserve and impairment-reversal governance.

## Depreciation mechanics, pro-rata rules and final-period salvage capping

### Accounting effects through the single Financial Command boundary

Every financial fixed-asset event executes atomically with its double-entry general ledger journal through the central financial posting boundary (ADR-020):

| Lifecycle Event | Type / Prefix | Debit | Credit | Governance & Rounding Rule |
|---|---|---|---|---|
| **Asset Capitalization** | `15` / `FAC` | Fixed Asset Cost | Acquisition Clearing, AP Liability, or Offset | Optional nullable composite FK to `SupplierDocumentLineId`; capitalizes non-recoverable input tax; FX conversion via `CurrencyMath` + `JournalLineCurrencyFact`. |
| **Period Batch Depreciation** | `16` / `FAD` | Depreciation Expense | Accumulated Depreciation | Batch run per `(CompanyId, AccountingPeriodId)`; filtered unique index `WHERE [Status] = 1`; rejects empty runs with `FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD`. |
| **Asset Disposal** | `17` / `FDS` | Proceeds Receivable/Cash (if > 0), Accumulated Depreciation (if > 0), Loss on Disposal (if Loss > 0) | Fixed Asset Cost, Gain on Disposal (if Gain > 0) | Exact 4-leg balancing emitting non-zero legs only; derecognizes full gross cost and accumulated depreciation. |
| **Impairment Adjustment** | `18` / `FAA` | Impairment Loss | Accumulated Impairment / Contra-Asset | Strictly gated through `WorkflowApprovalGate` (`decimal(19,3)` base-currency threshold, 8-byte `RowVersion` payload binding, `BIN2` constants). |

### Straight-Line and Declining Balance calculation rules

All calculations use `decimal(19,3)` base currency rounded via `CurrencyMath` (`MidpointRounding.ToEven`):

- **Depreciable base and remaining depreciable amount:**
  $$\text{DepreciableBase} = \text{GrossCost} - \text{SalvageValue}$$
  $$\text{CurrentNBV} = \text{GrossCost} - \text{AccumulatedDepreciation} - \text{AccumulatedImpairment}$$
  $$\text{RemainingDepreciable} = \max(0.000,\; \text{CurrentNBV} - \text{SalvageValue})$$
- **Straight-Line depreciation:**
  - Standard full-period charge:
    $$\text{PeriodCharge} = \text{CurrencyMath.Round}\!\left(\frac{\text{CurrentNBV} - \text{SalvageValue}}{\text{RemainingPeriods}},\; \text{BaseScale},\; \text{MidpointRounding.ToEven}\right)$$
  - For an initial partial period (when placed in service mid-period under configured pro-rata convention), the charge is prorated by active days in the period divided by total days in the period, rounded via `CurrencyMath` (`MidpointRounding.ToEven`).
- **Declining Balance depreciation:**
  - Standard period charge using configured annual declining rate $r$ (e.g., double-declining or fixed declining percentage) over periods per year $N$:
    $$\text{PeriodCharge} = \text{CurrencyMath.Round}\!\left(\text{CurrentNBV} \times \frac{r}{N},\; \text{BaseScale},\; \text{MidpointRounding.ToEven}\right)$$
  - Prorated for partial placement-in-service periods using active days divided by period days.
- **Final-period salvage capping (hard invariant):**
  - In the final depreciable period, or in any period where $\text{PeriodCharge} \ge \text{RemainingDepreciable}$, the posted depreciation is capped strictly at $\text{RemainingDepreciable}$:
    $$\text{PostedDepreciation} = \min(\text{PeriodCharge},\; \text{CurrentNBV} - \text{SalvageValue})$$
  - This guarantees that when depreciation completes:
    $$\text{NetBookValue} = \text{SalvageValue} \quad \text{and never} \quad \text{NetBookValue} < \text{SalvageValue}$$
  - Assets whose `RemainingDepreciable == 0.000` are skipped as fully depreciated; if every asset in the company for the target period has `0.000` depreciable charge, the batch run fails closed with `FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD` so no empty or zero-amount journal can ever violate `CK_JournalEntry_PostedBalance`.

## Exact 4-leg asset disposal math (`FDS`)

When an active asset is sold, retired, or scrapped, the disposal command computes exact net book value at disposal:

$$\text{NBV} = \text{GrossCost} - \text{AccumulatedDepreciation} - \text{AccumulatedImpairment}$$
$$\text{GainOrLoss} = \text{Proceeds} - \text{NBV}$$

The balanced journal entry emits **only non-zero legs** from the four canonical disposal legs:

| Leg | Side | Account | Amount | Emission Condition |
|---|---|---|---|---|
| 1 | Debit | Proceeds Receivable / Cash / Disposal Clearing | $\text{Proceeds}$ | Emitted only when $\text{Proceeds} > 0.000$ |
| 2 | Debit | Accumulated Depreciation (and Accumulated Impairment, if distinct) | $\text{AccumulatedDepreciation} + \text{AccumulatedImpairment}$ | Emitted only when $> 0.000$ |
| 3 | Credit | Fixed Asset Cost | $\text{GrossCost}$ | Always emitted ($\text{GrossCost} > 0.000$) |
| 4a | Debit | Loss on Disposal | $\text{NBV} - \text{Proceeds}$ | Emitted only when $\text{Proceeds} < \text{NBV}$ |
| 4b | Credit | Gain on Disposal | $\text{Proceeds} - \text{NBV}$ | Emitted only when $\text{Proceeds} > \text{NBV}$ |

**Balancing identity:**
$$\text{Proceeds} + (\text{AccumDepr} + \text{AccumImpair}) + \max(0,\; \text{NBV} - \text{Proceeds}) = \text{GrossCost} + \max(0,\; \text{Proceeds} - \text{NBV})$$

- **Break-even disposal** ($\text{Proceeds} = \text{NBV}$): Neither Gain nor Loss leg is emitted.
- **Zero-proceeds scrap/retirement** ($\text{Proceeds} = 0.000$): Proceeds leg is omitted; if the asset is fully depreciated to `0.000` salvage value ($\text{NBV} = 0.000$), only Accumulated Depreciation (Dr) and Fixed Asset Cost (Cr) are emitted.
- **Zero-difference reconciliation:** Immediately after `FDS` posts, the disposed asset contributes `0.000` to active Register Cost, Accumulated Depreciation, and NBV, matching the derecognized GL control account balances with `0.000 JOD` variance.

## Persistence isolation and LIFO reversal guards

To uphold ADR-005, ADR-007, ADR-020, ADR-023, ADR-027, and ADR-032, fixed-assets persistence enforces four strict architectural boundaries:

```mermaid
flowchart TD
    A["Fixed Asset Financial Command (FAC / FAD / FDS / FAA)"] --> B["Maintenance Mode & Policy Guards"]
    B --> C{"Impairment (FAA)?"}
    C -- "Yes" --> D["WorkflowApprovalGate (RowVersion + BIN2)"]
    C -- "No" --> E["Validate LIFO / Period Uniqueness / Non-Empty Run"]
    D --> E
    E --> F{"Valid?"}
    F -- "No" --> G["Fail Closed (e.g. FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD)"]
    F -- "Yes" --> H["Append Immutable FA Ledger (Triggers 51017-51019)"]
    H --> I["Post Balanced GL Journal via Central Posting (ADR-020)"]
    I --> J["Commit Atomically (Zero-Diff Register == GL)"]
```

1. **Zero `AddColumn` on pre-existing tables + composite `(CompanyId, TargetId)` FKs + `"FixedAsset"` evidence allowlist:**
   - No migration adds columns to `Company`, `Party`, `Account`, `AccountingPeriod`, `SupplierDocument`, `SupplierDocumentLine`, `JournalEntry`, or Document Management tables.
   - All foreign keys from new `acct` fixed-assets tables to pre-existing tables use composite `(CompanyId, TargetId)` tenant-safe constraints.
   - `EfDocumentEvidenceGovernanceProvisioner` extends its entity-type allowlist with `"FixedAsset"` without any schema mutation.
2. **SQL immutability triggers (`51017`–`51019`), `rejectFixedAssetLinkedSource`, strict LIFO reversal, `EfSupplierDocumentStore` guard, and `EfJournalStore` manual posting guard:**
   - Dedicated SQL Server `UPDATE`/`DELETE` immutability triggers raising errors `51017`–`51019` protect append-only fixed-asset ledger, depreciation-run, and posted lifecycle tables while leaving triggers `51002`–`51016` completely untouched.
   - `FinancialReversalPersistence` enforces `rejectFixedAssetLinkedSource`, blocking generic journal reversal of any journal linked to `FAC`, `FAD`, `FDS`, or `FAA`.
   - **Strict LIFO reversal invariant:** Only the most recent posted lifecycle event for an asset (or latest posted period depreciation run) may be reversed; reversing an earlier event while downstream events remain posted fails closed.
   - **`EfSupplierDocumentStore` capitalized-asset reversal guard:** Attempting to reverse or void a posted supplier bill whose `SupplierDocumentLineId` is linked to an active (non-reversed) capitalized asset fails closed until the capitalization itself is reversed via governed LIFO reversal.
   - **`EfJournalStore` direct manual posting guard:** Direct manual journal entries targeting any active Fixed Asset Cost or Accumulated Depreciation GL control account are rejected fail-closed so no unbacked manual entry can break subledger-to-GL reconciliation.
3. **Filtered unique index `WHERE [Status] = 1` & empty-run rejection (`FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD`):**
   - A SQL Server filtered unique index on `(CompanyId, AccountingPeriodId) WHERE [Status] = 1` prevents duplicate posted depreciation runs per period while permitting a clean re-run after a governed LIFO reversal transitions the prior run out of `Status = 1`.
   - Batch runs with zero eligible depreciable assets fail closed with `FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD`, preventing zero-amount posted journals and preserving `CK_JournalEntry_PostedBalance`.
4. **Lockstep `FinancialDocumentType` / `JournalType` (`15..18`) and `LedgerReportingService.SourceType`:**
   - `FinancialDocumentType` and `JournalType` extend additively across `15..18` (`FAC`, `FAD`, `FDS`, `FAA`, each `<= 3` ASCII characters), synchronized with `CK_DocumentSequence_Type`, `CK_JournalEntry_Type`, and `LedgerReportingService.SourceType`.

## Mandatory verification scenarios

Every implementation and closure gate for Fixed Assets Management must verify all seven scenarios through automated domain, persistence, SQL Server, API, and end-to-end tests:

| # | Verification Scenario | Expected Fail-Closed Behavior |
|---|---|---|
| 1 | **Capitalization (`FAC`) with Supplier Bill linkage, non-recoverable tax capitalization & `EfSupplierDocumentStore` guard** | Capitalizing an asset linked to `SupplierDocumentLineId` via composite `(CompanyId, SupplierDocumentLineId)` FK capitalizes eligible non-recoverable input tax (excluding recoverable VAT), converts FX costs via `CurrencyMath` + `JournalLineCurrencyFact`, posts balanced `FAC` journals, reconciles `Register Cost == Asset Cost GL` with `0.000 JOD` variance, and blocks reversal/voiding of the linked supplier bill in `EfSupplierDocumentStore` while the capitalization remains active. |
| 2 | **Straight-Line & Declining Balance period batch depreciation (`FAD`), pro-rata & final-period salvage capping** | Period batch depreciation runs calculate exact `decimal(19,3)` Straight-Line and Declining Balance charges (`MidpointRounding.ToEven`) including pro-rata placement-in-service; in the final depreciable period, depreciation is capped at `CurrentNBV - SalvageValue` so `NetBookValue == SalvageValue` and never `< SalvageValue`, with `0.000 JOD` reconciliation variance across Cost, Accumulated Depreciation, and NBV control accounts. |
| 3 | **Filtered unique index (`WHERE [Status] = 1`), LIFO reversal re-run & empty-run rejection (`FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD`)** | Posting a second depreciation run for the same `(CompanyId, AccountingPeriodId)` while `Status = 1` fails closed; reversing the posted run via governed LIFO reversal permits a clean re-run for that period; running depreciation for a period with zero eligible depreciable assets fails closed with `FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD` without violating `CK_JournalEntry_PostedBalance`. |
| 4 | **Asset Disposal (`FDS`) exact 4-leg balancing (gain, loss, break-even & zero-proceeds scrap)** | Disposals emit only non-zero legs among Proceeds, Accumulated Depreciation, Fixed Asset Cost, and Gain/Loss on Disposal; Debits equal Credits identically across gain, loss, break-even, and scrap scenarios; and post-disposal active register totals reconcile to GL control accounts with `0.000 JOD` variance. |
| 5 | **Impairment Adjustment (`FAA`) via `WorkflowApprovalGate` & Asset Transfers with Organizational Dimensions** | Impairment adjustments (`FAA`) route through `WorkflowApprovalGate` with base-currency `decimal(19,3)` threshold conversion and centralized `BIN2` constants; tampering with a draft after approval invalidates its 8-byte `RowVersion` payload binding and blocks posting fail-closed; asset transfers record immutable location/custodian/dimension history and propagate updated branch, cost-center, and project dimensions onto subsequent `FAD`/`FDS` journal lines. |
| 6 | **SQL immutability triggers (`51017`–`51019`), `rejectFixedAssetLinkedSource`, strict LIFO reversal & `EfJournalStore` manual posting guard** | Direct SQL `UPDATE`/`DELETE` on append-only fixed-asset tables fails with error `51017`–`51019` (while triggers `51002`–`51016` remain intact); generic reversal of any `FAC`/`FAD`/`FDS`/`FAA` journal fails closed in `FinancialReversalPersistence` (`rejectFixedAssetLinkedSource`); out-of-order reversal fails closed under the strict LIFO invariant; and direct manual journal posting to any active Fixed Asset Cost or Accumulated Depreciation GL control account is rejected fail-closed in `EfJournalStore`. |
| 7 | **Zero `AddColumn` schema isolation, composite FKs, `"FixedAsset"` evidence allowlist, lockstep `15..18` mapping & Maintenance Mode** | Schema verification confirms zero `AddColumn` on pre-existing tables and composite `(CompanyId, TargetId)` tenant-safe FKs; evidence attachment succeeds for `"FixedAsset"` via `EfDocumentEvidenceGovernanceProvisioner` without schema mutation; `FinancialDocumentType`/`JournalType` (`15..18`: `FAC`, `FAD`, `FDS`, `FAA`) align with `CK_DocumentSequence_Type`, `CK_JournalEntry_Type`, and `LedgerReportingService.SourceType`; and all mutating Fixed Assets endpoints attach `FinancialWriteMetadata.Instance` and return HTTP `503` (`MAINTENANCE_MODE_ACTIVE`) during Maintenance Mode. |

## Compliance boundaries and local LAN constraints

- **IFRS accounting policy review (`PR-IFRS`, ADR-021):** LedgerFlow implements the strict Cost Model (Straight-Line and Declining Balance depreciation, componentization, salvage value flooring, impairment write-downs, and 4-leg disposal derecognition) in technical alignment with IAS 16 and IAS 36 principles, while explicitly prohibiting casual revaluation/fair-value behavior. Technical implementation alone does not constitute statutory IFRS certification; any production or market-facing IFRS compliance claim requires completion of the `PR-IFRS` external professional review checkpoint.
- **Tax depreciation and non-recoverable input tax governance (`PR-TAX`, ADR-021, ADR-026):** Separation of recoverable input VAT from non-recoverable input tax capitalized into asset cost relies on effective-dated rules in the Jordan Tax Engine. Statutory tax-depreciation schedules or income-tax deductibility rules remain subject to `PR-TAX` professional review before statutory production activation.
- **Market-ready release claim control (`PR-MARKET`):** End-to-end Jordan market-ready product claims combining Fixed Assets, Purchasing, Sales, Inventory, Tax, Treasury, and Financial Reporting remain gated by the integrated `PR-MARKET` checkpoint.
- **Jordan PDPL privacy governance (`JO-PDPL-FAQ`, ADR-031):** Asset custodian identities, transfer handover records, impairment approvers, and attached documentary evidence respect `[privacy]` classification, retention (`EligibleForDispositionReview` without auto-deleting immutable posted history), and active legal-hold controls.
- **Local Windows 11 x64 LAN deployment (ADR-004):** All fixed-assets persistence, composite tenant-safe foreign keys, filtered unique indexing, SQL Server immutability triggers (`51017`–`51019`), batch depreciation execution, reconciliation queries, Document Management storage, and API/WPF Desktop workflows operate entirely on-premises on Windows 11 x64 with SQL Server Express. No cloud services, external job schedulers, or Windows Server-only components are required.
