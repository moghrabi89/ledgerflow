# Transport security, opaque session lifecycle, and method-level maintenance mode

- **ID:** ADR-033
- **Status:** Accepted

## Context

LedgerFlow deploys as an ASP.NET Core Windows Service serving WPF Desktop clients over an office LAN (ADR-002, ADR-003, ADR-010). Three operational security controls require explicit architectural boundaries:

1. Enforcing modern TLS and HTTPS redirection in production without breaking local development or CI test harnesses.
2. Ensuring in-memory opaque bearer sessions cannot accumulate unboundedly or outlive administrative user deactivation, role changes, or password resets.
3. Ensuring controlled maintenance mode reliably blocks all mutating operations across an expanding multi-module API without depending on per-route opt-in annotations that can drift.

## Decision

### Transport security and OpenAPI exposure

- Kestrel configures HTTPS defaults to permit only `SslProtocols.Tls12 | SslProtocols.Tls13`.
- Outside `Development` and `Testing` environments, the API pipeline enforces `UseHsts()` and `UseHttpsRedirection()`.
- OpenAPI document serving (`/openapi/v1.json`) is disabled by default outside `Development` and enabled only when explicitly configured via `OpenApi:Enabled=true` (used during controlled CI contract probes and authorized diagnostics).

### Opaque session store lifecycle

`OpaqueSessionStore` issues 256-bit cryptographically random bearer tokens and stores only their SHA-256 hex digests in memory, bounded by `SecurityRuntimeOptions.SessionLifetime`:

- **Expired-session eviction:** `Create` triggers bounded periodic eviction (`EvictionCountThreshold = 256`, `EvictionInterval = 5 minutes`), and `TryGet` removes expired entries on lookup, preventing unbounded memory growth.
- **User-wide revocation:** `IOpaqueSessionStore.RevokeAllForUser(long userId)` immediately invalidates every active session for a user and is invoked on administrative deactivation, password reset, and privilege/role changes.

### Method-level maintenance mode

`MaintenanceModeMiddleware` reads `Operations:MaintenanceMode` at process startup (immutable via HTTP API; toggling requires controlled deployment configuration and service restart). When enabled:

- All mutating HTTP methods (`POST`, `PUT`, `PATCH`, `DELETE`) are short-circuited before endpoint execution with HTTP 503 and RFC 9457 ProblemDetails code `MAINTENANCE_MODE_ACTIVE`, except `POST /api/v1/auth/login` and `POST /api/v1/auth/logout`.
- Read-only requests (`GET`, `HEAD`, `OPTIONS`), `/health/live`, `/api/v1/system/version`, and post-restore reconciliation audits remain available, while `/health/ready` fails closed with HTTP 503 `NotReady`.

## Consequences

- Every newly added mutating endpoint across any ERP module is automatically protected by maintenance mode with zero per-route boilerplate.
- Revoking a user's access terminates active sessions immediately across all desktop clients without requiring a distributed cache in the single-service V1/ERP LAN topology.
- Production deployments must provision valid TLS certificates and terminate or serve HTTPS on the office LAN.
