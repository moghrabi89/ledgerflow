# IFRS Accounting Readiness API

## Purpose

The IFRS Accounting Readiness surface governs versioned accounting policy registers, effective-dated historical policy resolution, versioned financial statement report mappings, deterministic report mapping completeness verification, append-only authority verification records with `PR-IFRS` evidence, production activation gate evaluation, and IFRS 18 transition readiness assessments.

All policy overlap checks, subledger truthfulness validations, mapping completeness SHA-256 computations, workflow approval checks, and production activation gate evaluations execute exclusively on the server through governed Financial Commands.

## Compliance Claim Boundary (`PR-IFRS` / `PR-MARKET`)

LedgerFlow implements technical IFRS-readiness controls and governance evidence; it does **not** certify statutory IFRS compliance on its own.

- Every `GET /api/v1/ifrs/workspace` response includes the mandatory `legalClaimDisclaimer`:
  `"IFRS-readiness controls implemented; external PR-IFRS / PR-MARKET sign-off required before any statutory IFRS compliance claim."`
- Production activation remains `Blocked` until all mandatory authority verifications (`IFRS-2026`, `IFRS-JORDAN`, `JO-JSC-IFRS18`) are fresh and conflict-free, at least one active accounting policy exists, a complete active financial statement mapping exists, and a non-empty `PR-IFRS` external reviewer reference is recorded.
- External `PR-IFRS` and `PR-MARKET` sign-off is required before making any statutory IFRS compliance claim for Jordan or any other jurisdiction.

## Authorization

Dedicated `Ifrs.*` permissions govern every route. Every route requires an authenticated user scoped to a company; an unauthenticated request returns `401` and a missing permission returns `403`.

| Permission | Routes |
| --- | --- |
| `Ifrs.View` | `GET /workspace`, `GET /policies/resolve`, `GET /mappings/{mappingVersionId}/completeness`, `GET /activation-gate` |
| `Ifrs.ManagePolicies` | `POST /policies`, `PUT /policies/{policyVersionId}` |
| `Ifrs.ManageMappings` | `POST /mappings` |
| `Ifrs.Activate` | `POST /policies/{policyVersionId}/activate`, `POST /mappings/{mappingVersionId}/activate`, `POST /authorities/verifications`, `POST /ifrs18-assessments` |

## Routes

```text
GET    /api/v1/ifrs/workspace[?fiscalYearId={id}&asOfDate={yyyy-MM-dd}]
GET    /api/v1/ifrs/policies/resolve?policyCode={code}&entityProfile={profile}&asOfDate={yyyy-MM-dd}
GET    /api/v1/ifrs/mappings/{mappingVersionId}/completeness?fiscalYearId={id}
GET    /api/v1/ifrs/activation-gate[?asOfDate={yyyy-MM-dd}]

POST   /api/v1/ifrs/policies
PUT    /api/v1/ifrs/policies/{policyVersionId}
POST   /api/v1/ifrs/policies/{policyVersionId}/activate

POST   /api/v1/ifrs/mappings
POST   /api/v1/ifrs/mappings/{mappingVersionId}/activate

POST   /api/v1/ifrs/authorities/verifications
POST   /api/v1/ifrs/ifrs18-assessments
```

## Maintenance Mode Metadata

Every mutating IFRS Readiness endpoint (`POST` and `PUT`, 7 routes total) attaches `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses all mutating IFRS routes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. Read-only `GET` queries (workspace summary, effective policy resolution, mapping completeness, and production activation gate) remain available.

## Idempotency & Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`IfrsReadinessContracts.cs`) and published via OpenAPI 3.2 under the `"IFRS Readiness"` tag.
- Every mutating command (`CreateAccountingPolicyVersionRequest`, `UpdateAccountingPolicyVersionRequest`, `ActivateAccountingPolicyVersionRequest`, `CreateReportMappingVersionRequest`, `ActivateReportMappingVersionRequest`, `RecordIfrsAuthorityVerificationRequest`, `SaveIfrs18ReadinessAssessmentRequest`) requires a non-empty client-supplied `Guid CommandId` (ADR-013):
  - Replaying the exact same `CommandId` with identical parameters returns the original persisted result idempotently without duplicate side effects.
  - Reusing a `CommandId` with different parameters fails closed with `409 IFRS_COMMAND_ID_REUSE_MISMATCH`.
  - Submitting a concurrent request while the same `CommandId` is still executing fails closed with `409 IFRS_COMMAND_IN_PROGRESS`.
- Policy draft updates, policy activations, and mapping activations require an optimistic concurrency `RowVersion` token.
- Activating a report mapping version executes a mandatory server-side completeness check against the target fiscal year's posting accounts and trial balance; any blocking completeness issue fails closed with `409 IFRS_MAPPING_INCOMPLETE`.
- Authority verifications are append-only audit records; historical verification evidence is never overwritten.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, and `correlationId`.

| Condition | Status | `code` |
| --- | --- | --- |
| Missing/non-positive identifier, empty `CommandId`, or missing `RowVersion` | 400 | `IFRS_INVALID_COMMAND` |
| Invalid enum value, missing required field, or invalid query parameter | 400 | `IFRS_INVALID_INPUT` |
| Policy `effectiveTo` precedes `effectiveFrom` | 400 | `IFRS_INVALID_EFFECTIVE_DATE_RANGE` |
| Missing required `Ifrs.*` permission | 403 | `IFRS_PERMISSION_DENIED` |
| Policy version, mapping version, fiscal year, or effective policy on `asOfDate` not found | 404 | `IFRS_RESOURCE_NOT_FOUND` |
| Invalid draft/active state transition | 409 | `IFRS_INVALID_STATE_TRANSITION` |
| Overlapping effective date range with an existing Active or Superseded policy | 409 | `IFRS_OVERLAPPING_POLICY_EFFECTIVE_RANGE` |
| Ambiguous policy resolution on `asOfDate` | 409 | `IFRS_POLICY_RESOLUTION_CONFLICT` |
| Report mapping has blocking completeness issues (unmapped active accounts, duplicates, class mismatch, non-posting account, or orphan policy link) | 409 | `IFRS_MAPPING_INCOMPLETE` |
| Required workflow approval (`ifrs-policy-activate` or `ifrs-mapping-activate`) missing or unbound | 409 | `IFRS_WORKFLOW_APPROVAL_REQUIRED` |
| `CommandId` reused with different parameters | 409 | `IFRS_COMMAND_ID_REUSE_MISMATCH` |
| `CommandId` execution already in progress | 409 | `IFRS_COMMAND_IN_PROGRESS` |
| Optimistic concurrency conflict on `RowVersion` | 409 | `IFRS_CONCURRENCY_CONFLICT` |
| Policy claims an unsupported subledger treatment (e.g., PPE Revaluation Model or Inventory LIFO) | 422 | `IFRS_UNSUPPORTED_SUBLEDGER_TREATMENT` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
