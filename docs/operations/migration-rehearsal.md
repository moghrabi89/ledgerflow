# Migration Rehearsal and Rollback Recovery Runbook

LedgerFlow treats accounting-schema migration as a controlled operational change. A migration is not accepted merely because EF applies it successfully: the change must have a verified pre-migration backup, post-migration integrity/application evidence, and a tested rollback/restore path.

## Rehearsal sequence

For every accounting migration or migration group entering a deployment candidate:

1. create a representative pre-change database at the currently deployed schema;
2. preserve representative accounting and CommandExecution data;
3. create a verified PreMigration full backup using CHECKSUM and COPY_ONLY;
4. prove the backup record is actually COPY_ONLY;
5. apply the reviewed forward migration to the test copy;
6. verify migration history and expected integrity guards;
7. run LedgerFlow schema/readiness compatibility;
8. run DatabaseIntegrityDiagnostics;
9. exercise normal application read paths over the migrated ledger;
10. verify CommandExecution durability;
11. restore the verified pre-migration backup to a separate rollback database;
12. run DBCC CHECKDB on the rollback database;
13. verify the rollback database contains the previous schema and original data;
14. verify the current application detects that rollback schema as incompatible until the matching application release is restored;
15. retain CI/run evidence.

This sequence follows the deployment rollback principle: when a schema/data migration cannot be safely reversed in place, stop the deployment, restore the verified backup, restore the compatible application release, and re-run integrity diagnostics.

## Why COPY_ONLY is mandatory for the rehearsal backup

The pre-migration rehearsal backup is operational safety evidence and must not reset an established differential backup base. The backup therefore uses COPY_ONLY in addition to CHECKSUM and media verification.

The automated rehearsal verifies COPY_ONLY from SQL Server's own msdb backup history rather than trusting only generated command text.

## Forward-migration acceptance

The migrated test copy must pass all of the following:

- migration history contains the expected current LedgerFlow migration;
- required persistence-integrity guards exist;
- LedgerFlow readiness reports database reachable and schema compatible;
- DatabaseIntegrityDiagnostics reports zero issues;
- normal posted-journal reporting paths read the representative ledger correctly;
- Trial Balance remains balanced;
- durable CommandExecution identity/hash/outcome is unchanged;
- migration/model drift remains zero.

Any failure blocks migration acceptance.

## Rollback/restore acceptance

Rollback evidence is produced by restoring the pre-migration backup under a new isolated database identity.

The restored rollback copy must:

- pass RESTORE VERIFYONLY and DBCC CHECKDB;
- contain only the pre-change migration history;
- preserve representative accounting rows and CommandExecution evidence;
- pass diagnostics that are valid for the pre-change schema;
- remain distinct from the upgraded source database;
- be reported as schema-incompatible by the current LedgerFlow build when its applied migration is older than the build expects.

That schema-incompatible result is intentional evidence, not a defect. A rollback database must be paired with the application release that matches its schema before financial posting is reopened.

## Production boundary

The CI rehearsal proves the migration/restore mechanics and LedgerFlow invariants on SQL Server 2025 Express with synthetic test data. It does not claim execution against a production database, production backup volume, Windows Task Scheduler, secondary-copy infrastructure, or the owner's workstation SQL Server service.

No production migration should be improvised from this test alone. The approved change window, maintenance mode, verified backup, compatible application release and deployment-specific storage permissions remain mandatory operational controls.
