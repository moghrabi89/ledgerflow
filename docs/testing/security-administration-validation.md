# Security Administration Validation

This validation covers the controlled user, role and permission administration backend.

## Automated evidence

Application tests verify:

- `Users.Manage` and `Roles.Manage` defense-in-depth;
- password hashing before persistence;
- self-deactivation and self-role-reassignment protection;
- dual-permission enforcement for user-role assignment;
- rejection of unknown permission keys.

API integration tests verify:

- anonymous administration access returns 401;
- authenticated principals without the required permission receive 403;
- controlled user/role/permission workflows do not disclose passwords or hashes;
- user-role assignment requires both high-risk permissions;
- self-deactivation is rejected.

SQL Server integration verifies:

- company-scoped user and role visibility;
- cross-company role assignment rejection;
- rowversion concurrency rejection;
- persisted role-permission and user-role assignments;
- password reset and account-state mutation;
- append-only attributable audit events committed with security mutations;
- no password or password-hash material in audit JSON.

## Environment note

The SQL integration suite requires the repository's `LEDGERFLOW_TEST_CONNECTION` SQL Server test environment. GitHub Actions provides that environment in the dedicated `persistence-sql` job.

No new migration or package dependency is required by this slice because it uses the existing `sec.User`, `sec.Role`, `sec.Permission`, `sec.UserRole`, `sec.RolePermission` and `audit.AuditEvent` schema.
