# Controlled Maintenance Mode

## Purpose

Controlled maintenance mode is an operational safety state used when LedgerFlow must remain reachable for diagnosis or controlled access while financial mutation is temporarily unsafe.

It is not a substitute for database backup, migration rehearsal, restore validation, or schema compatibility checks.

## Configuration

The API reads the setting at process startup:

```json
{
  "Operations": {
    "MaintenanceMode": false
  }
}
```

Environment-specific configuration can override it with the normal ASP.NET Core configuration hierarchy, for example `Operations__MaintenanceMode=true`.

The state is intentionally not mutable through an ordinary application API. Enabling or disabling maintenance mode therefore requires controlled deployment configuration and an API service restart. This prevents an end user from silently changing the operational write gate.

## Behavior when disabled

Normal authorization, validation, concurrency, accounting and persistence behavior applies.

## Behavior when enabled

The following remain available:

- `GET /health/live`;
- authentication and logout;
- authenticated read-only diagnostics;
- `GET /api/v1/system/version`;
- other read-only API operations.

`GET /health/ready` returns HTTP 503 with the minimal `NotReady` payload even if the database and schema are otherwise compatible.

`GET /api/v1/system/version` reports `maintenanceMode=true` to authenticated clients.

Every non-authentication mutating HTTP request (`POST`, `PUT`, `PATCH`, `DELETE`) is rejected before its endpoint handler executes with HTTP 503 and stable RFC 9457 ProblemDetails code `MAINTENANCE_MODE_ACTIVE`.

## Protected mutation surface

`MaintenanceModeMiddleware` enforces a method-level write gate rather than an opt-in route allowlist:

- **Blocked while enabled:** all `POST`, `PUT`, `PATCH`, and `DELETE` requests across every module — including manual journals, vouchers, currencies/FX revaluations, fiscal periods, chart of accounts, parties, organizational dimensions, workflow approvals, document evidence uploads/versions/deletions, tax rules/documents, purchasing/AP documents, privacy requests/governance records, integrations, and security/company administration.
- **Permitted while enabled:** `POST /api/v1/auth/login`, `POST /api/v1/auth/logout`, and all read-only (`GET`, `HEAD`, `OPTIONS`) endpoints including `/health/live`, `/api/v1/system/version`, reporting, and post-restore reconciliation audits (`/api/v1/documents/recovery/audit`).

Because the middleware short-circuits all non-auth mutating methods by default, newly added endpoints across any module are automatically protected during maintenance mode without requiring per-route opt-in metadata.

## Safe maintenance sequence

1. Confirm there is no in-flight operator workflow that must be completed.
2. Set `Operations__MaintenanceMode=true`.
3. Restart the API service.
4. Verify `/health/live` is 200 and `/health/ready` is 503 `NotReady`.
5. Authenticate with an authorized operator account and verify `/api/v1/system/version` reports maintenance mode.
6. Perform the controlled maintenance procedure.
7. Verify database/schema compatibility and required migration or recovery checks.
8. Set maintenance mode back to false.
9. Restart the API service.
10. Verify readiness returns 200 `Ready` and perform the applicable smoke checks before financial work resumes.

## Failure semantics

Maintenance rejection does not allocate a financial command, mutate a Draft, consume an official number, post/reverse a Journal, or write a Voucher effect because the middleware short-circuits before the financial endpoint handler.

Anonymous maintenance responses do not expose configuration source, database identity, SQL diagnostics, migration identifiers, or operator details.
