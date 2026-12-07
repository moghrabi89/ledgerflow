# P11 Administration and Operations Validation

This document consolidates the repository-level validation map for P11 Administration / System Health / Operations.

## Work-package coverage

### User management

Evidence includes company-scoped user administration, Users.Manage authorization, SQL rowversion, password hashing, self-lockout protection, and attributable audit.

Repository evidence: `security-administration-validation.md`.

### Role / permission management

Evidence includes controlled permission catalog, role protection, Users.Manage + Roles.Manage high-risk assignment boundaries, company scope, rowversion, and role/permission audit.

Repository evidence: `security-administration-validation.md`.

### Audit viewer

Evidence includes dedicated Audit.View authorization, server-injected company scope, cursor pagination, GET-only application surface, and no normal application mutation route for audit records.

Repository evidence: `audit-period-administration-validation.md`.

### Period administration

Evidence includes lock/reopen permissions, mandatory reason, rowversion, company scope, PERIOD_LOCKED/PERIOD_REOPENED audit, and posting rejection for locked periods.

Repository evidence: `audit-period-administration-validation.md`.

### Company settings

Evidence includes Settings.Manage defense in depth, company scope, immutable JOD / three-decimal policy, SQL rowversion, validation, same-transaction audit, and WPF administration through the API boundary.

Repository evidence: `company-health-operations-validation.md`.

### Health / version

Evidence includes minimal anonymous liveness, fail-closed database/schema readiness, authenticated expected/applied schema compatibility, and desktop compatibility checks.

Repository evidence: `company-health-operations-validation.md` and `system-health.md`.

### Maintenance mode

Evidence includes explicit startup configuration, authenticated maintenance visibility, readiness failure while active, metadata-based financial-write blocking, route inventory coverage for every current Journal/Voucher financial mutation, and a stable 503 `MAINTENANCE_MODE` response before handler execution.

Repository evidence: `../operations/maintenance-mode.md` and `MaintenanceModeEndpointsTests`.

## P11 closure-gate mapping

| Gate | Repository evidence |
|---|---|
| Universal stage closure gate | GitHub required CI must be green on the exact P11 candidate and again on the exact merged main SHA |
| Role changes audited | Security administration SQL/application/API tests |
| Permission changes audited | Security administration SQL/application/API tests |
| Audit records not editable through normal app path | Audit viewer GET-only OpenAPI test plus append-only SQL integrity controls |
| System version/schema compatibility exposed | Protected system version contract and compatibility tests |
| Health checks minimal and non-sensitive | Health endpoint tests and runtime CI probe |
| Maintenance blocks financial writes | Maintenance middleware integration tests and exact eleven-route metadata inventory |

## Change-control constraints

P11 maintenance mode introduces no database migration and no package dependency. It does not weaken authorization, analyzer, test, migration, security, or accounting gates.

The exact candidate must pass Release build, environment-independent tests, formatting/analyzers, runtime API/OpenAPI, Governance, SQL Server persistence integration, migration/model consistency, and idempotent migration SQL review before merge.

After merge, the exact resulting `main` SHA must pass the required push workflows before P11 is formally closed.
