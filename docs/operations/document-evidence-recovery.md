# Document Evidence Binary Recovery and Reconciliation

LedgerFlow document evidence is a coordinated recovery set: SQL Server contains controlled metadata, retention/legal-hold state, hashes, version lineage and audit events, while the configured document-storage root contains immutable binary payloads.

A database backup by itself is not sufficient evidence that managed attachments are recoverable.

## Recovery-point rule

Before a production backup or restore that must preserve document evidence:

1. enter controlled maintenance and stop document uploads, version additions and controlled deletion;
2. identify the SQL recovery point;
3. capture the SQL backup and document-storage root from the same controlled window — either using `tools/backup-ledgerflow.ps1 -DocumentStoragePath "<absolute-root-path>"` (which copies the binary tree alongside the `.bak` and writes a verified `document-storage.sha256.json` SHA-256 manifest) or equivalent deployment-approved storage tooling;
4. preserve storage metadata required by the target platform;
5. do not place backup bytes, customer documents or credentials in GitHub artifacts;
6. retain the SQL backup identity and binary-storage recovery identity together in the incident/change record.

In production, `DocumentStorage:RootPath` must be configured as an absolute path outside `C:\Program Files\` (for example `D:\LedgerFlowData\document-storage`) with explicit service-account ACLs, never a relative path under the application binaries directory.

The repository does not prescribe a vendor-specific filesystem/snapshot product. Target storage durability, encryption, access control, scheduler/service-account rights and secondary-copy configuration remain deployment controls.

## Post-restore reconciliation

After restoring SQL Server and the matching binary storage root, keep maintenance active and run:

`GET /api/v1/documents/recovery/audit`

The caller requires `Documents.Manage`.

The audit is read-only and checks:

- every active evidence-version storage key exists;
- active binary length matches SQL metadata;
- active binary SHA-256 matches SQL metadata;
- no unexpected binary exists outside the SQL evidence-version inventory;
- no crash-window `.tmp-*` artifact remains;
- deletion-pending tombstones do not retain unexplained binaries after a completed disposal attempt;
- already-deleted tombstones have no residual binary.

A healthy result requires:

- `ActiveExpectedCount == VerifiedActiveCount`;
- Missing = 0;
- Corrupt = 0;
- Unreadable = 0;
- Orphan = 0;
- DeletionPendingBinary = 0;
- DeletedBinaryStillPresent = 0;
- TemporaryArtifact = 0.

## Failure handling

Do not automatically delete an orphan, temporary artifact or residual binary merely to make the audit green.

If reconciliation fails:

1. preserve the SQL and filesystem state;
2. record the recovery point and audit counts;
3. determine whether the mismatch represents incomplete restore, crash-window write, incomplete controlled deletion, storage loss or unauthorized change;
4. select a matching verified recovery point or perform a separately authorized forensic remediation;
5. rerun the audit;
6. reopen document writes only after the result is healthy and the normal SQL recovery gates also pass.

A corrupt or missing active binary is an integrity fault even if its database row remains readable.

## Upload crash boundary

Normal upload writes use a server-generated storage key, a temporary file, SHA-256 readback and malware scan before SQL evidence metadata is committed. If a process fails after the immutable file is moved but before metadata commits, the file can remain as an orphan. The recovery audit intentionally detects that state; it does not silently discard potential evidence.

Controlled deletion uses the inverse durable boundary: SQL first records a deletion-pending tombstone, then binaries are purged, then SQL records final deletion. A crash between those steps remains visible to the recovery audit and can be retried under the retention/legal-hold rules.

## Relationship to SQL restore

This document supplements `docs/operations/restore-runbook.md`. SQL restore acceptance, DBCC, schema compatibility, accounting reconciliation and CommandExecution preservation remain mandatory. Document evidence recovery adds a second coordinated integrity surface; it does not replace the existing ledger recovery gates.
