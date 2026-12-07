# System Health and Version API

LedgerFlow separates process liveness from operational readiness.

## Anonymous health endpoints

GET /health/live returns HTTP 200 with only a status value when the API process is alive.

GET /health/ready returns HTTP 200 with status Ready only when the configured LedgerFlow database is reachable and the EF Core migration set is fully applied. It returns HTTP 503 with status NotReady when the connection is unavailable, unconfigured, or the schema is behind the application.

Anonymous health payloads intentionally contain no connection strings, server names, database names, migration identifiers, exception text, or SQL diagnostics.

## Authenticated version endpoint

GET /api/v1/system/version remains protected by the default authentication policy.

The response exposes product, API version, server assembly version, minimum desktop version, expected schema version, applied schema version, and a schema compatibility flag.

The desktop compatibility probe rejects an API-major mismatch or a database-schema mismatch.

## Operational rule

Liveness must never be used as proof that financial writes are safe. Readiness is the operational gate for database/schema availability. Maintenance-mode write blocking is handled separately by the remaining P11 operations work.
