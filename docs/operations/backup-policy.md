# Backup Policy and Scheduled Backup Procedure

LedgerFlow treats backup as a privileged recovery control, not an ordinary accounting feature. SQL Server Express does not provide SQL Server Agent scheduling, so the controlled V1 baseline uses Windows Task Scheduler with `tools/backup-ledgerflow.ps1` or an equivalent operator-controlled scheduler.

A backup command completing successfully is not proof that the system is recoverable. The scheduled tool performs `BACKUP DATABASE ... WITH CHECKSUM` followed by `RESTORE VERIFYONLY ... WITH CHECKSUM`; isolated restore and post-restore accounting diagnostics remain separate mandatory recovery evidence.

## Backup classes

| Class | Intended schedule | Initial retention | Notes |
|---|---|---:|---|
| Daily | after business close | 14 days | normal full backup |
| Weekly | selected weekly recovery point | 8 weeks | normal full backup |
| Monthly | selected month-end recovery point | 12 months | normal full backup |
| PreMigration | immediately before an accounting schema upgrade | through the approved rollback window, never less than the daily baseline without owner approval | `COPY_ONLY` full backup so the normal differential base is not reset |

Retention of backup media is operational retention. It does not authorize deletion or shortening of LedgerFlow's Posted accounting-history retention.

The first implementation deliberately does not auto-delete backup files. Expiry/removal must occur only after the configured secondary-copy policy and recovery evidence are satisfied.

## Secondary copy

Every backup selected for recovery must be copied to a second controlled location that is not dependent on the same single disk as the SQL Server data files.

The secondary location may be another protected server volume, controlled NAS, offline media, or approved encrypted storage. Access must be restricted to authorized operational identities. Database backups must never be committed to Git, placed in developer source directories, or exposed through the Desktop/API.

## Scheduling model

Recommended production execution is Windows Task Scheduler under a dedicated operational account. Integrated Windows authentication is preferred so database credentials do not appear in task arguments or command history.

Example:

```powershell
powershell.exe -NoProfile -File "C:\Program Files\LedgerFlow\tools\backup-ledgerflow.ps1" `
  -ServerInstance "localhost\SQLEXPRESS" `
  -DatabaseName "LedgerFlow" `
  -DestinationDirectory "D:\LedgerFlowBackups\Staging" `
  -DocumentStoragePath "D:\LedgerFlowData\document-storage" `
  -BackupClass Daily
```

When `-DocumentStoragePath` is provided, `tools/backup-ledgerflow.ps1` copies the managed document-storage directory into a timestamped sibling directory alongside the `.bak` file and writes a `document-storage.sha256.json` manifest verifying every copied file's SHA-256 hash. The script invokes `sqlcmd -x` to disable SQLCMD variable substitution (`$(...)`) in database names and filesystem paths.

Create separate scheduled tasks for Daily, Weekly and Monthly classes. A PreMigration backup is executed explicitly inside the approved change window before schema change.

If SQL authentication is unavoidable, the script accepts `-SqlUsername` but reads the password only from the configured process environment variable. Do not place a SQL password on the command line, in the repository, in task arguments or in the backup filename.

## Filesystem and SQL Server access

The destination path is interpreted by SQL Server. The SQL Server service account must have the required filesystem access to that path. Successful directory creation by the scheduler identity does not prove that the SQL Server service account can write there.

Prefer a dedicated backup directory outside the source tree and outside `C:\Program Files\`. Both the backup staging directory and the application's configured `DocumentStorage:RootPath` must be absolute paths outside `C:\Program Files\` (for example `D:\LedgerFlowData\document-storage` and `D:\LedgerFlowBackups\Staging`), because `C:\Program Files\` is write-protected for non-elevated Windows service accounts and subject to installer/upgrade replacement. Restrict read/write permissions, monitor free space and protect the secondary copy independently.

## Verification semantics

The scheduled tool fails closed when `sqlcmd`, authentication, `BACKUP DATABASE` or `RESTORE VERIFYONLY` fails.

`RESTORE VERIFYONLY` confirms backup-media readability and structural completeness only. It does not replace:

- restore to an isolated database name/environment;
- DBCC/integrity checks where approved;
- LedgerFlow accounting diagnostics;
- schema/application compatibility checks;
- CommandExecution integrity checks;
- measured recovery time.

Those controls are exercised by the automated isolated-restore and migration-rehearsal recovery validation. Deployment-specific restore drills remain operational evidence.

## Recovery-model boundary

This baseline does not claim point-in-time recovery. Transaction-log or differential schedules are activated only after the recovery model and approved RPO are verified against the actual deployment. A SIMPLE-recovery deployment must state its real recoverable gap rather than implying a log-chain capability it does not have.

## Change-window rule

Before a migration or other destructive operational change:

1. notify the business/accounting owner;
2. block financial posting through controlled maintenance;
3. create and verify the PreMigration backup;
4. confirm the secondary-copy/recovery path required by the change plan;
5. record operator, time, application/schema versions and backup identity;
6. only then begin the reviewed migration.

## Evidence

For each executed backup retain, outside the backup payload itself:

- timestamp and backup class;
- database identity;
- backup path/secondary-copy identity;
- operator/scheduler identity;
- `sqlcmd` exit status;
- verification result;
- release/migration identifier when PreMigration is used.

Secrets and database backup bytes are not evidence artifacts for GitHub.
