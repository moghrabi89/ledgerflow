# Repository Governance Policy

This repository is the implementation authority for LedgerFlow code and repository-controlled engineering artifacts. The linked Google Drive engineering baseline remains the controlled source authority for approved project contracts until a governed migration is explicitly performed.

## Main branch

The default branch is `main`. Normal implementation changes use focused branches and pull requests. Required GitHub CI checks must be green on the exact candidate commit before merge. Force pushes and deletion of the default branch are prohibited by policy.

A one-time direct-main bootstrap exception is recorded under `planning/`; it does not establish a normal implementation precedent.

## Change integrity

- No direct unmanaged production SQL.
- Persistent-data changes require reviewed migrations and rollback/recovery evidence when applicable.
- Accounting invariants cannot be waived to make CI pass.
- Architecture-impacting changes require ADR governance.
- Material behavior changes update tests, requirements and documentation together.
- Release artifacts must be reproducible from a specific Git commit.

Repository governance and SDK-baseline checks are active immediately. Build, architecture, integration, accounting, security, migration and recovery checks become mandatory when their implementation surfaces exist.
