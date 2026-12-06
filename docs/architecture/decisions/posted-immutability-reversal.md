# Posted financial records are immutable; corrections use reversal.

- **ID:** ADR-007
- **Status:** Accepted

## Context

Preserve auditability and historical integrity.

## Decision

Posted financial records are immutable; corrections use reversal..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

DB/API tests reject mutation; reversal tests prove opposite effect.
