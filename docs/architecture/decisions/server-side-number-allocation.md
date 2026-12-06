# Official business numbers are allocated server-side during posting.

- **ID:** ADR-008
- **Status:** Accepted

## Context

Prevent client fabrication and duplicate allocation.

## Decision

Official business numbers are allocated server-side during posting..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

Concurrency and uniqueness tests validate numbering.
