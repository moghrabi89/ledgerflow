# System Health and Version API

LedgerFlow separates process liveness, operational readiness, schema compatibility, and controlled maintenance state.

## Anonymous health endpoints

`GET /health/live` returns HTTP 200 with only a status value when the API process is alive.

`GET /health/ready` returns HTTP 200 with status `Ready` only when all of the following are true:

- the configured LedgerFlow database is reachable;
- the EF Core migration set is fully applied;
- controlled maintenance mode is disabled.

It returns HTTP 503 with status `NotReady` when persistence is unavailable, the schema is behind the application, or controlled maintenance mode is active.

Anonymous health payloads intentionally contain no connection strings, server names, database names, migration identifiers, maintenance reason text, exception text, or SQL diagnostics.

## Authenticated version endpoint

`GET /api/v1/system/version` remains protected by the default authentication policy.

The response exposes:

- product and API version;
- server assembly version;
- minimum desktop version;
- expected schema version;
- applied schema version;
- schema compatibility;
- whether controlled maintenance mode is active.

The desktop compatibility probe rejects an API-major mismatch, a database-schema mismatch, or active maintenance mode.

## Financial-write safety

Financial mutation endpoints are explicitly marked with `FinancialWriteMetadata`. When maintenance mode is active, the API middleware rejects those endpoints with:

```text
HTTP 503
code = MAINTENANCE_MODE
```

The request is rejected before the financial endpoint handler or persistence operation executes. Read-only endpoints and authentication remain available for diagnosis and controlled operator access.

## Operational rule

Liveness is never proof that financial writes are safe. Readiness is the operational availability signal. Maintenance mode is an independent explicit write gate and is documented in `docs/operations/maintenance-mode.md`.
