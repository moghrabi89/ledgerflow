# ERP Accounting Domain Blueprint

## Authority and scope

This blueprint governs the additive ERP accounting domain while preserving the completed LedgerFlow V1 accounting kernel. It is subordinate to accepted ADRs, especially ADR-005, ADR-007, ADR-013, ADR-019 and ADR-020.

It covers the registered ERP requirements `ERP-001` through `ERP-023` at architecture/acceptance level. It does not mark any business module Implemented.

## Financial truth

Posted/Reversed Journal history remains the only financial source of truth. No purchasing, sales, tax, treasury, inventory, fixed-assets, payroll, FX, close, budgeting or BI capability may create a competing ledger.

Every financially material source transaction follows:

```text
source state
-> validation
-> approval/workflow where applicable
-> accounting posting definition
-> idempotent financial command
-> atomic balanced Journal
-> attributable audit
-> source-to-Journal linkage
-> subsystem-to-GL reconciliation
-> report lineage
```

Posted financial payload is immutable in the normal path. Correction uses governed reversal and a new correct transaction where needed.

## Bounded domains and accounting responsibility

| Capability | Source/subledger responsibility | Accounting effect boundary | Mandatory reconciliation |
|---|---|---|---|
| Purchasing & AP | supplier obligations, invoices, returns, settlements | AP control, expense/inventory/asset/tax entries through central posting | supplier subledger/AP aging = GL control |
| Sales & AR | customer invoices, returns, receipts/settlements | AR/cash, revenue and tax through central posting | customer subledger/AR aging = GL control |
| Tax | effective-dated tax determination and tax subledger | tax control accounts only through central posting | tax subledger/report = GL tax controls |
| Treasury | bank/cash books and reconciliation evidence | adjustments/settlements through explicit commands | bank book/reconciliation = GL |
| Inventory | quantities, valuation layers and warehouse movement | inventory/COGS/adjustment posting | inventory valuation = inventory GL |
| Fixed Assets | register, capitalization, depreciation, disposal | asset/depreciation/disposal posting | asset register = cost/accumulated depreciation/NBV GL |
| Multi-Currency | transaction/base currency, rate provenance, realization/revaluation | FX gain/loss and base-currency effects | currency balances/revaluation = GL |
| Payroll | payroll register, liabilities and settlements | payroll expense/liability/settlement posting | payroll register/liabilities = GL |
| Closing | close checklist, adjustments and controlled period transition | explicit closing/adjusting commands | configured subsystem reconciliations zero-difference |
| Financial Statements | approved mapping over posted truth | no independent posting | statements = Trial Balance/mapping |
| Budgeting | plans/scenarios only | never actual Journal entries | taxonomy alignment with actuals |
| BI | operational read models/KPIs | never financial authority | lineage to approved module facts/posted Journal |

## Shared dimensions

Cost Center, Department, Branch, Project and approved Profit Center semantics are shared dimensions. Historical V1 postings remain readable when dimensions are introduced. New required dimension semantics must use safe migration/default/backfill rules and cannot silently reinterpret existing Journal lines.

## Party and control accounts

Supplier/customer roles use the controlled Party model and compatible same-company control accounts. Source modules must not bypass AR/AP control-account rules or introduce independent customer/supplier balances that cannot reconcile to GL.

## Currency

JOD retains three-decimal business precision. Foreign-currency support records transaction currency, base currency, rate source/provenance and the rate governing each accounting event. Money is decimal; float/double is prohibited for accounting amounts. ADR-025 centralizes currency scale, the base-units-per-transaction-unit quote convention, twelve-decimal exchange-rate precision, explicit inversion and `MidpointRounding.ToEven`; feature modules may not define private FX arithmetic.

Realized settlement arithmetic is shared across future AR/AP and Treasury source modules. Each partial settlement releases the governed proportional base carrying amount; the final settlement releases the exact remaining carrying amount so rounding cannot strand a residual. For receivables, signed realized gain/loss equals settlement base amount minus carrying amount released; for payables the sign is reversed. Positive means Gain and negative means Loss. Settlement modules remain responsible for routing these effects through the central idempotent financial-command boundary; the realization engine itself is not a ledger and does not post independently.

Period-end revaluation is a persisted FX source lifecycle over existing Posted AR/AP currency facts. A revaluation with a financial effect posts one balanced `FXR-*` Journal through the central financial persistence boundary; a zero-difference run is stored as `NoEffect` without a zero Journal. A source currency fact may have only one active revaluation effect. The effect must be reversed through the FX lifecycle before that exposure can be revalued again. The reversal creates one exact-opposite `RX-*` Journal and deactivates the source effect; it never edits the prior Journal. Company-scoped RunKey plus canonical RequestHash prevents the same economic run from being duplicated under a new CommandId.

## Period, numbering, concurrency and retry

- closed periods reject financial posting;
- official numbering remains server-side;
- editable drafts use rowversion or an approved equivalent;
- every retryable financial write defines canonical material identity and durable outcome;
- duplicate retry/concurrency financial effects are stop-the-line defects.

## Regulatory and policy configuration

Tax, payroll/statutory and other regulated calculation parameters are versioned, effective-dated and source-attributed. New versions do not rewrite posted historical accounting.

### Tax rules engine

Tax determination is the shared `LedgerFlow.Domain.Taxes` capability defined by ADR-026. Tax codes carry explicit direction (Output/Input), treatment (Standard, ZeroRated, Exempt, OutOfScope, Special) and supply location (Domestic, Import, Export). Rate versions are Active/Draft/Withdrawn, effective-dated with inclusive boundaries, non-overlapping per code and source-attributed; resolution fails closed outside every active interval.

Line calculation supports exclusive and inclusive pricing at the currency business scale using the ADR-025 rounding rule. The derived amount is always a difference, so `net + tax = gross` and `recoverable + non-recoverable = tax` without residual. Credit and debit adjustments reuse the rate version effective on the original tax point; a credit carries the exact opposite signed effect. Document and subledger totals are sums of line-rounded amounts.

The engine calculates and classifies only. Purchasing, Sales and other source modules post tax through the central financial posting boundary, and tax-subledger totals must reconcile to GL tax-control accounts. No Jordan rate or treatment is embedded in code; production configuration requires refreshed authority and the PR-TAX checkpoint.

Tax posting fails closed without a fresh tax regime activation (authority and PR-TAX references, at most 366 days of validity) and outside one open, non-overlapping tax period (`Open`, `Closed`, `Filed`). Posted tax documents are reversed only through the governed tax-document reversal, which links every reversal tax fact to its original. The tax subledger is reproduced from posted tax facts by posting date, with signed credit and reversal effects. The server exposes tax document posting and reversal, tax period administration, the activation gate and the subledger behind dedicated permissions: Tax.Documents.Post, Tax.Documents.Reverse, Tax.Periods.Manage, Tax.Activation.Manage and Tax.Reports.View.

## Purchasing source rules

Purchasing source rules (ADR-027) attach supplier purchasing terms to the existing `Supplier`/`Both` Party, govern requisition and purchase-order lifecycles, bound receipts and supplier invoices by over/under-receipt and price-variance tolerances (two-way or three-way), and identify duplicate supplier invoices by normalized number and fingerprint. Supplier invoices, supplementary invoices and credit notes are composed through the shared tax document composer with input direction; credit purchases credit the payable control with the supplier Party, cash purchases credit cash or bank. Supplier statements and the payable control reconciliation remain the existing Reporting capabilities; aging, open-item settlement and FX settlement extend them. The capability map and coverage are kept in `docs/architecture/purchasing-and-payables.md`.

## Sales & AR source rules

Sales & AR source rules (ADR-034) attach customer sales terms and credit-limit policy to the existing `Customer`/`Both` Party, govern quotation and sales-order lifecycles with maker/checker segregation of duties, enforce credit exposure limits and identify duplicate customer documents by normalized number and SHA-256 fingerprint. Customer invoices, debit/supplementary notes and credit notes/returns are composed through the shared `TaxDocumentComposer` with output direction; credit sales debit the receivable control with the customer Party, cash sales debit cash or bank, and posted records are protected by SQL Server immutability guards (ADR-032). Open-item settlement allocates posted Receipt Vouchers (`"R"`) and credit notes without creating a second ledger, leaving unallocated receipts as customer advances; customer statements, AR aging and zero-difference receivable control reconciliation extend the existing Reporting capabilities. The capability map and coverage are kept in `docs/architecture/sales-and-receivables.md`.

## Source state versus accounting state

Business lifecycle, workflow state, external-integration state and accounting state are distinct. Examples include invoice approval versus posting, JoFotara submission versus local accounting, bank matching versus adjustment posting, and payroll calculation versus payroll posting.

## Reporting and close

Statutory/accounting reports derive from posted Journal truth plus approved mappings and controlled module facts. Every material balance provides drill-down to source evidence where in scope. Close cannot succeed with unexplained subsystem/GL differences.

## Stop-the-line accounting conditions

Release or module closure is blocked by unbalanced Journal, duplicate financial effect, unauthorized posting/reversal, posted-history mutation, unexplained Trial Balance/control-account difference, stale approval after material payload change, tax-to-GL difference, or destructive migration of financial history.

## Traceability

The owning implementation stage for each `ERP-xxx` requirement must extend this blueprint with code, migration, API, UI, test and exact-SHA evidence without weakening these invariants.


### Currency / FX administration surface

The server exposes company-scoped currency master, exchange-rate registry and FX revaluation lifecycle routes behind dedicated permissions: Currencies.View, Currencies.Manage, Fx.Revaluation.View, Fx.Revaluation.Post and Fx.Revaluation.Reverse. Currency precision is created once and historical meaning is never changed through an edit/delete path. Exchange-rate provenance is append-only.

The Desktop surface supports currency state administration, rate recording, revaluation history and governed reversal. It intentionally does not provide manual revaluation posting based on internal fact identifiers; future AR/AP/Treasury modules will construct exposure inputs from their owned source state and call the same governed application boundary.
