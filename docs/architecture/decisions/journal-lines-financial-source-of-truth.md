# Posted JournalEntryLine records are the financial source of truth.

- **ID:** ADR-005
- **Status:** Accepted

## Context

Avoid parallel balance systems and guarantee report reconciliation.

## Decision

Posted JournalEntryLine records are the financial source of truth..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

Accounting/report tests derive balances from posted journal lines.
