# Purchasing and Accounts Payable — capability map and coverage

Requirement: `ERP-001` Purchasing & AP. Closure condition: AP aging and the supplier subledger reconcile exactly to the general-ledger payable control.

Decision authority: ADR-027, within ADR-019 (module boundaries), ADR-020 (central financial posting), ADR-025 (currency) and ADR-026 (tax).

## Existing foundations consumed

| Need | Existing capability | Use |
|---|---|---|
| Supplier identity, dual role, tax registration, default payable account | Party master (`Supplier`, `Both`) | purchasing profile attaches to the Party |
| Supplier creation maker/checker | workflow policy `supplier-create` | unchanged |
| Supplier document Journal with input tax | shared tax document composer | supplier document composition delegates to it |
| Supplier payment posting | payment vouchers | settlement extends allocation to open items |
| Supplier statement | Reporting supplier statement | reused; enriched with document references |
| Payable control reconciliation | Reporting AP reconciliation | extended with open-item aging |
| Foreign-currency settlement | shared FX realization arithmetic | consumed by settlement |
| Approval and evidence | workflow gate, document evidence | consumed by purchasing documents |

## Coverage

| Area | Item | Delivery | Status |
|---|---|---|---|
| Master data | supplier individual/company, tax registration | Party master | EXISTING |
| Master data | local/international, currency, payment terms, credit limit, matching policy | purchasing profile saved through the purchasing operations service with rowversion concurrency and audit | IMPLEMENTED (service, store, API; Desktop screen loads by id, posts and reverses) |
| Master data | dual-role suppliers through Party semantics | profile requires `Supplier` or `Both` | DOMAIN RULES |
| Transactions | purchase requisition | create, submit, approve/reject (not by the requester), cancel, convert to order | IMPLEMENTED (service + store) |
| Transactions | request for quotation | not required by current product scope | NOT APPLICABLE (documented) |
| Transactions | purchase order | create (optionally from an approved requisition), submit, approve (not by the creator; workflow policy `purchase-order-approve` when configured), issue, cancel (only without progress), close | IMPLEMENTED (service + store) |
| Transactions | goods/service receipt | receipts against issued orders within the over-receipt tolerance; order status derived from line fulfilment | IMPLEMENTED (service + store) |
| Transactions | supplier invoice, cash/credit purchase | supplier document draft, governed posting and reversal | IMPLEMENTED (service, store, API; Desktop screen loads by id, posts and reverses) |
| Transactions | purchase return, debit/credit notes | supplementary invoice and credit note posted against the original invoice; invoice reversal blocked while adjustments are posted | IMPLEMENTED (service + store) |
| Transactions | landed/related charges | posted as unmatched charge lines of a supplier document; capitalization into inventory cost belongs to the Inventory stage | IMPLEMENTED (expensed/charged) / DEFERRED (capitalization) |
| Transactions | supplier advances, payment allocation | posted payment vouchers and credit notes allocated to open supplier invoices; unallocated payments stay as supplier credit (advances); allocations released, never edited | IMPLEMENTED (service, store, API; Desktop screen loads by id, posts and reverses) |
| Reporting | AP aging | as-of aging by due date (not due, 1–30, 31–60, 61–90, over 90) with unapplied payments and credit notes | IMPLEMENTED |
| Reporting | supplier statement, confirmations | existing statement, extended | EXISTING / PLANNED |
| Controls | three-way and two-way matching | matching rules enforced at draft and re-enforced atomically at posting against the observed invoiced quantity | ENFORCED |
| Controls | duplicate supplier invoice fingerprint | identity rules and two unique indexes | DOMAIN RULES + DATABASE ENFORCED |
| Controls | maker/checker, attachment evidence | workflow policy `supplier-document-post` bound to document row version and payload; evidence attached to the posting journal entry in the Desktop screen | MAKER/CHECKER ENFORCED / EVIDENCE PLANNED |
| Controls | tax and currency integration | shared tax posting core (activation, open tax period, tax facts); supplier documents and settlements in base currency | TAX ENFORCED / FX BLOCKED (see decision) |
| Accounting | AP control, expense/inventory/asset/tax through the single journal path | supplier documents post through the shared tax document journal path (TX/RX numbering, period lock, command idempotency, audit) — no second ledger | IMPLEMENTED |
| Closure | AP aging and supplier subledger equal to GL | aging net open items compared per supplier with the payable control balance; differences reported, not hidden | IMPLEMENTED (report) / closure gate in final slice |

Persistence: [Purchasing source persistence](../database/purchasing-source-persistence.md).
