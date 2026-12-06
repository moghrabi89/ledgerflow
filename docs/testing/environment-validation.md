# Environment Validation

## Executable in repository automation

GitHub-hosted validation executes:

- governance/source-manifest/naming/secret checks;
- exact .NET SDK resolution and locked NuGet restore/audit;
- Release build with warnings-as-errors and analyzers;
- architecture tests and environment-independent unit/API/acceptance tests;
- API readiness and OpenAPI contract probes;
- SQL Server 2025 Express persistence integration tests;
- EF migration clean-create, initial-to-current upgrade, hardening rollback/re-apply and model-drift checks;
- same-company FK, uniqueness, CHECK, rowversion and CommandId invariants;
- bilingual collation/search/round-trip tests and JOD precision;
- append-only audit enforcement, database-role metadata and integrity diagnostics;
- idempotent forward migration SQL generation and destructive-operation review.

## Requires later implementation surfaces

The persistence foundation does not make later workflow behavior executable prematurely. End-to-end posting/reversal/reconciliation, authentication/authorization use cases, backup/restore orchestration and printing tests become mandatory when those implementation surfaces exist.

## Requires local/deployment infrastructure

Rider behavior, the developer workstation's installed SQL Server service, office-LAN behavior, Windows Service installation, private certificate trust and physical printer validation require the developer/deployment environment. They must be recorded when executed and are not represented as having been run by the connector environment.
