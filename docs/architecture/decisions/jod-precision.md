# SQL money uses decimal(19,4); JOD business input/display uses three decimals.

- **ID:** ADR-011
- **Status:** Accepted

## Context

Preserve calculation headroom while matching business presentation.

## Decision

SQL money uses decimal(19,4); JOD business input/display uses three decimals..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

Unit, API, SQL and print tests validate precision.
