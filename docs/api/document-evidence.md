# Document evidence API

LedgerFlow stores controlled evidence in two layers:

- metadata, linkage, privacy classification, retention and SHA-256 integrity state in SQL Server;
- immutable binary payloads behind the `IDocumentBinaryStore` abstraction.

The binary payload is never embedded in financial rows. Existing `acct.SourceDocumentReference` records remain external-document references and are not converted into managed binary attachments.

## Authorization

- `Documents.View`: read evidence metadata.
- `Documents.Download`: read binary content.
- `Documents.Manage`: create evidence and append immutable versions.
- `Documents.Delete`: request controlled evidence disposal after governance checks.
- `Documents.Restricted`: required in addition to the relevant operation permission when evidence inherits `SensitivePersonal` or `Restricted` classification.

Application services repeat authorization checks; endpoint policy is not the only authorization boundary.

## Privacy inheritance

A new evidence record must link to an existing `privacy.GovernedRecord`. The evidence classification cannot be lower than the linked record classification, and its retention date cannot be earlier than the governed record retention date.

If the linked governed record changes between policy resolution and persistence, creation fails with a concurrency conflict rather than persisting stale inherited policy.

## Upload

`POST /api/v1/documents` accepts a raw request body and query metadata:

- `recordType`
- `recordId`
- `documentType`
- `fileName`
- optional `contentType`
- `requestedClassification`
- `requestedRetentionDays`

A controlled upload requires `Content-Length`. The optional `X-Content-SHA256` header permits caller-provided integrity verification. LedgerFlow always computes SHA-256 server-side.

Before SQL metadata is created, LedgerFlow writes the payload under a server-generated storage key, reopens it, verifies length/SHA-256, and sends the verified stream through `IDocumentMalwareScanner`. Only a `Clean` verdict can become managed evidence. Threat detection, scanner unavailability, scanner error, or scan timeout fails closed and triggers compensating binary deletion.

The default adapter is `ExternalProcessDocumentMalwareScanner`. Deployments configure `DocumentSecurity:MalwareScanner:ExecutablePath`, arguments, exit codes and timeout. The repository default intentionally leaves the executable blank, so uploads are rejected until a scanner is configured. This supports ClamAV-style or enterprise command-line scanners without coupling the document domain to a vendor package.

`POST /api/v1/documents/{id}/versions` appends a new immutable version. Existing version rows are not updated. Each accepted version persists its clean-scan engine, optional signature version, and scan timestamp.

## Read and download

Metadata:

- `GET /api/v1/documents?recordType=...&recordId=...`
- `GET /api/v1/documents/{id}`
- `GET /api/v1/documents/{id}/versions`

Binary:

- `GET /api/v1/documents/{id}/content`
- `GET /api/v1/documents/{id}/versions/{versionNumber}/content`

Before returning binary content, LedgerFlow requires persisted clean-scan evidence, recomputes payload SHA-256 and length and compares both values with persisted metadata. A mismatch fails closed with `DOCUMENT_INTEGRITY_FAULT`.

Versions created before malware-scan assurance have null scan metadata by design and are not silently grandfathered as clean. They must be re-scanned/re-ingested through a controlled migration or administrative workflow before download can be re-enabled.

Authorized metadata views and downloads of `SensitivePersonal` or `Restricted` evidence emit attributable audit events with company/user/correlation identity. Audit payloads record identifiers, version/hash evidence and control state rather than file contents.

## Storage and orphan control

The default binary provider is filesystem-backed and resolves only server-generated storage keys beneath the configured `DocumentStorage:RootPath`. Traversal segments are rejected.

If binary persistence succeeds but SQL metadata persistence fails, the application immediately performs compensating binary deletion. Crash-window orphan reconciliation remains an operational hardening item for the later assurance batch.

Production deployments must configure `DocumentStorage:RootPath` to a durable, backed-up and access-controlled volume. The repository default is suitable for development and controlled test environments only.


## Controlled deletion

`DELETE /api/v1/documents/{id}` accepts a reason and the current base64 SQL Server rowversion. The caller needs `Documents.Delete`, plus `Documents.Restricted` when the evidence inherits a restricted classification.

Deletion is governance-controlled rather than a direct row/file delete:

1. LedgerFlow resolves the linked governed record, effective retention date and active `privacy.LegalHold` state.
2. Active legal hold returns `DOCUMENT_LEGAL_HOLD_BLOCK`; unexpired retention returns `DOCUMENT_RETENTION_BLOCK`.
3. Eligible evidence is moved transactionally to a durable deletion-pending tombstone and `DOCUMENT_EVIDENCE_DELETION_AUTHORIZED` is appended to audit.
4. Normal metadata/download queries exclude deletion-pending evidence immediately.
5. All immutable binary versions are purged. Storage failure leaves the tombstone pending so a later retry can resume safely.
6. After binary purge, LedgerFlow marks the evidence deleted and appends `DOCUMENT_EVIDENCE_DELETED`.

The SQL metadata/version lineage is retained as a tombstone for auditability; controlled deletion removes binary content, not the historical evidence of the control action.

## Audit event types

Managed evidence operations use the existing append-only `audit.AuditEvent` boundary:

- `DOCUMENT_EVIDENCE_UPLOADED`
- `DOCUMENT_EVIDENCE_VERSION_ADDED`
- `DOCUMENT_EVIDENCE_RESTRICTED_VIEWED`
- `DOCUMENT_EVIDENCE_RESTRICTED_DOWNLOADED`
- `DOCUMENT_EVIDENCE_DELETION_AUTHORIZED`
- `DOCUMENT_EVIDENCE_DELETED`

These events are attributable through company, user, occurrence time and correlation ID.


## Linked business-record policy discovery

`GET /api/v1/documents/policy?recordType={type}&recordId={id}` requires `Documents.View` and exposes the effective evidence-governance envelope for the linked business record:

- canonical record type and id;
- inherited classification;
- effective retention-until date.

The endpoint is intentionally read-only. If the source business record has not been registered in P21 privacy governance, it returns `DOCUMENT_POLICY_NOT_FOUND`. Document Management does not create or guess a retention policy, classification, legal basis or governed-record registration.

Desktop attachment requests send the weakest valid requested strengthening (`Public`, one day). This is not the effective policy. The server always inherits the linked P21 record's classification and retention and rejects attempts to weaken them. The minimal request prevents the Desktop client from making legal/privacy-policy decisions.

## Desktop transaction-to-evidence navigation

The WPF client exposes the same reusable Supporting Evidence panel inside the current Manual Journal, Receipt and Payment workspaces.

Canonical linkage is:

- Manual Journal → `JournalEntry:{JournalId}`;
- Receipt → `Voucher:{VoucherId}`;
- Payment → `Voucher:{VoucherId}`.

The existing `acct.SourceDocumentReference` remains a separate external-reference concept and is not treated as a P20 binary attachment.

The panel:

- discovers the linked P21 evidence policy before enabling attachment;
- lists evidence attached to the exact business-record identity;
- displays immutable version lineage and persisted SHA-256;
- supports new evidence and immutable version upload;
- verifies downloaded bytes against the persisted SHA-256 before accepting them;
- provides in-memory preview for verified image/text content;
- requires an explicit user-selected path for verified copies;
- does not create unmanaged temporary copies for preview;
- clears stale evidence immediately when the parent workspace changes record identity.

Evidence refresh failures are isolated from accounting commands. A saved/posted/reversed financial transaction is never reported as failed merely because the evidence service cannot refresh afterward.

### Governance prerequisite

Current P21 persistence does not automatically register every Journal/Voucher as a `privacy.GovernedRecord`. Therefore attachment remains fail-closed until an authorized P21 process has linked the source record to a real classification/retention policy. The Desktop surfaces that state instead of inventing a policy. Final P20 release readiness must reconcile this provisioning boundary before ERP-014 can be marked implemented.
