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


## Linked business-record policy discovery and provisioning

`GET /api/v1/documents/policy?recordType={type}&recordId={id}` requires `Documents.View` and returns the effective evidence-governance envelope for the linked business record:

- canonical record type and id;
- effective classification;
- effective retention-until date.

For the current accounting transaction types (`JournalEntry` and `Voucher`), this request also acts as the controlled provisioning boundary for P21 `privacy.GovernedRecord` state.

Provisioning rules are fail-closed:

- only Posted or Reversed Journal/Voucher records are eligible; Draft records are rejected so evidence cannot outlive a discarded Draft;
- the configured `DocumentGovernance:RetentionPolicyKey` must resolve to exactly one active P21 retention policy applicable to the canonical accounting record date;
- no retention duration or legal basis is invented by Document Management;
- non-party accounting records receive at least the configured baseline classification;
- records with Party-linked or free-text counterparty context receive at least the configured party-linked classification;
- the P21 policy minimum classification can only strengthen this result;
- an existing governed record is never downgraded or shortened; weaker classification/retention is strengthened and audited;
- an inactive, inapplicable, missing or overlapping configured policy blocks evidence governance with `DOCUMENT_GOVERNANCE_POLICY_UNAVAILABLE`;
- provisioning and strengthening are attributable audit events.

The repository default policy key is `ACCOUNTING-EVIDENCE`, with `Confidential` baseline and `SensitivePersonal` party-linked classification. The key identifies a P21 policy; it does not create one. A deployment must define the actual active retention policy through P21 governance before evidence attachment becomes available.

SensitivePersonal/Restricted policy discovery still requires `Documents.Restricted`.

Desktop attachment requests send the weakest valid requested strengthening (`Public`, one day). Those values are not the effective policy. The server inherits and enforces the governed record classification and retention and rejects attempts to weaken them.

## Desktop transaction-to-evidence navigation

The WPF client exposes the same reusable Supporting Evidence panel inside the current Manual Journal, Receipt and Payment workspaces.

Canonical linkage is:

- Manual Journal → `JournalEntry:{JournalId}`;
- Receipt → `Voucher:{VoucherId}`;
- Payment → `Voucher:{VoucherId}`.

The existing `acct.SourceDocumentReference` remains a separate external-reference concept and is not treated as managed P20 binary evidence.

The panel:

- discovers/provisions the linked P21 evidence policy before enabling attachment;
- lists evidence attached to the exact durable business-record identity;
- displays immutable version lineage and persisted SHA-256;
- supports new evidence and immutable version upload;
- verifies downloaded bytes against persisted SHA-256 before accepting them;
- provides in-memory preview for verified image/text content;
- requires an explicit user-selected path for verified copies;
- does not create unmanaged temporary copies for preview;
- clears stale evidence immediately when the parent workspace changes record identity.

Evidence-governance failures remain isolated from accounting truth. A saved, posted or reversed financial command is not changed into a financial failure because evidence provisioning or refresh is unavailable.

## Recovery and binary reconciliation

`GET /api/v1/documents/recovery/audit` requires `Documents.Manage` and performs a non-mutating reconciliation between controlled SQL metadata and the configured binary storage root.

The audit:

- recomputes SHA-256 and length for active expected binaries;
- detects missing, corrupt and unreadable active binaries;
- detects filesystem binaries with no SQL evidence-version reference;
- detects crash-window temporary files;
- detects residual binaries for deletion-pending or already-deleted tombstones;
- returns counts only and does not expose file names or content.

A healthy result requires every active expected binary to verify and every anomaly count to be zero. The audit never deletes or repairs an orphan automatically; incident/recovery operators must preserve evidence, reconcile the recovery point and use controlled remediation.

See `docs/operations/document-evidence-recovery.md`.

## Frozen V1 provenance boundary

The historical frozen V1 release manifest/notes intentionally retain their statement that binary attachment storage was deferred in that V1 candidate. P20 is a later ERP-expansion capability and does not rewrite the immutable meaning of the closed V1 release evidence.

