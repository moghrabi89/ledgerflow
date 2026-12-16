# Use local authentication with server-side policy authorization.

- **ID:** ADR-010
- **Status:** Accepted

## Context

LedgerFlow V1 is a LAN application with a native WPF client. The API must remain the authority for identity and permissions, must not rely on WPF visibility for access control, and must avoid introducing an external identity platform or token-signing secret without a demonstrated need.

The controlled login contract supplies username/password and does not include a company selector. The schema remains company-scoped for future-safe data ownership, while multi-company login expansion is outside the V1 security scope.

## Decision

Use local authentication with server-side policy authorization.

Passwords are hashed and verified through the Microsoft-supported ASP.NET Core PasswordHasher abstraction. The API issues a cryptographically random opaque bearer credential backed by an in-memory server session with an absolute bounded lifetime. The server stores only a SHA-256 lookup key for the session token and revokes it on logout.

Every authenticated request reloads current user state and effective permissions from the authoritative identity store. The API uses a fallback policy requiring authentication unless an endpoint is explicitly anonymous. Permission requirements are evaluated server-side.

If a username resolves to more than one company-scoped user, login fails closed with the generic invalid-credential response; the server never selects a company implicitly.

## Consequences

- disabling/locking a user or changing permissions takes effect on the next request;
- an API service restart revokes all active sessions;
- no JWT signing key or OAuth/OIDC dependency is introduced in V1;
- horizontal multi-instance session sharing is intentionally unsupported until a governed architecture change adds a reviewed shared session mechanism;
- multi-company login selection requires a revised identity contract and security review;
- WPF keeps the bearer credential in process memory and never receives SQL credentials;
- security/accountability events remain separate from diagnostic technical logs.

## Verification

Security/API tests validate authentication, lockout, session revocation, protected-by-default endpoints, permission enforcement, credential non-disclosure and company-scoped effective permissions. SQL integration tests verify persisted identity state and security audit events.
