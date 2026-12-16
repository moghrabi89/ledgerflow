# Execution Environment Limitations

Executable through the current connected environment and repository automation:

- Google Drive controlled-source retrieval and authenticated GitHub writes;
- GitHub Actions governance validation and exact .NET SDK validation;
- locked NuGet restore/audit, Release build, analyzers and repository tests;
- GitHub-hosted SQL Server 2025 Express container validation, including the observed production-equivalent engine baseline `17.0.5065.9` Express;
- EF migration generation/review, clean migration, upgrade, hardening rollback/re-apply, model-drift detection and idempotent SQL generation;
- database constraints, same-company ownership, rowversion concurrency, CommandId uniqueness, audit append-only behavior, bilingual collation semantics, JOD persistence and integrity diagnostics;
- full SQL Server backup with CHECKSUM, RESTORE VERIFYONLY, isolated restore, DBCC CHECKDB, schema/readiness validation, AR/AP reconciliation, Trial Balance validation and CommandExecution preservation in the GitHub-hosted SQL Server 2025 Express environment;
- representative accounting migration rehearsal with an actual pre-migration COPY_ONLY backup, forward migration verification, application read checks and isolated rollback restore in the GitHub-hosted SQL Server 2025 Express environment.

Not executable from the connector environment and therefore not claimed as executed:

- the owner's local Rider/editor workflow;
- the developer workstation's installed SQL Server 2025 Express Windows service and its machine-specific service configuration;
- Windows Task Scheduler backup execution, production backup-volume permissions and secondary-copy infrastructure;
- local WPF/UI interaction;
- Windows Service installation and service-account behavior;
- office-LAN routing/TLS trust deployment;
- physical printer behavior.

These limitations do not invalidate the persistence foundation because production-equivalent SQL behavior is exercised in CI. They remain explicit deployment/local-environment checks and must not be converted into fictitious test evidence.
