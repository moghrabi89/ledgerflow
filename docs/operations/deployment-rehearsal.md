# Controlled Deployment Rehearsal

## Purpose

This runbook defines the repository-executable rehearsal for the LedgerFlow deployment sequence. It converts build, API, SQL Server, backup/recovery and compatibility evidence into one machine-readable package without misrepresenting CI as a production installation.

The rule is:

`CI rehearsal evidence != target-machine production evidence`

## Artifact provenance

The Windows CI job publishes the Release configuration of:

- `LedgerFlow.Api`;
- `LedgerFlow.Desktop`.

`tools/hash_release_artifacts.py` inventories every published file and calculates:

1. a SHA-256 for every file;
2. a deterministic aggregate SHA-256 for the API artifact;
3. a deterministic aggregate SHA-256 for the Desktop artifact;
4. one bundle SHA-256 that binds both deployable artifacts to the exact Git SHA and release manifest identity.

The bundle SHA-256 is the repository-side `artifact_sha256` evidence suitable for controlled `ApplicationRelease` recording after target deployment.

## Application rehearsal profile

The application profile is captured only after the full environment-independent suite, Release build, analyzer/format gate, backup-plan validation and runtime probe succeed.

It proves in repository automation:

- published API artifact starts and exposes liveness;
- readiness fails closed when no database is configured;
- anonymous access cannot read the protected version endpoint;
- OpenAPI validates;
- maintenance mode blocks financial writes while keeping authentication/version observability;
- login/authorization and revocable-session workflow pass;
- Desktop/API/schema compatibility contract passes;
- the controlled ApplicationRelease HTTP contract passes;
- the scheduled backup plan contract passes.

The runtime probe launches the published API artifact, not `dotnet run` from source.

## Database rehearsal profile

The SQL profile runs against SQL Server 2025 Express `17.0.5065.9` and is captured only after the complete persistence suite succeeds.

The successful suite includes executable evidence for:

- controlled manual Journal draft/post with official numbering, audit and CommandExecution;
- ApplicationRelease persistence and audit idempotency;
- full CHECKSUM backup, RESTORE VERIFYONLY and isolated restore;
- DBCC and LedgerFlow integrity diagnostics;
- Trial Balance difference `0.000`;
- AR reconciliation difference `0.000`;
- AP reconciliation difference `0.000`;
- CommandExecution preservation;
- representative pre-migration COPY_ONLY backup;
- forward migration validation;
- isolated rollback restore;
- schema/readiness compatibility behavior after rollback.

Migration/model consistency and the reviewed idempotent forward SQL script are separate hard gates in the same SQL job.

## Combined evidence

After both application and SQL jobs succeed, the `deployment-rehearsal` CI job downloads their evidence and the published-artifact provenance, requires one exact Git SHA/version identity, then creates:

`deployment-rehearsal-evidence.json`

`tools/validate_deployment_rehearsal.py` rejects the package unless:

- repository rehearsal status is passed;
- Git SHA is exact;
- artifact SHA-256 is valid;
- Trial Balance, AR and AP differences are exactly `0.000`;
- backup, rollback, audit, readiness, compatibility, posting and ApplicationRelease evidence are present;
- production deployment is explicitly not claimed;
- target-environment limitations remain visible.

## Target-environment boundary

Repository automation does not prove:

- Windows Service installation or target service-account behavior;
- office-LAN routing or TLS trust;
- Windows Task Scheduler execution;
- production backup-volume permissions;
- independent secondary-copy infrastructure;
- local WPF interaction;
- physical printer behavior.

These remain target-deployment checks. A successful repository rehearsal is a prerequisite/evidence package for deployment, not a substitute for those checks.
