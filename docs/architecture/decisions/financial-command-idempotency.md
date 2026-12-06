# Financial commands use CommandId + RequestHash + persisted outcome.

- **ID:** ADR-013
- **Status:** Accepted

## Context

Lost responses must never duplicate financial effects.

## Decision

Financial commands use CommandId + RequestHash + persisted outcome..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

Fault-injection and mismatch tests validate idempotency.
