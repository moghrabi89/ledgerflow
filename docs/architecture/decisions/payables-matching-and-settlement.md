# Payables matching, duplicate control and settlement are shared deterministic domain rules

- **ID:** ADR-027
- **Status:** Accepted

## Context

Purchasing and Accounts Payable must complete the source-to-pay lifecycle without creating a second ledger (ADR-019, ADR-020). The controls that decide whether a receipt, a supplier invoice or a payment may proceed are accounting-sensitive: an incorrect tolerance boundary, a missed duplicate or a payment over-allocation produces a wrong liability. These decisions must therefore be pure, reproducible and testable without a database, and every later persistence, posting, API and Desktop surface must consume the same rules.

No Jordan-specific tolerance, payment term or tax treatment is asserted by this decision. Tolerances are configuration supplied per company or per supplier; tax comes from ADR-026; rounding follows ADR-025.

## Decision

Matching, duplicate detection, settlement allocation, aging, statement and reconciliation rules live in `LedgerFlow.Domain.Purchasing` and have no infrastructure dependency.

### Three-way matching

- A match tolerance has an over-receipt percentage, an under-receipt percentage and a unit-price variance percentage. Each is between 0 and 100 with at most four decimals.
- Quantities have at most four decimals; unit prices at most six.
- A receipt is accepted only while cumulative received quantity does not exceed the ordered quantity plus the over-receipt allowance. The boundary itself is accepted.
- A line is `Received` once cumulative receipts reach the ordered quantity minus the under-receipt allowance, `OverReceived` above the over-receipt ceiling, `PartiallyReceived` between, and `Open` before any receipt.
- A supplier invoice line matches only while cumulative invoiced quantity does not exceed cumulative received quantity, and only while the absolute unit-price difference to the order price stays within the price variance allowance. Partial invoicing is supported by cumulative quantities.

### Duplicate supplier invoice control

- The invoice number is normalized to upper-case letters and digits only.
- The fingerprint is a SHA-256 hash over company, supplier, normalized number, invoice date, currency and gross amount (six fixed decimals, invariant culture).
- The same fingerprint is an exact replay. The same supplier with the same normalized number but a different fingerprint is a reused number. Both are decisions the posting boundary must refuse or route to review; neither is silently accepted.

### Settlement

- A payment allocates only to open payables in the same currency, never above an item's open amount, never in total above the payment, at most once per document, and at the currency scale.
- Any unallocated remainder is a supplier advance, not a silent discard.
- Automatic allocation settles the earliest due date first, then document number, then document identity, so the result is deterministic.

### Aging, statement and reconciliation

- Aging buckets are Current (not yet due or due on the as-of date), 1–30, 31–60, 61–90 and over 90 days past due, computed per supplier and per currency; currencies are never summed together.
- A supplier statement is an opening balance plus dated credits and debits with a running balance; each entry carries exactly one non-negative side.
- Reconciliation is exact: subledger balance, aging total and the general-ledger AP control balance must agree with no tolerance.

## Consequences

- Persistence, posting, API and Desktop work consume these rules and may not re-implement them.
- Posting still goes through the single central journal path (ADR-020); these rules only decide eligibility and allocation.
- Tolerance values, payment terms and approval thresholds remain governed configuration, not code constants.
- Mutation gates anchor the receipt boundary and the aging current boundary.
