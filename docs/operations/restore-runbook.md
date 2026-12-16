# Isolated Restore and Post-Restore Validation Runbook

LedgerFlow restore is a privileged operational procedure. It is not exposed as an ordinary Desktop or API action. A backup is considered recovery evidence only after an isolated restore succeeds and the restored database passes structural, schema, command-integrity and accounting reconciliation checks.

## Safety boundary

For rehearsal, restore to a new isolated database name. Do not overwrite the source database, do not attach the restored database to normal production clients, and do not reopen financial posting merely because SQL Server reports the database as online.

Before any production recovery:

1. record the incident/change identifier and operator;
2. enter controlled maintenance and stop financial writes;
3. preserve the failed/current database and logs when incident analysis requires them;
4. identify the approved backup and its chain/recovery model;
5. verify the target SQL Server version, storage capacity and destination paths;
6. keep the previous application/schema compatibility requirement visible throughout recovery.

## Backup-media verification

Before restore, run `RESTORE VERIFYONLY ... WITH CHECKSUM` against the selected backup. Verification failure blocks recovery from that media.

`RESTORE VERIFYONLY` is necessary but not sufficient. It does not prove application compatibility or accounting integrity.

## Isolated restore procedure

1. Read `RESTORE FILELISTONLY` and record the logical data/log file names.
2. Choose a unique isolated database name.
3. Restore with explicit `MOVE` targets into approved SQL Server data/log locations.
4. Do not use `REPLACE` during rehearsal.
5. Run `DBCC CHECKDB` on the restored database.
6. Keep the source database unchanged for comparison.
7. Point validation tooling only at the isolated restored database.

The automated SQL Server 2025 Express CI rehearsal follows this same model: a migrated representative LedgerFlow database is backed up with CHECKSUM, verified, restored under a different database identity, and checked before application-level diagnostics run.

## Mandatory post-restore validation

The restored database must satisfy all of the following before it can be considered recoverable:

- SQL Server can open the restored database;
- EF migration history matches the application model with no pending migration;
- LedgerFlow readiness reports database reachable and schema compatible;
- `DatabaseIntegrityDiagnostics` reports zero issues for every diagnostic;
- no unbalanced Posted Journal exists;
- no Posted Voucher lacks its Journal;
- no invalid AR/AP Party-control line exists;
- no duplicate official number or company-scoped CommandId exists;
- Trial Balance difference is zero;
- AR general-ledger and Party subledger totals agree;
- AP general-ledger and Party subledger totals agree;
- durable `CommandExecution` identity, request hash and successful outcome survive restore;
- representative Arabic Unicode text and three-decimal JOD values survive restore.

A failed item blocks recovery acceptance. Do not “repair” Posted financial rows manually to make diagnostics pass.

## Schema and application compatibility

Use the same readiness boundary as the running application. The expected schema is the latest migration known to the current LedgerFlow build; the restored database is compatible only when it is reachable, has no pending migrations and its applied schema identifier equals the expected schema identifier.

If compatibility fails, stop. Do not let Desktop clients perform financial work against the restored database until the migration/recovery decision is explicitly resolved.

## CommandExecution integrity

Financial retry safety depends on durable command identity. After restore, verify company-scoped CommandId uniqueness and, for representative successful commands, confirm the original CommandId, RequestHash, target identity, status and completion evidence are unchanged.

A restored ledger with missing or duplicated successful CommandExecution rows is not accepted as recoverable even when debit and credit totals happen to balance.

## Accounting reconciliation

Use the normal LedgerFlow posted-journal reporting projection, not a recovery-only calculation.

For both Accounts Receivable and Accounts Payable:

- General Ledger debit equals subledger debit;
- General Ledger credit equals subledger credit;
- invalid Party-line count is zero.

Trial Balance total debit must equal total credit.

## Document evidence recovery

When the recovery scope includes managed document evidence, SQL Server and the configured document-storage root are one coordinated recovery set.

Before reopening document writes:

- restore the matching binary-storage recovery point while maintenance remains active;
- run the privileged read-only document recovery audit;
- require every active expected binary to pass length and SHA-256 verification;
- require zero missing, corrupt, unreadable, orphan, deletion-pending residual, deleted residual and temporary-artifact counts;
- preserve and investigate any mismatch rather than deleting it automatically.

The detailed procedure and crash-boundary rationale are in `docs/operations/document-evidence-recovery.md`.

## Recovery acceptance evidence

Record:

- source application/schema version;
- backup identity and verification result;
- isolated restored database identity;
- SQL Server version;
- DBCC CHECKDB result;
- schema/readiness result;
- DatabaseIntegrityDiagnostics result;
- AR/AP reconciliation result;
- Trial Balance result;
- CommandExecution integrity result;
- operator and timestamps;
- CI/rehearsal run or incident/change record.

Do not store backup bytes, credentials or customer financial data in GitHub evidence artifacts.

## Failure handling

If restore, DBCC, schema compatibility, diagnostics, reconciliation or command-integrity validation fails:

- keep maintenance active;
- preserve evidence;
- do not reopen financial posting;
- select another verified recovery point or escalate the recovery plan;
- document the failed recovery attempt.

Availability never overrides accounting-integrity hard gates.
