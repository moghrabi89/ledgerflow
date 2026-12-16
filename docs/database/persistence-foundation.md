# Database and Persistence Foundation

## Platform baseline

LedgerFlow persists authoritative business data in SQL Server 2025 Express through EF Core 11 and `Microsoft.Data.SqlClient`. The repository pins the .NET SDK and package graph, commits EF migrations and package lock files, and rejects model drift in CI.

The first production-grade schema consists of four schemas and twenty controlled tables:

- `core`: Company, CompanySettings, ApplicationRelease, CommandExecution;
- `acct`: FiscalYear, AccountingPeriod, Account, Party, Voucher, VoucherLine, JournalEntry, JournalEntryLine, DocumentSequence, SourceDocumentReference;
- `sec`: User, Role, Permission, UserRole, RolePermission;
- `audit`: AuditEvent.

Subsequent governed ERP expansions add bounded schemas without changing the accounting-core ownership model. The current expansion set includes `wf` for approval workflow, `privacy` for governed-record/retention/privacy state, and `docs` for controlled document-evidence metadata and immutable version lineage. Binary document content is deliberately excluded from SQL financial rows and is accessed only through the document binary-store abstraction.

## Relational integrity

The persistence model uses `bigint` identities, explicit unique/filtered indexes, `decimal(19,4)`, `date`, UTC `datetime2(7)`, `rowversion`, check constraints and composite same-company foreign keys. Referential actions use non-cascading behavior so financial history is not silently removed by relationship deletion.

`core.CommandExecution` provides the durable uniqueness boundary for `(CompanyId, CommandId)` and stores the SHA-256 material request hash required by later posting/idempotency workflows. The database guarantees uniqueness; the later application workflow interprets same-ID/different-hash retries as a business mismatch.

## Text semantics

The database/human-language collation is `Arabic_100_CI_AS_SC_UTF8`. Invariant business/security identifiers use `Latin1_General_100_BIN2` on their columns. See ADR-015 for the canonical-code and bilingual comparison rules.

## Migrations

Committed migrations are:

1. `20261206102910_InitialLedgerSchema` — creates the declared database collation, schemas, twenty tables, constraints, indexes and the EF model snapshot.
2. `20261206110000_AddPersistenceIntegrityGuards` — creates controlled database roles/permissions and the append-only AuditEvent trigger.

The forward idempotent migration script is generated and inspected in CI. A clean database, initial-to-current upgrade, hardening rollback and re-apply are exercised against SQL Server 2025 Express while preserving representative existing data across the non-destructive hardening upgrade.

## Database principals

- `ledgerflow_app`: runtime read/write on normal core/accounting/security data, SELECT+INSERT on audit, and explicit DENY UPDATE/DELETE on `audit.AuditEvent`.
- `ledgerflow_migration`: deployment-only DDL/schema control plus EF migration-history access; it is not a runtime principal.
- `ledgerflow_readonly`: optional SELECT-only reporting/support role.

Posted-financial immutability, posting procedures and reversal permissions remain owned by their later workflow stages; this foundation does not pretend those services already exist.

## Integrity diagnostics

`DatabaseIntegrityDiagnostics` provides a read-only suite for zero-tolerance checks including unbalanced posted journals, insufficient posted journal lines, posted vouchers without journals, AR/AP control-line party mismatches, duplicate master/official numbers, duplicate command IDs, invalid source-document ownership and posted trial-balance difference. CI also executes `DBCC CHECKCONSTRAINTS WITH ALL_CONSTRAINTS`.

## Verification boundary

The persistent CI gate runs on a real SQL Server 2025 Express container and verifies the approved engine build, both collations, clean migration, schema/table count, keys/ownership, unique indexes, journal-line checks, rowversion concurrency, CommandId uniqueness, Arabic/mixed text round trips, JOD precision, audit append-only enforcement, diagnostics, migration history, upgrade/rollback/re-apply and model/migration consistency.

Posting, reversal, backup/restore, Windows Service deployment, office-LAN behavior and physical printing are intentionally not claimed by this database foundation.
