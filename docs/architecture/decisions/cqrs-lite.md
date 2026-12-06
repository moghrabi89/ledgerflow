# Use CQRS-lite without Event Sourcing.

- **ID:** ADR-009
- **Status:** Accepted

## Context

Separate commands/queries where useful without unnecessary event infrastructure.

## Decision

Use CQRS-lite without Event Sourcing..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

Architecture review guards against duplicate accounting engines.
