# Financial Statements API

## Purpose

The Financial Statements surface generates reconciled IFRS-oriented financial statement packages directly from posted General Ledger (`JournalEntryLine`) balances and governed versioned `ReportMappingVersion` definitions, supports line-to-GL drill-down, provides print/export output snapshots, and publishes immutable versioned statement packages with deterministic SHA-256 content hashes.

All balance-sheet identity checks, equity roll-forward reconciliations, indirect cash-flow reconciliations, mapping completeness validations, workflow approval checks, and immutable snapshot publications execute exclusively on the server.

## Compliance Claim Boundary (`PR-IFRS` / `PR-MARKET`)

LedgerFlow reconciles financial statements to posted Trial Balance activity and governed report mappings; it does **not** certify statutory IFRS compliance on its own.

- Every `GET /api/v1/financial-statements/package`, `GET /api/v1/financial-statements/package/print-model`, `POST /api/v1/financial-statements/packages/publish`, and published package response includes the mandatory `legalClaimDisclaimer`:
  `"Financial statements reconcile to posted Trial Balance and governed mappings; external PR-IFRS / PR-MARKET sign-off is required before any statutory IFRS compliance claim."`
- External `PR-IFRS` and `PR-MARKET` sign-off is required before making any statutory IFRS compliance claim for Jordan or any other jurisdiction.

## Authorization

Every route requires an authenticated user scoped to a company (`401` if unauthenticated, `403` if missing the required permission).

| Permission | Routes |
| --- | --- |
| `Reports.View` | `GET /package`, `GET /sofp`, `GET /sopl`, `GET /soce`, `GET /cash-flow`, `GET /drilldown`, `GET /packages`, `GET /packages/{packageId}` |
| `Reports.View` + `Reports.Print` | `GET /package/print-model?purpose=Print` (default `purpose`) |
| `Reports.View` + `Reports.Export` | `GET /package/print-model?purpose=Export` |
| `FinancialStatements.Publish` | `POST /packages/publish` |

## Routes

```text
GET    /api/v1/financial-statements/package[?fiscalYearId={id}&fromDate={yyyy-MM-dd}&toDate={yyyy-MM-dd}&comparativeFiscalYearId={id}&comparativeFromDate={yyyy-MM-dd}&comparativeToDate={yyyy-MM-dd}&reportMappingVersionId={id}&dimensionKind={kind}&dimensionId={id}&includeNotes={true|false}]
GET    /api/v1/financial-statements/sofp[?fiscalYearId={id}&fromDate={yyyy-MM-dd}&toDate={yyyy-MM-dd}&comparativeFiscalYearId={id}&comparativeFromDate={yyyy-MM-dd}&comparativeToDate={yyyy-MM-dd}&reportMappingVersionId={id}&dimensionKind={kind}&dimensionId={id}]
GET    /api/v1/financial-statements/sopl[?fiscalYearId={id}&fromDate={yyyy-MM-dd}&toDate={yyyy-MM-dd}&comparativeFiscalYearId={id}&comparativeFromDate={yyyy-MM-dd}&comparativeToDate={yyyy-MM-dd}&reportMappingVersionId={id}&dimensionKind={kind}&dimensionId={id}]
GET    /api/v1/financial-statements/soce[?fiscalYearId={id}&fromDate={yyyy-MM-dd}&toDate={yyyy-MM-dd}&comparativeFiscalYearId={id}&comparativeFromDate={yyyy-MM-dd}&comparativeToDate={yyyy-MM-dd}&reportMappingVersionId={id}&dimensionKind={kind}&dimensionId={id}]
GET    /api/v1/financial-statements/cash-flow[?fiscalYearId={id}&fromDate={yyyy-MM-dd}&toDate={yyyy-MM-dd}&comparativeFiscalYearId={id}&comparativeFromDate={yyyy-MM-dd}&comparativeToDate={yyyy-MM-dd}&reportMappingVersionId={id}&dimensionKind={kind}&dimensionId={id}]
GET    /api/v1/financial-statements/drilldown?reportMappingVersionId={id}&lineCode={code}&fromDate={yyyy-MM-dd}&toDate={yyyy-MM-dd}[&dimensionKind={kind}&dimensionId={id}]
GET    /api/v1/financial-statements/package/print-model[?fiscalYearId={id}&fromDate={yyyy-MM-dd}&toDate={yyyy-MM-dd}&comparativeFiscalYearId={id}&comparativeFromDate={yyyy-MM-dd}&comparativeToDate={yyyy-MM-dd}&reportMappingVersionId={id}&dimensionKind={kind}&dimensionId={id}&includeNotes={true|false}&purpose={Print|Export}]
GET    /api/v1/financial-statements/packages[?packageCode={code}&fiscalYearId={id}]
GET    /api/v1/financial-statements/packages/{packageId}
POST   /api/v1/financial-statements/packages/publish
```

## Maintenance Mode Metadata

The mutating endpoint `POST /api/v1/financial-statements/packages/publish` attaches `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses package publication fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. All read-only `GET` statement, drill-down, print-model, and published-package endpoints remain available.

## Idempotency & Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`FinancialStatementContracts.cs`) and published via OpenAPI 3.2 under the `"Financial Statements"` tag.
- `POST /api/v1/financial-statements/packages/publish` (`PublishFinancialStatementPackageRequest`) requires a non-empty client-supplied `Guid CommandId` (ADR-013):
  - Replaying the exact same `CommandId` with identical parameters returns the original published snapshot idempotently without creating a duplicate version.
  - Reusing a `CommandId` with different parameters fails closed with `409 FS_COMMAND_ID_REUSE_MISMATCH`.
  - Submitting a concurrent publish while the same `CommandId` is still executing fails closed with `409 FS_COMMAND_IN_PROGRESS`.
- Published statutory packages are full-company balanced statements only; dimensional subsets cannot be published and fail closed with `422 FS_DIMENSIONAL_PUBLISH_REJECTED`.
- When workflow policy `financial-statement-publish` is active, publication requires an approved workflow bound to the package `ContentSha256`; otherwise publication fails closed with `409 FS_WORKFLOW_APPROVAL_REQUIRED`.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, and `correlationId`.

| Condition | Status | `code` |
| --- | --- | --- |
| Missing/non-positive identifier, empty `CommandId`, or invalid `PackageCode` | 400 | `FS_INVALID_COMMAND` |
| Invalid date range, missing required query parameter, invalid `dimensionKind`, or invalid `purpose` | 400 | `FS_INVALID_INPUT` |
| Missing required `Reports.View`, `Reports.Print`, `Reports.Export`, or `FinancialStatements.Publish` permission | 403 | `FS_PERMISSION_DENIED` |
| Fiscal year, report mapping version, mapping line, or published package not found | 404 | `FS_RESOURCE_NOT_FOUND` |
| Required workflow approval (`financial-statement-publish`) missing or unbound | 409 | `FS_WORKFLOW_APPROVAL_REQUIRED` |
| `CommandId` reused with different parameters | 409 | `FS_COMMAND_ID_REUSE_MISMATCH` |
| `CommandId` execution already in progress | 409 | `FS_COMMAND_IN_PROGRESS` |
| Optimistic concurrency conflict while superseding prior published package | 409 | `FS_CONCURRENCY_CONFLICT` |
| Attempt to publish a dimensional subset as a statutory package | 422 | `FS_DIMENSIONAL_PUBLISH_REJECTED` |
| Active posting account with non-zero balance/movement is unmapped | 422 | `FS_UNMAPPED_ACTIVE_ACCOUNT` |
| Account mapped more than once in the same mapping version | 422 | `FS_DUPLICATE_ACCOUNT_MAPPING` |
| Mapping references unknown report line | 422 | `FS_UNKNOWN_MAPPING_LINE` |
| Mapped account class does not match expected line class | 422 | `FS_ACCOUNT_CLASS_MISMATCH` |
| Statement of Financial Position equation out of balance | 422 | `FS_SOFP_OUT_OF_BALANCE` |
| Statement of Changes in Equity fails reconciliation to SOFP equity | 422 | `FS_SOCE_RECONCILIATION_FAILED` |
| Statement of Cash Flows fails reconciliation to cash and bank balances | 422 | `FS_CASH_FLOW_RECONCILIATION_FAILED` |
| Company profile missing or non-JOD/3-decimal policy invalid on print-model | 500 | `COMPANY_PROFILE_MISSING` / `COMPANY_POLICY_INVALID` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
