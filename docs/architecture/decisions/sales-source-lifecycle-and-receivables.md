# Sales source lifecycle, credit control, and receivables settlement

- **ID:** ADR-034
- **Status:** Accepted

## Context

Sales and Accounts Receivable (`ERP-002`) completes the order-to-cash lifecycle. LedgerFlow already owns core accounting and platform foundations that sales must consume rather than duplicate (ADR-019, ADR-020):

- the Party master with `Customer` / `Both` roles, default receivable account, tax registration and governed customer-creation controls;
- the shared `TaxDocumentComposer`, which already composes a balanced output-tax Journal with a receivable-control counterparty and Party (ADR-026);
- Receipt Vouchers (`"R"`), which post customer collections through the central financial command boundary;
- the customer statement and receivable control-account reconciliation in Reporting, derived from posted Journal truth (ADR-005, ADR-006);
- the shared FX realization arithmetic for AR/AP settlement (ADR-025);
- the policy-driven approval workflow engine (ADR-030) and document evidence services (ADR-023);
- SQL Server storage-engine immutability guards for posted financial records (ADR-032).

What does not yet exist is the sales source state: customer sales profiles and credit terms, quotations, sales orders, customer documents with due dates, credit limit enforcement, duplicate document detection, and open-item receivables settlement and aging. Without one governed rule set, lifecycle transitions, credit exposure checks, duplicate detection and customer-document composition would diverge across persistence, posting, API and Desktop surfaces.

## Decision

Sales source rules live in `LedgerFlow.Domain.Sales` and have no infrastructure dependency.

### Customer sales profile and credit terms

- A customer sales profile belongs only to a Party whose role is `Customer` or `Both`; dual-role counterparties keep one Party identity.
- The profile records customer origin (`Local`, `International`), default currency, net payment terms (0–365 days), an optional non-negative credit limit at the currency business scale, and the governed credit limit enforcement policy.
- The due date of a credit-terms customer document is the invoice date plus the net payment terms; a cash sale is due on its invoice date.

### Quotation and sales order lifecycles with segregation of duties

- Quotation: `Draft → PendingApproval → Approved → Sent → Accepted → ConvertedToOrder`, with `Rejected → Draft`, expiration before acceptance, and cancellation before conversion.
- Sales order: `Draft → PendingApproval → Approved → Confirmed → PartiallyInvoiced → Invoiced → Closed`. Invoicing is accepted only while `Confirmed` or `PartiallyInvoiced`. An order with posted invoices is never cancelled; it is short-closed instead.
- Source state is distinct from accounting state. No quotation or sales order lifecycle transition creates a Journal entry.
- Segregation of duties: approving or rejecting a quotation and approving a sales order are refused for the user who created or submitted the document. Governed workflow policies (such as `sales-order-approve` and `customer-document-post`) bind to the document row version and material payload when configured.
- Operational document numbers are unique per company and do not consume server-allocated financial journal numbers (ADR-008).

### Customer document kinds and output-tax delegation

- Customer document kinds map onto the shared tax adjustment kinds (ADR-026): `Invoice → Original`, `DebitNote` / `SupplementaryInvoice → Debit`, and `CreditNote → Credit` (sales returns and customer credit notes). Adjustments reference the original invoice date and reuse its effective-dated rate version.
- Financial composition delegates to the shared `TaxDocumentComposer` with `Output` direction — no second ledger is created (ADR-005, ADR-020).
- Credit-terms customer documents debit the receivable control account with the customer Party; cash-settled documents debit a cash or bank account without a receivable Party. A credit note cannot be cash-settled.
- Customer documents are recorded as Drafts, then posted and reversed exclusively through the central financial posting boundary (`TX`/`RX` numbering, period lock, tax regime activation, open tax period, command idempotency and attributable audit).
- An invoice cannot be reversed while a posted credit note or debit/supplementary adjustment references it.

### Credit limit enforcement policy

- Credit exposure is evaluated for credit-terms customer documents (and optionally at order confirmation) against the customer's active sales profile credit limit, combining current net open receivable exposure (open credit invoices and debit notes minus unapplied receipts and credit notes) plus the pending document's gross amount.
- Enforcement behavior is governed configuration rather than a hardcoded constant: policy distinguishes within-limit acceptance, advisory warning, hard block, or workflow-gated override when exposure exceeds the configured limit.
- Cash-settled customer documents do not consume customer credit exposure.

### Duplicate document fingerprint

- The customer document number is normalized to upper-case letters and digits.
- The deterministic fingerprint is SHA-256 over company, customer, normalized document number, invoice date, currency and gross amount (six fixed decimals, invariant culture).
- An equal fingerprint identifies an exact replay; the same company, customer and normalized number with a different fingerprint identifies a reused number conflict. The posting boundary refuses or routes both; neither is accepted silently.

### Subledger settlement and customer advances

- Customer collections are posted through existing Receipt Vouchers (`"R"`, receivable control line with the customer as Party). Settlement does not post a second ledger entry: an allocation links a posted Receipt Voucher (`"R"`) or a posted customer credit note/return to a posted credit-terms customer invoice or debit/supplementary note.
- An allocation may not exceed the open amount of the target document or the unallocated amount of its source, may not precede either posting date, and is released (with a release date) rather than edited or deleted.
- A Receipt Voucher or customer document cannot be reversed while active allocations reference it.
- Unallocated Receipt Voucher amounts represent customer advances or credits on account.
- Foreign-currency customer documents remain gated until foreign-currency tax document posting is enabled; when admitted, settlement consumes the shared FX realization arithmetic (ADR-025) without private FX math.

### AR aging and zero-difference GL reconciliation

- AR aging is computed as of a requested date from posting dates, allocation and release dates, and reversal posting dates, bucketed by due date (not due, 1–30, 31–60, 61–90, over 90) alongside unapplied receipts and credit notes.
- Reconciliation compares each customer's net open subledger balance with the general-ledger receivable control balance (ADR-006); any difference (for example manual journals or opening balances) is reported explicitly and never hidden or absorbed. Zero unexplained difference between customer subledger, AR aging and GL receivable control is the mandatory closure invariant for `ERP-002`.

### SQL Server immutability guards

- Customer document persistence extends the SQL Server storage-engine immutability posture established by ADR-032:
  - `AFTER UPDATE, DELETE` triggers on customer document headers block deletion of posted or reversed records and block all column modifications except the single governed `Posted → Reversed` status transition while every immutable financial, party, date, amount and journal-link column remains unchanged.
  - `AFTER UPDATE, DELETE` triggers on customer document lines block any update or delete of line rows belonging to a posted or reversed parent document.
  - Triggers fail closed and roll back the offending transaction.

### Reused, not re-implemented

Party master (`Customer`/`Both`), `TaxDocumentComposer` (`Output`), Receipt Vouchers (`"R"`), customer statements and receivable control reconciliation in Reporting, FX realization arithmetic (ADR-025), approval workflow (ADR-030) and document evidence (ADR-023) remain the single shared capabilities consumed by Sales & AR.

## Consequences

- Persistence, posting, settlement, API and Desktop surfaces consume `LedgerFlow.Domain.Sales` rules.
- Every financially material sales event flows through the central idempotent financial posting path (ADR-020).
- Credit limits, payment terms, enforcement modes and workflow thresholds are governed configuration, not code constants; no jurisdiction-specific tax rate or statutory threshold is embedded in code.
- Targeted mutation testing gates anchor due-date calculation, credit-limit boundary evaluation, fingerprint determinism and allocation/aging invariants.

## Compliance with V1 invariants

- **ADR-005 (Journal lines source of truth):** Sales subledger tables track operational state and open-item settlement only; posted/reversed Journal lines remain the sole financial authority.
- **ADR-006 (Party subledger & control accounts):** Credit sales and Receipt Vouchers (`"R"`) post to compatible same-company AR control accounts with the customer Party, preserving exact GL reconciliation.
- **ADR-007 & ADR-032 (Posted immutability & reversal):** Posted customer documents are immutable at both the application boundary and SQL Server trigger boundary; corrections use governed reversals and credit/debit notes.
- **ADR-008 (Server-side numbering):** Financial journals retain server-side numbering; operational sales numbers remain independent.
- **ADR-011 & ADR-025 (Decimal precision):** All monetary amounts use `decimal` at the governed currency scale (`MidpointRounding.ToEven`); floating-point types are prohibited.
- **ADR-012, ADR-013 & ADR-014 (Audit, idempotency & retention):** Posting and reversal run through idempotent financial commands with attributable audit events and immutable history retention.
- **ADR-017 (Responsibility-based naming):** All namespaces, entities, tables, routes and permanent documentation use responsibility-based domain names.
