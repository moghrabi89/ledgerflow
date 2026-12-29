# Budgeting & Forecasting API

## Purpose

The Budgeting & Forecasting surface manages versioned fiscal-year budgets (`OriginalBudget`, `RevisedBudget`, `RollingForecast`, `Scenario`), annual-to-period allocations, immutable approval/lock lifecycle transitions, auditable budget revisions (`Transfer`, `Supplementary`, `Reduction`), full-outer-union Budget-vs-Actual variance reporting reconciled directly to posted General Ledger (`JournalEntryLine`) activity, rolling forecasts (actuals for closed periods + remaining budget for open periods), and print/export output snapshots.

All monetary rounding (JOD 3 decimals), allocation remainder adjustment, revision conservation checks, workflow approval bindings (`ContentSha256`), and GL reconciliation checks execute exclusively on the server.

## Authorization

Every route requires an authenticated user scoped to a company (`401` if unauthenticated, `403` if missing the required permission).

| Permission | Routes |
| --- | --- |
| `Budgeting.View` | `GET /versions`, `GET /versions/{versionId}`, `GET /versions/{versionId}/variance`, `GET /versions/{versionId}/rolling-forecast` |
| `Budgeting.View` + `Reports.Print` | `GET /versions/{versionId}/variance/print-model?purpose=Print`, `GET /versions/{versionId}/rolling-forecast/print-model?purpose=Print` (default `purpose`) |
| `Budgeting.View` + `Reports.Export` | `GET /versions/{versionId}/variance/print-model?purpose=Export`, `GET /versions/{versionId}/rolling-forecast/print-model?purpose=Export` |
| `Budgeting.Manage` | `POST /versions`, `PUT /versions/{versionId}/lines`, `POST /versions/{versionId}/revisions` |
| `Budgeting.Approve` | `POST /versions/{versionId}/approve`, `POST /revisions/{revisionId}/approve` |
| `Budgeting.Lock` | `POST /versions/{versionId}/lock` |

## Routes

Published in OpenAPI 3.2 (`/openapi/v1.json`) under the `"Budgeting & Forecasting"` tag:

```text
GET    /api/v1/budgeting/versions[?fiscalYearId={id}&budgetCode={code}&status={Draft|Approved|Locked|Superseded}]
GET    /api/v1/budgeting/versions/{versionId}
POST   /api/v1/budgeting/versions
PUT    /api/v1/budgeting/versions/{versionId}/lines
POST   /api/v1/budgeting/versions/{versionId}/approve
POST   /api/v1/budgeting/versions/{versionId}/lock
POST   /api/v1/budgeting/versions/{versionId}/revisions
POST   /api/v1/budgeting/revisions/{revisionId}/approve
GET    /api/v1/budgeting/versions/{versionId}/variance[?fromPeriodNo={n}&toPeriodNo={n}&accountId={id}&branchId={id}&departmentId={id}&costCenterId={id}&projectId={id}&profitCenterId={id}&includeUnbudgeted={true|false}]
GET    /api/v1/budgeting/versions/{versionId}/rolling-forecast[?closedThroughPeriodNo={n}&accountId={id}&branchId={id}&departmentId={id}&costCenterId={id}&projectId={id}&profitCenterId={id}]
GET    /api/v1/budgeting/versions/{versionId}/variance/print-model[?fromPeriodNo={n}&toPeriodNo={n}&accountId={id}&branchId={id}&departmentId={id}&costCenterId={id}&projectId={id}&profitCenterId={id}&includeUnbudgeted={true|false}&purpose={Print|Export}]
GET    /api/v1/budgeting/versions/{versionId}/rolling-forecast/print-model[?closedThroughPeriodNo={n}&accountId={id}&branchId={id}&departmentId={id}&costCenterId={id}&projectId={id}&profitCenterId={id}&purpose={Print|Export}]
```

## Maintenance Mode Metadata

All 6 mutating endpoints (`POST /versions`, `PUT /versions/{versionId}/lines`, `POST /versions/{versionId}/approve`, `POST /versions/{versionId}/lock`, `POST /versions/{versionId}/revisions`, `POST /revisions/{revisionId}/approve`) attach `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses these writes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. All 6 read-only `GET` endpoints remain available.

## Idempotency & Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`BudgetingContracts.cs`).
- Every mutating request requires a non-empty client-supplied `Guid CommandId` (ADR-013):
  - Replaying the exact same `CommandId` with identical parameters returns the original result idempotently without duplicating versions, lines, or revisions.
  - Reusing a `CommandId` with different parameters fails closed with `409 BUDGET_COMMAND_ID_REUSE_MISMATCH`.
  - Submitting a concurrent mutation while the same `CommandId` is still executing fails closed with `409 BUDGET_COMMAND_IN_PROGRESS`.
- Optimistic concurrency is enforced via optional `ExpectedRowVersion` (base64 token) on draft line updates, version approval/locking, and revision approval; stale tokens fail closed with `409 BUDGET_CONCURRENCY_CONFLICT`.
- When workflow policies `budget-version-approve` or `budget-revision-approve` are active, approval requires an approved workflow bound to the version `ContentSha256` or revision payload; otherwise approval fails closed with `409 BUDGET_WORKFLOW_APPROVAL_REQUIRED`.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, and `correlationId`.

| Condition | Status | `code` |
| --- | --- | --- |
| Missing/non-positive identifier, empty `CommandId`, or invalid code/name/reason | 400 | `BUDGET_INVALID_COMMAND` |
| Invalid enum (`status`, `kind`, `purpose`), threshold ordering, period range, or missing lines | 400 | `BUDGET_INVALID_INPUT` |
| Invalid annual allocation method in request payload | 400 | `BUDGET_INVALID_ALLOCATION` |
| Missing required `Budgeting.*`, `Reports.Print`, or `Reports.Export` permission | 403 | `BUDGET_PERMISSION_DENIED` |
| Fiscal year, budget version, or budget revision not found | 404 | `BUDGET_RESOURCE_NOT_FOUND` |
| Required workflow approval (`budget-version-approve` / `budget-revision-approve`) missing or unbound | 409 | `BUDGET_WORKFLOW_APPROVAL_REQUIRED` |
| Version/revision status does not allow the requested transition (e.g., editing an approved/locked version) | 409 | `BUDGET_INVALID_STATE` |
| `ContentSha256` changed between workflow approval check and commit | 409 | `BUDGET_CONTENT_DRIFT` |
| `CommandId` reused with different parameters | 409 | `BUDGET_COMMAND_ID_REUSE_MISMATCH` |
| `CommandId` execution already in progress | 409 | `BUDGET_COMMAND_IN_PROGRESS` |
| Optimistic concurrency conflict (`ExpectedRowVersion` mismatch) | 409 | `BUDGET_CONCURRENCY_CONFLICT` |
| Non-posting or inactive account referenced in budget/revision line | 422 | `BUDGET_INVALID_ACCOUNT` |
| Duplicate account/period/dimension slice in budget or revision lines | 422 | `BUDGET_DUPLICATE_LINE` |
| Negative planned or annual allocation amount | 422 | `BUDGET_NEGATIVE_AMOUNT` |
| Invalid allocation period count or custom weights | 422 | `BUDGET_INVALID_ALLOCATION` |
| Revision delta would reduce an account/period budget below zero | 422 | `BUDGET_REVISION_NEGATIVE_RESULT` |
| `Transfer` revision net delta is non-zero | 422 | `BUDGET_TRANSFER_NOT_BALANCED` |
| `Supplementary` net delta <= 0 or `Reduction` net delta >= 0 | 422 | `BUDGET_INVALID_REVISION_SIGN` |
| Unknown or inactive organizational dimension referenced | 422 | `BUDGET_INVALID_DIMENSION` |
| Accounting period does not belong to the budget's fiscal year | 422 | `BUDGET_INVALID_PERIOD` |
| Company profile missing or non-JOD/3-decimal policy invalid on print-model | 500 | `COMPANY_PROFILE_MISSING` / `COMPANY_POLICY_INVALID` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
