# Advanced Audit & Compliance API

## Purpose

The Advanced Audit & Compliance surface provides tamper-evident SHA-256 audit chain sealing and cryptographic verification, automated compliance anomaly scanning (Segregation of Duties, workflow overrides, period reopen anomalies, audit gaps, authority freshness, and subledger reconciliation), finding lifecycle management (acknowledge and resolve with optimistic concurrency), unified compliance posture dashboards, formal compliance attestations across regulatory checkpoints (`PR-TAX`, `PR-EINV`, `PR-IFRS`, `PR-PAYROLL`, `PR-PRIVACY`, `PR-MARKET`, `INTERNAL-ASSURANCE`), PII-redacted auditor evidence packs with SHA-256 manifest verification, and bilingual executive and evidence-pack print/export models.

All cryptographic chain root and seal hash computations, anomaly detection rules, PII redaction, manifest hashing, and checkpoint readiness evaluations execute exclusively on the server.

## Authorization

Every route requires an authenticated user scoped to a company (`401` if unauthenticated, `403` if missing the required permission). Users with unrelated permissions (such as `Journal.View`) are denied by default.

| Permission | Routes |
| --- | --- |
| `Compliance.View` | `GET /dashboard`, `GET /findings`, `GET /attestations` |
| `Compliance.View` + `Reports.Print` | `GET /dashboard/print-model?purpose=Print` (default `purpose`) |
| `Compliance.View` + `Reports.Export` | `GET /dashboard/print-model?purpose=Export` |
| `Audit.View` | `GET /seals`, `GET /seals/verify`, `GET /evidence-packs`, `GET /evidence-packs/{packId}`, `GET /evidence-packs/{packId}/verify` |
| `Audit.View` + `Reports.Print` | `GET /evidence-packs/{packId}/print-model?purpose=Print` (default `purpose`) |
| `Audit.View` + `Reports.Export` | `GET /evidence-packs/{packId}/print-model?purpose=Export` |
| `Audit.Seal` | `POST /seals` |
| `Compliance.Manage` | `POST /scans`, `POST /findings/{findingId}/acknowledge`, `POST /findings/{findingId}/resolve` |
| `Compliance.Attest` | `POST /attestations`, `POST /attestations/{attestationId}/revoke` |
| `Audit.Export` | `POST /evidence-packs` |

## Routes

Published in OpenAPI 3.2 (`/openapi/v1.json`) under the `"Compliance"` tag:

```text
GET    /api/v1/compliance/dashboard
GET    /api/v1/compliance/dashboard/print-model[?purpose={Print|Export}]
GET    /api/v1/compliance/seals
POST   /api/v1/compliance/seals
GET    /api/v1/compliance/seals/verify
POST   /api/v1/compliance/scans
GET    /api/v1/compliance/findings[?category={...}&severity={Info|Warning|High|Critical}&status={Open|Acknowledged|Resolved}]
POST   /api/v1/compliance/findings/{findingId}/acknowledge
POST   /api/v1/compliance/findings/{findingId}/resolve
GET    /api/v1/compliance/attestations[?checkpointKey={key}&status={Active|Revoked}]
POST   /api/v1/compliance/attestations
POST   /api/v1/compliance/attestations/{attestationId}/revoke
GET    /api/v1/compliance/evidence-packs
GET    /api/v1/compliance/evidence-packs/{packId}
POST   /api/v1/compliance/evidence-packs
GET    /api/v1/compliance/evidence-packs/{packId}/verify
GET    /api/v1/compliance/evidence-packs/{packId}/print-model[?purpose={Print|Export}]
```

## Maintenance Mode Metadata

All 7 mutating endpoints (`POST /seals`, `POST /scans`, `POST /findings/{findingId}/acknowledge`, `POST /findings/{findingId}/resolve`, `POST /attestations`, `POST /attestations/{attestationId}/revoke`, `POST /evidence-packs`) attach `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses these writes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. All 10 read-only `GET` endpoints remain available.

## Idempotency, Concurrency & Integrity Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`ComplianceContracts.cs`).
- Cryptographic sealing (`POST /seals`) and evidence pack generation (`POST /evidence-packs`) require a non-empty client-supplied `Guid CommandId` (ADR-013):
  - Replaying the same `CommandId` with identical parameters returns the original seal or evidence pack idempotently.
  - Reusing a `CommandId` with different parameters fails closed with `409 COMPLIANCE_COMMAND_ID_REUSE_MISMATCH`.
  - Submitting a concurrent mutation while the same `CommandId` is still executing fails closed with `409 COMPLIANCE_COMMAND_IN_PROGRESS`.
- Optimistic concurrency is enforced via required base64-encoded 8-byte `RowVersionBase64` tokens on finding acknowledgement, finding resolution, and attestation revocation; stale tokens fail closed with `409 COMPLIANCE_CONCURRENCY_CONFLICT`.
- Auditor evidence pack manifests redact sensitive PII and credential keys server-side before hashing and persistence.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, and `correlationId`.

| Condition | Status | `code` |
| --- | --- | --- |
| Missing/invalid identifier, enum filter, `CommandId`, `RowVersionBase64`, or output `purpose` | 400 | `COMPLIANCE_VALIDATION_FAILED` |
| Invalid date/time window (`ToUtc < FromUtc`) | 400 | `COMPLIANCE_INVALID_WINDOW` |
| Invalid `FiscalYearId` | 400 | `COMPLIANCE_INVALID_FISCAL_YEAR` |
| Domain validation failure (e.g., unknown checkpoint key or invalid attestation validity window) | 400 | `COMPLIANCE_DOMAIN_RULE_VIOLATION` |
| Missing required `Audit.*`, `Compliance.*`, `Reports.Print`, or `Reports.Export` permission | 403 | `COMPLIANCE_FORBIDDEN` |
| Finding, attestation, or evidence pack not found | 404 | `COMPLIANCE_RESOURCE_NOT_FOUND` |
| No unsealed audit events available when sealing | 409 | `COMPLIANCE_NO_UNSEALED_AUDIT_EVENTS` |
| Finding already resolved or attestation already revoked | 409 | `COMPLIANCE_FINDING_ALREADY_RESOLVED` / `COMPLIANCE_ATTESTATION_ALREADY_REVOKED` |
| Optimistic concurrency conflict (`RowVersionBase64` mismatch) | 409 | `COMPLIANCE_CONCURRENCY_CONFLICT` |
| `CommandId` reused with different parameters or already executing | 409 | `COMPLIANCE_COMMAND_ID_REUSE_MISMATCH` / `COMPLIANCE_COMMAND_IN_PROGRESS` |
| Company profile missing or non-JOD/3-decimal policy invalid on print-model | 500 | `COMPLIANCE_PRINT_COMPANY_PROFILE_MISSING` / `COMPLIANCE_PRINT_COMPANY_POLICY_INVALID` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
