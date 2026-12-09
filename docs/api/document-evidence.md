# Document evidence API

LedgerFlow stores controlled evidence in two layers:

- metadata, linkage, privacy classification, retention and SHA-256 integrity state in SQL Server;
- immutable binary payloads behind the `IDocumentBinaryStore` abstraction.

The binary payload is never embedded in financial rows. Existing `acct.SourceDocumentReference` records remain external-document references and are not converted into managed binary attachments.

## Authorization

- `Documents.View`: read evidence metadata.
- `Documents.Download`: read binary content.
- `Documents.Manage`: create evidence and append immutable versions.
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

`POST /api/v1/documents/{id}/versions` appends a new immutable version. Existing version rows are not updated.

## Read and download

Metadata:

- `GET /api/v1/documents?recordType=...&recordId=...`
- `GET /api/v1/documents/{id}`
- `GET /api/v1/documents/{id}/versions`

Binary:

- `GET /api/v1/documents/{id}/content`
- `GET /api/v1/documents/{id}/versions/{versionNumber}/content`

Before returning binary content, LedgerFlow recomputes payload SHA-256 and length and compares both values with persisted metadata. A mismatch fails closed with `DOCUMENT_INTEGRITY_FAULT`.

## Storage and orphan control

The default binary provider is filesystem-backed and resolves only server-generated storage keys beneath the configured `DocumentStorage:RootPath`. Traversal segments are rejected.

If binary persistence succeeds but SQL metadata persistence fails, the application immediately performs compensating binary deletion. Crash-window orphan reconciliation remains an operational hardening item for the later assurance batch.

Production deployments must configure `DocumentStorage:RootPath` to a durable, backed-up and access-controlled volume. The repository default is suitable for development and controlled test environments only.
