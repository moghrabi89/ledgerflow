# Microsoft.Data.SqlClient 8.0.0 is the greenfield driver baseline.

- **ID:** ADR-018
- **Status:** Accepted / CI-gated

## Context

Use the approved modern driver line with compatibility/security evidence.

## Decision

Microsoft.Data.SqlClient 8.0.0 is the greenfield driver baseline..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

Database connection, encryption, transaction and resilience tests become mandatory when persistence exists.
