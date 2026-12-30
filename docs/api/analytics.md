# Reporting & Business Intelligence (Analytics) API

## Purpose

The Analytics & Business Intelligence surface provides executive financial KPI scorecards (11 canonical liquidity, profitability, leverage, working-capital, and budget-execution indicators), multi-period revenue/expense/margin/budget trends, 5-dimension (`Branch`, `CostCenter`, `Project`, `Department`, `Salesperson`) performance breakdowns, configurable KPI target thresholds with alert evaluation and archiving, saved report definitions with immutability locking, tamper-evident executive management BI packs with SHA-256 manifest verification, formula-neutralized UTF-8 BOM CSV exports, and bilingual executive and management-pack print/export models.

All KPI formulas, threshold alert evaluations, dimensional allocations, CSV formula neutralization, and SHA-256 manifest hashing execute exclusively on the server. All outputs are explicitly labeled `OperationalIndicator` (`IsStatutoryStatement = false`) and carry bilingual non-statutory disclaimers distinguishing them from statutory IFRS financial statements.

## Authorization

Every route requires an authenticated user scoped to a company (`401` if unauthenticated, `403` if missing the required permission). Users with unrelated permissions (such as `Journal.View`) are denied by default.

| Permission | Routes |
| --- | --- |
| `Analytics.View` | `GET /scorecard`, `GET /trends`, `GET /dimensions`, `GET /kpi-targets`, `GET /saved-reports`, `GET /management-packs`, `GET /management-packs/{packId}`, `GET /management-packs/{packId}/verify` |
| `Analytics.View` + `Reports.Print` | `GET /scorecard/print-model?purpose=Print` (default `purpose`), `GET /management-packs/{packId}/print-model?purpose=Print` (default `purpose`) |
| `Analytics.View` + (`Analytics.Export` or `Reports.Export`) | `GET /scorecard/print-model?purpose=Export`, `GET /management-packs/{packId}/print-model?purpose=Export` |
| `Analytics.Export` | `GET /scorecard/export.csv`, `GET /trends/export.csv` |
| `Analytics.Manage` | `POST /kpi-targets`, `POST /kpi-targets/{targetId}/archive`, `POST /saved-reports`, `POST /saved-reports/{reportId}/lock`, `POST /management-packs` |

## Routes

Published in OpenAPI 3.2 (`/openapi/v1.json`) under the `"Analytics"` tag:

```text
GET    /api/v1/analytics/scorecard[?fiscalYearId={id}&accountingPeriodId={id}&asOfDate={yyyy-MM-dd}]
GET    /api/v1/analytics/scorecard/export.csv[?fiscalYearId={id}&accountingPeriodId={id}&asOfDate={yyyy-MM-dd}]
GET    /api/v1/analytics/scorecard/print-model[?fiscalYearId={id}&accountingPeriodId={id}&asOfDate={yyyy-MM-dd}&purpose={Print|Export}]
GET    /api/v1/analytics/trends[?fiscalYearId={id}]
GET    /api/v1/analytics/trends/export.csv[?fiscalYearId={id}]
GET    /api/v1/analytics/dimensions?dimensionType={Branch|CostCenter|Project|Department|Salesperson}[&fiscalYearId={id}&fromDate={yyyy-MM-dd}&toDate={yyyy-MM-dd}]
GET    /api/v1/analytics/kpi-targets[?fiscalYearId={id}&status={Active|Archived}]
POST   /api/v1/analytics/kpi-targets
POST   /api/v1/analytics/kpi-targets/{targetId}/archive
GET    /api/v1/analytics/saved-reports[?kind={...}&status={Active|Locked}]
POST   /api/v1/analytics/saved-reports
POST   /api/v1/analytics/saved-reports/{reportId}/lock
GET    /api/v1/analytics/management-packs
GET    /api/v1/analytics/management-packs/{packId}
POST   /api/v1/analytics/management-packs
GET    /api/v1/analytics/management-packs/{packId}/verify
GET    /api/v1/analytics/management-packs/{packId}/print-model[?purpose={Print|Export}]
```

## CSV Download Security

`GET /api/v1/analytics/scorecard/export.csv` and `GET /api/v1/analytics/trends/export.csv` return:
- `Content-Type: text/csv; charset=utf-8` with a UTF-8 BOM (`EF BB BF`) for reliable Arabic/Excel rendering.
- `X-Content-Type-Options: nosniff`.
- Sanitized `Content-Disposition: attachment; filename="..."`.
- Server-side spreadsheet formula neutralization (`=`, `+`, `-`, `@`, `\t`, `\r`) on non-numeric cells.

## Maintenance Mode Metadata

All 5 mutating endpoints (`POST /kpi-targets`, `POST /kpi-targets/{targetId}/archive`, `POST /saved-reports`, `POST /saved-reports/{reportId}/lock`, `POST /management-packs`) attach `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses these writes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. All 12 read-only `GET` endpoints remain available.

## Idempotency, Concurrency & Integrity Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`AnalyticsContracts.cs`).
- KPI target upserts (`POST /kpi-targets`), saved report definitions (`POST /saved-reports`), and management pack generation (`POST /management-packs`) require a non-empty client-supplied `Guid CommandId` (ADR-013):
  - Replaying the same `CommandId` with identical parameters returns the original record idempotently.
  - Reusing a `CommandId` with different parameters fails closed with `409 ANALYTICS_COMMAND_ID_REUSE_MISMATCH`.
  - Submitting a concurrent mutation while the same `CommandId` is still executing fails closed with `409 ANALYTICS_COMMAND_IN_PROGRESS`.
- Optimistic concurrency is enforced via required base64-encoded 8-byte `RowVersionBase64` tokens on KPI target archiving and saved report locking; stale tokens fail closed with `409 ANALYTICS_CONCURRENCY_CONFLICT`.
- Management pack manifests are hashed server-side with SHA-256 and verified in constant time via `GET /management-packs/{packId}/verify`.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, and `correlationId`.

| Condition | Status | `code` |
| --- | --- | --- |
| Missing/invalid identifier, enum filter, `CommandId`, `RowVersionBase64`, or output `purpose` | 400 | `ANALYTICS_VALIDATION_FAILED` |
| Invalid `FiscalYearId` or `AccountingPeriodId` | 400 | `ANALYTICS_INVALID_FISCAL_YEAR` / `ANALYTICS_INVALID_PERIOD` |
| Missing or invalid `DimensionType` / `DimensionId` | 400 | `ANALYTICS_INVALID_DIMENSION` |
| Domain validation failure (e.g., unrecognized KPI code or inverted threshold order) | 400 | `ANALYTICS_DOMAIN_RULE_VIOLATION` |
| Missing required `Analytics.*`, `Reports.Print`, or `Reports.Export` permission | 403 | `ANALYTICS_FORBIDDEN` |
| KPI target, saved report, or management pack not found | 404 | `ANALYTICS_RESOURCE_NOT_FOUND` |
| Target already archived or saved report already locked | 409 | `ANALYTICS_TARGET_ALREADY_ARCHIVED` / `ANALYTICS_REPORT_ALREADY_LOCKED` |
| Optimistic concurrency conflict (`RowVersionBase64` mismatch) | 409 | `ANALYTICS_CONCURRENCY_CONFLICT` |
| `CommandId` reused with different parameters or already executing | 409 | `ANALYTICS_COMMAND_ID_REUSE_MISMATCH` / `ANALYTICS_COMMAND_IN_PROGRESS` |
| Company profile missing or non-JOD/3-decimal policy invalid on print-model | 500 | `ANALYTICS_PRINT_COMPANY_PROFILE_MISSING` / `ANALYTICS_PRINT_COMPANY_POLICY_INVALID` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
