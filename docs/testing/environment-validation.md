# Environment Validation

## Executable in repository automation

GitHub-hosted validation executes:

- governance/source-manifest/naming/secret checks;
- exact .NET SDK resolution and locked NuGet restore/audit;
- Release build with warnings-as-errors and analyzers;
- architecture tests and environment-independent unit/API/acceptance tests;
- API readiness and OpenAPI contract probes;
- protected-by-default authentication probe for an anonymous /api/v1/* endpoint;
- local identity login/current-user/logout/revocation tests with a controlled in-memory identity fixture;
- disabled/locked-user and failed-attempt lockout tests;
- server-side permission requirement tests independent of WPF visibility;
- credential/password-hash non-disclosure tests;
- SQL-backed user/role/permission resolution, same-company permission filtering, lockout state and security-audit tests;
- SQL Server 2025 Express persistence integration tests;
- EF migration clean-create, initial-to-current upgrade, hardening rollback/re-apply and model-drift checks;
- same-company FK, uniqueness, CHECK, rowversion and CommandId invariants;
- bilingual collation/search/round-trip tests and JOD precision;
- append-only audit enforcement, database-role metadata and integrity diagnostics;
- idempotent forward migration SQL generation and destructive-operation review.

## Requires later implementation surfaces

End-to-end posting/reversal/reconciliation, administrative user-management workflows, backup/restore orchestration and printing tests become mandatory when those implementation surfaces exist.

## Requires local/deployment infrastructure

Rider behavior, the developer workstation's installed SQL Server service, office-LAN behavior, Windows Service installation/lifecycle, real TLS certificate issuance/trust/hostname validation, firewall segmentation and physical printer validation require the developer/deployment environment. They must be recorded when executed and are not represented as having been run by the connector environment.

The repository documents the HTTPS deployment path and least-privilege runtime database identity, but repository CI cannot truthfully substitute for a real Windows/LAN certificate-trust test.
