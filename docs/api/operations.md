# Enterprise Operations API

## Purpose

The Enterprise Operations surface provides live database health and capacity aggregation (SQL Server 2025 Express capacity, schema compatibility, integrity diagnostics, outbox backlog, audit seal freshness, and SLA compliance evaluation), application release history inspection, append-only operational rehearsal ledger recording (backup/restore, upgrade/rollback, deployment cutover, and disaster recovery drills with exact 40-char `GitCommitSha`, 64-char `ArtifactSha256`, `SchemaVersion`, and `0.000` Trial Balance/AR/AP reconciliation closure checks), mutable-until-archived company-scoped operational SLA policy management, append-only secret- and PII-redacted diagnostics bundles with SHA-256 manifest verification, and bilingual readiness summary and rehearsal verification certificate print/export models.

All rehearsal closure evaluations, SLA compliance calculations, secret/PII redaction, and SHA-256 manifest hashing execute exclusively on the server. All outputs explicitly carry `ProductionDeploymentClaim = false` and bilingual target-environment disclaimers separating controlled technical rehearsals from target-environment handoff obligations and external `PR-MARKET` review. Maintenance Mode (`Operations:MaintenanceMode`) remains strictly configuration-controlled at process startup with no HTTP toggle endpoint.

## Authorization

Every route requires an authenticated user scoped to a company (`401` if unauthenticated, `403` if missing the required permission). Users with unrelated permissions (such as `Journal.View`) are denied by default.

| Permission | Routes |
| --- | --- |
| `Operations.View` | `GET /health-capacity`, `GET /releases`, `GET /rehearsals`, `GET /rehearsals/{rehearsalId}`, `GET /sla-policies`, `GET /diagnostics-bundles`, `GET /diagnostics-bundles/{bundleId}`, `GET /diagnostics-bundles/{bundleId}/verify` |
| `Operations.View` + (`Reports.Print` or `Operations.Manage`) | `GET /health-capacity/print-model?purpose=Print` (default `purpose`), `GET /rehearsals/{rehearsalId}/print-model?purpose=Print` (default `purpose`) |
| `Operations.View` + (`Operations.Diagnostics.Export` or `Reports.Export` or `Operations.Manage`) | `GET /health-capacity/print-model?purpose=Export`, `GET /rehearsals/{rehearsalId}/print-model?purpose=Export` |
| `Operations.Manage` | `POST /rehearsals`, `POST /sla-policies`, `POST /sla-policies/{policyId}/archive` |
| `Operations.Diagnostics.Export` | `POST /diagnostics-bundles` |

## Routes

Published in OpenAPI 3.2 (`/openapi/v1.json`) under the `"Operations"` tag:

```text
GET    /api/v1/operations/health-capacity
GET    /api/v1/operations/health-capacity/print-model[?purpose={Print|Export}]
GET    /api/v1/operations/releases
GET    /api/v1/operations/rehearsals[?kind={BackupRestore|UpgradeRollback|DeploymentCutover|DisasterRecoveryDrill}&outcome={Passed|Failed}]
GET    /api/v1/operations/rehearsals/{rehearsalId}
GET    /api/v1/operations/rehearsals/{rehearsalId}/print-model[?purpose={Print|Export}]
POST   /api/v1/operations/rehearsals
GET    /api/v1/operations/sla-policies[?status={Active|Archived}]
POST   /api/v1/operations/sla-policies
POST   /api/v1/operations/sla-policies/{policyId}/archive
GET    /api/v1/operations/diagnostics-bundles
GET    /api/v1/operations/diagnostics-bundles/{bundleId}
GET    /api/v1/operations/diagnostics-bundles/{bundleId}/verify
POST   /api/v1/operations/diagnostics-bundles
```

## Maintenance Mode Metadata

All 4 mutating endpoints (`POST /rehearsals`, `POST /sla-policies`, `POST /sla-policies/{policyId}/archive`, `POST /diagnostics-bundles`) attach `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses these writes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. All 10 read-only `GET` endpoints remain available.

## Idempotency, Concurrency, Integrity & Redaction Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`EnterpriseOperationsContracts.cs`).
- Recording operational rehearsals (`POST /rehearsals`), upserting SLA policies (`POST /sla-policies`), and generating diagnostics bundles (`POST /diagnostics-bundles`) require a non-empty client-supplied `Guid CommandId` (ADR-013):
  - Replaying the same `CommandId` with identical parameters returns the original record idempotently.
  - Reusing a `CommandId` with different parameters fails closed with `409 OPERATIONS_COMMAND_ID_REUSE_MISMATCH`.
  - Submitting a concurrent mutation while the same `CommandId` is still executing fails closed with `409 OPERATIONS_COMMAND_IN_PROGRESS`.
- Optimistic concurrency is enforced via required base64-encoded 8-byte `RowVersionBase64` tokens on SLA policy archiving (`POST /sla-policies/{policyId}/archive`); stale tokens fail closed with `409 OPERATIONS_CONCURRENCY_CONFLICT`.
- Diagnostics bundle manifests are sanitized server-side against secret/PII markers, sealed with SHA-256 (`ManifestSha256Hex`), and verified in constant time via `GET /diagnostics-bundles/{bundleId}/verify`.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, and `correlationId`.

| Condition | Status | `code` |
| --- | --- | --- |
| Missing/invalid identifier, enum filter, `CommandId`, `RowVersionBase64`, or output `purpose` | 400 | `OPERATIONS_VALIDATION_FAILED` |
| Domain validation failure (e.g., invalid 40-char `GitCommitSha`, 64-char `ArtifactSha256`, or SLA policy threshold bounds) | 400 | `OPERATIONS_DOMAIN_RULE_VIOLATION` |
| Missing required `Operations.*`, `Reports.Print`, or `Reports.Export` permission | 403 | `OPERATIONS_FORBIDDEN` |
| Operational rehearsal run, SLA policy, or diagnostics bundle not found | 404 | `OPERATIONS_RESOURCE_NOT_FOUND` |
| SLA policy already archived | 409 | `OPERATIONS_POLICY_ALREADY_ARCHIVED` |
| Optimistic concurrency conflict (`RowVersionBase64` mismatch) | 409 | `OPERATIONS_CONCURRENCY_CONFLICT` |
| `CommandId` reused with different parameters or already executing | 409 | `OPERATIONS_COMMAND_ID_REUSE_MISMATCH` / `OPERATIONS_COMMAND_IN_PROGRESS` |
| Company profile missing or non-JOD/3-decimal policy invalid on print-model | 500 | `OPERATIONS_PRINT_COMPANY_PROFILE_MISSING` / `OPERATIONS_PRINT_COMPANY_POLICY_INVALID` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
