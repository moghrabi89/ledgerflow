# Recovery Assurance Validation

LedgerFlow recovery validation uses the production-equivalent SQL Server 2025 Express CI lane and the existing application integrity surfaces.

## Automated rehearsal

`RecoveryAssuranceTests.FullBackupRestoresToIsolatedDatabaseAndPassesLedgerDiagnostics` performs an actual database recovery cycle:

1. migrate a uniquely named representative LedgerFlow database;
2. seed a balanced Posted Journal with AR and AP control-account Party dimensions plus a durable CommandExecution;
3. create a full SQL Server backup with CHECKSUM;
4. execute RESTORE VERIFYONLY WITH CHECKSUM;
5. read backup logical files with RESTORE FILELISTONLY;
6. restore to a different isolated database identity with explicit MOVE targets;
7. run DBCC CHECKDB;
8. validate LedgerFlow schema/readiness compatibility;
9. run the existing DatabaseIntegrityDiagnostics suite;
10. reconcile AR and AP through EfPostedJournalReadStore;
11. verify Trial Balance equality;
12. verify CommandExecution identity/hash/status;
13. verify representative Arabic text and JOD three-decimal values survived.

The test database names and backup filename are unique per run. Both source and restored databases are dropped after validation. The CI SQL container is destroyed after the job, so test backup media is ephemeral and is never committed to the repository.

## Environment contract

The SQL integration environment supplies:

- `LEDGERFLOW_TEST_CONNECTION`: privileged test-only master connection;
- `LEDGERFLOW_TEST_BACKUP_DIRECTORY`: a directory writable and readable by the SQL Server service.

The backup path is a SQL Server-side path, not a runner-client path.

## Non-claims

This automated rehearsal does not claim that the owner's Windows Task Scheduler, local SQL Server service account, production backup volume, network share, secondary copy or physical disaster-recovery infrastructure has been tested. Those deployment-specific checks remain explicit operational evidence.

Migration rehearsal and pre-migration rollback/restore proof are covered by the automated migration rehearsal below.

## Migration rehearsal

`RecoveryAssuranceTests.PreMigrationBackupSupportsUpgradeValidationAndRollbackRestore` executes the accounting-migration rehearsal required by the recovery gate:

1. create a representative database at `20261206102910_InitialLedgerSchema`;
2. persist a balanced Posted Journal and durable CommandExecution;
3. create a CHECKSUM + COPY_ONLY pre-migration backup and run RESTORE VERIFYONLY;
4. prove `is_copy_only = 1` from SQL Server msdb backup history;
5. migrate the source database to `20261206110000_AddPersistenceIntegrityGuards`;
6. verify migration history, the append-only audit trigger, schema/readiness compatibility and zero integrity diagnostics;
7. exercise normal LedgerFlow posted-journal and Trial Balance read paths;
8. restore the pre-migration backup to a separate rollback database and run DBCC CHECKDB;
9. prove the rollback copy is back on the initial migration with its accounting/CommandExecution data preserved;
10. prove the current application correctly reports the rollback schema as incompatible until the matching application release is restored.

This is rollback/restore evidence, not an in-place down-migration claim.

## Closure evidence boundary

The automated recovery suite is necessary but not sufficient to close the recovery-assurance stage. Stage closure additionally requires the exact final candidate SHA to pass the full repository Build and Test plus Governance workflows, followed by an independent green run on the exact merged `main` SHA. Deployment-specific Windows scheduling, service-account permissions, secondary-copy infrastructure and production RPO/RTO remain explicit operational controls and are not converted into CI claims.
