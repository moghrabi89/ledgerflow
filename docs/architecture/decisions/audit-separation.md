# Accounting AuditEvent is separate from technical logging.

- **ID:** ADR-012
- **Status:** Accepted

## Context

Business/security evidence needs independent append-only semantics.

## Decision

Accounting AuditEvent is separate from technical logging..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

Integration tests validate same-transaction attribution.
