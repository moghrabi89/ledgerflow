# Purchasing source lifecycle, matching and supplier documents reuse the shared accounting foundations

- **ID:** ADR-027
- **Status:** Accepted

## Context

Purchasing and Accounts Payable (ERP-001) completes the source-to-pay lifecycle. LedgerFlow already owns several foundations that purchasing must consume rather than copy (ADR-019, ADR-020):

- the Party master with `Supplier` / `Both` roles, default payable account, tax registration and the governed supplier-creation approval policy;
- the shared tax document composer, which already composes a balanced input-tax Journal with a payable-control counterparty and Party (ADR-026);
- payment vouchers, which post supplier settlements through the central financial command boundary;
- the supplier statement and the payable control-account reconciliation in Reporting, derived from posted Journal truth;
- the shared FX realization arithmetic for AR/AP settlement (ADR-025);
- the workflow approval gate and document evidence services.

What does not yet exist is the purchasing source state: supplier purchasing terms, requisitions, purchase orders, receipts, supplier documents with due dates, matching and duplicate control. Without one governed rule set, tolerance boundaries, duplicate detection and supplier-document composition would diverge between persistence, posting, API and Desktop.

## Decision

Purchasing source rules live in `LedgerFlow.Domain.Purchasing` and have no infrastructure dependency.

### Supplier purchasing terms

- A purchasing profile belongs only to a Party whose role is `Supplier` or `Both`; dual-role suppliers keep one Party identity.
- The profile records origin (`Local`, `International`), default currency, net payment terms (0–365 days), an optional non-negative credit limit at the currency scale, the default matching mode and the matching tolerance.
- The due date of a credit supplier document is the invoice date plus the net terms; a cash purchase is due on its invoice date.

### Source lifecycle

- Requisition: `Draft → PendingApproval → Approved → ConvertedToOrder`, with `Rejected → Draft` and cancellation before conversion.
- Purchase order: `Draft → PendingApproval → Approved → Issued → PartiallyReceived → Received → Closed`. Receipts are accepted only while `Issued` or `PartiallyReceived`. An order with receipts is never cancelled; it is closed (short-closed when partially received).
- Source state is distinct from accounting state. No lifecycle transition implies a Journal.
- A request for quotation is not introduced: current product scope does not require it. It can be added later as a pre-order source state without changing these rules.

### Matching

- Tolerances (over-receipt, under-receipt, unit-price variance) are 0–100 with four decimals; quantities have four decimals and unit prices six.
- Receipts are cumulative and accepted up to the ordered quantity plus the over-receipt allowance; the boundary itself is accepted.
- A line is `Received` from the ordered quantity minus the under-receipt allowance.
- Three-way matching limits cumulative invoiced quantity to cumulative received quantity. Two-way matching (services) limits it to the ordered quantity plus the over-receipt allowance. Both bound the absolute unit-price variance. `NotRequired` is for direct supplier documents without an order.

### Supplier documents and duplicate control

- Supplier document kinds map onto the shared tax adjustment kinds: `Invoice → Original`, `SupplementaryInvoice → Debit`, `CreditNote → Credit` (purchase returns and supplier credit notes). Adjustments reference the original invoice date and reuse its rate version.
- Composition delegates to the shared tax document composer with input direction. Credit settlement uses the payable control account and the supplier Party; cash settlement uses a cash/bank account without a payable Party. A credit note cannot be cash-settled.
- The supplier invoice number is normalized to upper-case letters and digits. The fingerprint is SHA-256 over company, supplier, normalized number, invoice date, currency and gross amount (six fixed decimals, invariant culture). An equal fingerprint is an exact replay; the same supplier and normalized number with a different fingerprint is a reused number. The posting boundary refuses or routes both; neither is accepted silently.

### Purchasing operations

- Requisitions, purchase orders and goods receipts change state only through the purchasing operations service; each change checks the lifecycle table, the caller's expected row version and writes an audit event.
- Approving or rejecting a requisition and approving a purchase order are refused for the user who raised the document. Purchase order approval additionally requires an approved workflow instance when the `purchase-order-approve` policy is configured, bound to the order row version, number, supplier, currency, total and line count.
- A purchase order takes its matching mode and tolerances from the supplier's active purchasing profile (a profile that does not require matching yields two-way matching), is denominated in the company base currency, and converts an approved requisition in the same transaction.
- A goods receipt is accepted only for an issued or partially received order and only within the over-receipt tolerance; the order becomes partially received or received from the line fulfilment. An order with receipts or invoices cannot be cancelled; it is closed instead.
- Document numbers are entered by the user and are unique per company; operational documents do not consume financial journal numbers.

### Supplier document posting

- A supplier document is recorded as a Draft, then posted and reversed only through the shared tax document posting core. The core runs the journal, tax facts, numbering, period lock, tax activation and open tax period checks, command idempotency and audit; the purchasing store adds a completion step inside the same database transaction.
- The completion step moves the document from Draft to Posted (or Posted to Reversed) only when its row version equals the one the caller observed, links the journal, and moves the order-line invoiced quantity only when it still equals the value read in that transaction. Any failure rolls the whole posting back, so a journal never exists without its source document state, and the reverse.
- Matching is re-evaluated at posting against the current invoiced quantity, so two drafts cannot together over-invoice a line. Credit notes reduce the invoiced quantity and may not exceed it; reversals restore it.
- An invoice cannot be reversed while a posted supplementary invoice or credit note references it.
- Posting a Draft is gated by the workflow policy `supplier-document-post`, bound to the row version and the fingerprint, kind, settlement, supplier, settlement account, gross amount and due date. With no policy configured, posting is not gated.
- Credit documents credit the payable control account with the supplier as Party; cash documents credit the cash or bank account without a Party. Documents are in the company base currency; foreign-currency suppliers are settled in the settlement slice.
- Landed and related charges are recorded as unmatched charge lines; capitalizing them into inventory cost is left to the Inventory stage.

### Supplier settlement and aging

- Payments are made with the existing payment voucher (payable control line with the supplier as Party). Settlement does not post again: an allocation links a posted payment voucher or a posted credit note to a posted credit-terms invoice or supplementary invoice, so the subledger matches without a second ledger entry.
- An allocation may not exceed the open amount of the document or the unallocated amount of its source, may not precede either date, and is released (with a release date) instead of being edited or deleted. A payment voucher or supplier document cannot be reversed while active allocations use it.
- Unallocated payment amounts are supplier advances or credits on account. The aging report is computed as of a date from posting dates, allocation and release dates and reversal posting dates, and compares each supplier's net open items with the payable control balance; any difference (for example manual journals or opening balances) is reported, not absorbed.
- Foreign-currency supplier documents are not admitted yet: the shared tax document core posts in base currency only. FX realization on settlement therefore has no exposure to realize; it is blocked until foreign-currency tax document posting is designed, and the existing FX realization arithmetic is to be reused then.

### Reused, not re-implemented

Supplier statements and the payable control reconciliation remain the existing Reporting capabilities over posted Journal truth. Payable aging, open-item settlement and foreign-currency settlement extend those capabilities and the shared FX realization arithmetic; they are not duplicated in this module.

## Consequences

- Persistence, posting, API and Desktop consume these rules.
- Every financial effect still flows through the central financial posting path (ADR-020).
- Tolerances, payment terms and credit limits are governed configuration, not code constants; no Jordan-specific value is asserted.
- Mutation gates anchor the over-receipt boundary and the due-date calculation.
