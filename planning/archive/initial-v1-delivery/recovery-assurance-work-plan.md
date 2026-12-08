# Recovery Assurance Work Plan

This planning record governs execution of P12 — Backup / Restore / Migration Assurance.

## Baseline

- Starting main SHA: `868fc3bf50dbc3c83b5764ecd8b4d09884adb3f6`
- P11 status: formally closed
- Validation branch: `validation/recovery-assurance`
- Final merge target: `main`
- Database: development/test data only; no production-data claim

## Execution doctrine

The stage uses the KX Adaptive Intelligence software loop: Evidence Before Action, gap detection, adversarial assumption testing, negative-space review, execution integrity, explicit closure gates and non-regression.

The validation branch is kept as a single coherent candidate over the P11 baseline whenever practical. Later batch checkpoints may rebuild the candidate instead of stacking fix commits. No merge to `main` occurs before the final closure batch.

## Persisted checkpoint state

- Batch 1: PASSED on candidate `0cfc87f9213bf05b03d1c367a9e8c384eab3b70c`; Google Drive checkpoint persisted.
- Batch 2: PASSED on candidate `b94a381fbc09cdb834ba9e5b6465ce686b1e0bfa`; Google Drive checkpoint persisted.
- Batch 3: PASSED on candidate `42a03e9cff842d19a7a0c1dceeb8a5a909744a50`; Google Drive checkpoint persisted.
- Batch 4: closure candidate preparation is active. P12 remains OPEN until final exact-SHA candidate CI, PR merge, exact merged `main` CI and formal Google Drive closure evidence all succeed.

## Batch map

### Batch 1 — Scheduled backup foundation and policy

Covers P12-W01 and P12-W02:

- Task Scheduler compatible SQL Server Express backup tool;
- Daily / Weekly / Monthly / PreMigration classification;
- CHECKSUM backup plus immediate RESTORE VERIFYONLY;
- COPY_ONLY pre-migration behavior;
- credential-safe invocation policy;
- secondary-copy and retention policy;
- CI plan validation;
- OPS-010 traceability.

Stop after CI and checkpoint evidence.

### Batch 2 — Isolated restore and post-restore diagnostics

Covers P12-W03 and P12-W04:

- privileged restore runbook;
- isolated restore procedure;
- post-restore integrity diagnostics;
- schema/application compatibility;
- CommandExecution integrity;
- accounting reconciliation evidence;
- OPS-011 traceability.

Stop after CI and checkpoint evidence.

### Batch 3 — Migration rehearsal and rollback/recovery proof

Covers P12-W05:

- representative pre-change database;
- pre-migration verified backup;
- migration application;
- diagnostics and application checks;
- rollback/restore evidence;
- automated recovery CI lane;
- OPS-012 traceability.

Stop after CI and checkpoint evidence.

### Batch 4 — Stage closure

- full non-regression pass;
- exact candidate SHA evidence;
- successful full backup/isolated restore evidence;
- migration model-drift evidence;
- restore/runbook documentation review;
- final PR readiness and merge;
- exact merged `main` SHA CI evidence;
- formal Google Drive closure record.

Only after this batch may P12 be marked CLOSED or P13 begin.

## Closure-candidate gate

Before merge, the final candidate must prove all of the following on the exact candidate SHA:

- Release build and environment-independent tests green;
- Governance green;
- locked restore/NuGet audit green;
- formatting/analyzers green;
- API/OpenAPI runtime probe green;
- 41 SQL Server persistence/recovery tests green;
- successful full backup and isolated restore remain covered;
- post-restore accounting diagnostics remain covered;
- verified COPY_ONLY pre-migration backup and migration rollback rehearsal remain covered;
- EF migration/model drift reports no pending model changes;
- idempotent migration SQL review remains green;
- operations/recovery documentation is current.

After merge, the exact merged `main` SHA must independently pass Build and Test plus Governance before the stage can be formally closed.
