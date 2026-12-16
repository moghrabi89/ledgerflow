# Authentication and Authorization Baseline

## Scope

LedgerFlow V1 uses local application users over the LAN-facing ASP.NET Core API. Authentication and authorization are authoritative on the server. WPF visibility is a usability concern only and never grants authority.

OAuth, OIDC, browser login and public-Internet identity providers are outside the V1 scope.

## Credential storage

Passwords are stored only as hashes produced and verified through the Microsoft-supported ASP.NET Core PasswordHasher abstraction. Plain passwords, password hashes and bearer credentials are not returned by API contracts and must not be written to technical logs or audit JSON fields.

A dummy hash verification is performed for unknown or ambiguous usernames so the public failure path does not disclose whether an identity exists.

## Local username scope

The schema keeps CompanyId on the local user, while the V1 login contract accepts username, password and optional clientMachine only. V1 therefore fails closed when more than one stored user has the same username across companies. The API never chooses a company implicitly.

A future multi-company login experience must explicitly redesign the login identity selector and reopen the security threat model before implementation.

## Login and lockout

Default runtime policy (client-machine audit metadata is bounded to 128 characters to match the database contract):

| Control | Default |
|---|---:|
| Session lifetime | 30 minutes, absolute |
| Failed attempts before lockout | 5 |
| Lockout duration | 15 minutes |

These values are bounded configuration, not client input. Invalid credentials return the same public error. A correct credential for a disabled account is rejected. A correct credential for a currently locked account is rejected with a bounded retry indication.

Failed-access counters and lockout timestamps are stored in sec.User. Successful authentication resets the failed-access state and records LastLoginAtUtc.

## Session model

The API issues an opaque 256-bit random bearer credential. The plaintext credential is returned once to the authenticated client and is intended to be kept only in WPF process memory. The server keeps only a SHA-256 lookup key for the active in-memory session.

Sessions have an absolute expiration and are revoked on logout. Restarting the API process invalidates all sessions. This is deliberate for the single-service V1 LAN deployment and avoids introducing a token-signing secret or self-contained JWT before it is required.

Each authenticated request reloads the user and effective permissions from the authoritative identity store. Disabling an account, locking it, or changing role permissions therefore takes effect on the next request rather than waiting for the bearer lifetime to end.

## Protected-by-default API

ASP.NET Core uses a fallback authorization policy requiring an authenticated principal. Only endpoints deliberately marked anonymous may bypass it. The V1 anonymous surface is limited to health endpoints, the login endpoint and the generated OpenAPI document used by controlled development and verification tooling.

Product endpoints under /api/v1/*, including the system-version contract, are protected by default.

Permission enforcement uses server-side authorization requirements over effective permission claims. Feature code must require the permission defined by the controlled API/security documents. A missing permission fails closed with 403 PERMISSION_DENIED.

## Security events and technical logging

audit.AuditEvent remains separate from technical logs.

Security-accountability events include successful login, account lockout, blocked disabled/locked login and logout. Technical logging records operational authentication outcomes by internal user identifier when available. Neither sink receives the entered password or bearer token.

Logout revokes the session before persisting the logout audit event. A successful logout response therefore means both revocation and audit persistence completed.

## Database identity and secrets

The API reads the SQL Server connection from standard configuration key ConnectionStrings:LedgerFlow, normally supplied as deployment environment variable ConnectionStrings__LedgerFlow. No production database credential belongs in source control, appsettings.json, WPF configuration, logs or release artifacts.

The runtime SQL principal is expected to be a member of the least-privilege ledgerflow_app database role established by the persistence foundation. Migration/setup credentials are separate and are not used by normal API requests.

## User and role administration

User, role and permission administration is exposed only through the authenticated, company-scoped administration API. User mutation requires `Users.Manage`; role/permission mutation requires `Roles.Manage`; assigning roles to a user requires both permissions.

Create/reset operations produce password hashes through the same supported PasswordHasher abstraction used by authentication. Plain passwords and password hashes are excluded from response contracts and audit payloads.

Ordinary administration blocks self-deactivation and self-role reassignment, rejects cross-company role references, protects system-role permission assignments, and uses SQL Server rowversion for mutable user/role state.

## Verification evidence

Automated verification covers anonymous protected access, valid login/current-user/logout/revocation, disabled and locked users, failed-attempt lockout, opaque bearer behavior, server permission requirements independent of WPF, credential non-disclosure, SQL-backed same-company permission resolution, persisted lockout state and security audit events.
