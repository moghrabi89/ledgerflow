# Audit and Period Administration Validation

This checkpoint validates the operational administration slice for audit viewing and accounting-period state administration.

## Audit viewer

Automated coverage verifies:

- anonymous query -> 401;
- authenticated principal without `Audit.View` -> 403;
- authorized query -> 200;
- Company scope is injected server-side and foreign-company audit rows are not disclosed;
- event/entity/user/entity-id filtering;
- stable cursor pagination;
- invalid paging criteria -> 400;
- OpenAPI exposes GET only for `/api/v1/audit`;
- application-layer permission enforcement remains active behind the HTTP policy;
- SQL Server query integration returns only the requested Company;
- WPF view-model paging, filtering and server-failure status behavior.

The existing persistence integrity suite continues to verify UPDATE and DELETE denial for the application principal on `audit.AuditEvent`.

## Period administration

The existing fiscal-period implementation already supplies:

- dedicated `Periods.Lock` and `Periods.Reopen` permissions;
- mandatory reason;
- SQL Server rowversion concurrency;
- append-only `PERIOD_LOCKED` and `PERIOD_REOPENED` audit events with before/after state;
- posting rejection while a period is locked;
- WPF lock/reopen workflow.

This checkpoint strengthens the HTTP boundary with explicit evidence for:

- anonymous state mutation -> 401;
- missing permission -> 403;
- cross-company period mutation -> 404/not disclosed;
- authorized company-scoped mutation -> success.

## Database impact

No migration is required. The slice reuses `audit.AuditEvent`, `core.AccountingPeriod`, existing security tables, and the existing append-only database permissions.
