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

Every endpoint carrying `FinancialWriteMetadata` is rejected before its endpoint handler executes with HTTP 503 and stable code `MAINTENANCE_MODE`.

## Current financial-write inventory

Manual Journal:

- `POST /api/v1/journals`
- `PUT /api/v1/journals/{id}`
- `POST /api/v1/journals/{id}/discard`
- `POST /api/v1/journals/{id}/post`
- `POST /api/v1/journals/{id}/reverse`

Receipt / Payment / Voucher:

- `POST /api/v1/receipts`
- `POST /api/v1/payments`
- `PUT /api/v1/vouchers/{id}`
- `POST /api/v1/vouchers/{id}/discard`
- `POST /api/v1/vouchers/{id}/post`
- `POST /api/v1/vouchers/{id}/reverse`

Currency / FX:

- `POST /api/v1/currencies`
- `PUT /api/v1/currencies/{code}/state`
- `POST /api/v1/exchange-rates`
- `POST /api/v1/fx/revaluations`
- `POST /api/v1/fx/revaluations/{runId}/reverse`

A route-inventory integration test verifies that all sixteen current financial or financial-master mutation routes carry the maintenance metadata. A new financial mutation route is incomplete until the same metadata is attached and the inventory test is updated.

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
