# Desktop accesses data only through the ASP.NET Core API.

- **ID:** ADR-003
- **Status:** Accepted

## Context

Centralize authorization, accounting validation, audit and transaction behavior; no desktop SQL credentials.

## Decision

Desktop accesses data only through the ASP.NET Core API..

## Consequences

Implementation remains consistent with this decision unless explicitly superseded through governed ADR review.

## Verification

Architecture tests will reject Desktop-to-Infrastructure/DbContext coupling.
