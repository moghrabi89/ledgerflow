# Privacy Subject Requests

## Purpose

LedgerFlow records and controls data-subject requests without allowing privacy workflow actions to silently destroy retained accounting, tax or legal evidence.

The controlled request kinds are access, correction, data portability, erasure or concealment, restriction of processing, objection to processing and withdrawal of prior consent.

Statutory calendars are not hard-coded into transaction code. Each request stores an explicit UTC due date so deployments can apply the current Jordan business-day calendar and later regulatory changes without changing accounting behavior.

## API

- `GET /api/v1/privacy/subject-requests`
- `GET /api/v1/privacy/subject-requests/{id}`
- `POST /api/v1/privacy/subject-requests`
- `POST /api/v1/privacy/subject-requests/{id}/review`
- `POST /api/v1/privacy/subject-requests/{id}/decision`
- `POST /api/v1/privacy/subject-requests/{id}/complete`

Read operations require `Privacy.Requests.View`. Mutating operations require `Privacy.Requests.Manage`. The application layer repeats authorization checks.

## Retention and legal-hold conflict

Erasure or concealment is re-evaluated at review, approval and completion boundaries. Active retention yields `ACTIVE_RETENTION`; active legal hold yields `ACTIVE_LEGAL_HOLD`. Either condition moves the request to `BlockedRetentionConflict`.

The workflow never deletes governed records. Completion records a controlled evidence reference only. Actual export, correction, redaction, concealment or erasure execution remains a separate controlled adapter.

## Audit minimization

Lifecycle changes write append-only `audit.AuditEvent` entries. Audit JSON contains only request key, request kind, workflow status and target count. Subject identifiers, request scope and personal-data payloads are excluded from the audit JSON.

## Concurrency

Subject requests use SQL Server rowversion. Every lifecycle mutation requires the current opaque Base64 token.

## Current boundary

This batch does not yet implement automated personal-data payload export, direct source-data mutation/redaction, UI/log masking, controller/processor/DPO registers, DPIA/breach workflows or backup/restore privacy reconciliation.


## Verifiable access and portability completion

Access and portability requests require a controlled completion reference plus a SHA-256 hash for the generated delivery/export artifact.

The hash proves which artifact satisfied the approved request without persisting the export payload inside the accounting database. Other request kinds may carry an artifact hash when an external controlled artifact is produced.

Completion still does not directly erase, conceal or rewrite governed accounting/source records. Module-specific execution adapters remain responsible for any authorized mutation and must preserve retention/legal-hold constraints.
