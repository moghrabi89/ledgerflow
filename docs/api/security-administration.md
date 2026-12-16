# Security Administration API

LedgerFlow exposes a controlled company-scoped administration surface under `/api/v1/administration`.

## Authorization

The surface is protected by the authenticated-by-default API baseline.

- User administration requires `Users.Manage`.
- Role and permission administration requires `Roles.Manage`.
- Replacing a user's role assignments requires both `Users.Manage` and `Roles.Manage`.

The application service repeats these checks so HTTP policy configuration is not the only authorization boundary.

## Users

Supported operations:

- `GET /api/v1/administration/users`
- `POST /api/v1/administration/users`
- `PUT /api/v1/administration/users/{userId}/state`
- `PUT /api/v1/administration/users/{userId}/password`
- `PUT /api/v1/administration/users/{userId}/roles`

Passwords are accepted only on create/reset requests, hashed through the existing ASP.NET Core PasswordHasher abstraction before persistence, and are never returned or copied into audit JSON.

User mutation commands use the current SQL Server rowversion token. Stale tokens fail with `409 CONCURRENCY_CONFLICT`.

An administrator cannot deactivate their own account or replace their own role assignments through the ordinary administration path.

## Roles and permissions

Supported operations:

- `GET /api/v1/administration/roles`
- `POST /api/v1/administration/roles`
- `PUT /api/v1/administration/roles/{roleId}/permissions`
- `GET /api/v1/administration/permissions`

Only controlled permission keys from `PermissionKeys.All` may be assigned. Role references must belong to the authenticated company. System-role permission changes are blocked by the ordinary path.

## Audit integrity

Successful user/role administration mutations write append-only audit events in the same database transaction as the affected security state.

Current event types are:

- `USER_CREATED`
- `USER_ACTIVATED`
- `USER_DEACTIVATED`
- `USER_PASSWORD_RESET`
- `USER_ROLES_CHANGED`
- `ROLE_CREATED`
- `ROLE_PERMISSIONS_CHANGED`

Role and permission changes capture before/after identifiers. Password values and password hashes are deliberately absent from audit payloads.
