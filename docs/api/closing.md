# Period & Year-End Closing API

## Purpose

The Period & Year-End Closing surface governs accounting period soft-close, hard-close, controlled period reopening, cross-module close checklist evaluation, year-end P&L closing to retained earnings, immutable next-year opening balance snapshots, controlled year-end close reversal, and cryptographic SHA-256 audit evidence packs.

All close checklist evaluations, chronological and LIFO transition guards, workflow approval checks, P&L closing journal postings, opening balance snapshot calculations, and reversals execute exclusively on the server through governed Financial Commands.

## Authorization

Dedicated `Closing.*` permissions govern every route. Every route requires an authenticated user scoped to a company; an unauthenticated request returns `401` and a missing permission returns `403`.

| Permission | Routes |
| --- | --- |
| `Closing.View` | `GET /workspace`, `GET /periods/{periodId}/checklist`, `GET /periods/{periodId}/runs`, `GET /runs/{runId}/evidence`, `GET /year-end/runs`, `GET /year-end/runs/{yearEndCloseRunId}/opening-snapshot`, `GET /year-end/runs/{yearEndCloseRunId}/evidence` |
| `Closing.Manage` | `POST /periods/{periodId}/soft-close`, `POST /periods/{periodId}/hard-close` |
| `Closing.Reopen` | `POST /periods/{periodId}/reopen` |
| `Closing.YearEnd` | `POST /year-end/close`, `POST /year-end/runs/{yearEndCloseRunId}/reverse` |

## Routes

```text
GET    /api/v1/closing/workspace?fiscalYearId={id}
GET    /api/v1/closing/periods/{periodId}/checklist
GET    /api/v1/closing/periods/{periodId}/runs
GET    /api/v1/closing/runs/{runId}/evidence
POST   /api/v1/closing/periods/{periodId}/soft-close
POST   /api/v1/closing/periods/{periodId}/hard-close
POST   /api/v1/closing/periods/{periodId}/reopen

GET    /api/v1/closing/year-end/runs[?fiscalYearId={id}]
GET    /api/v1/closing/year-end/runs/{yearEndCloseRunId}/opening-snapshot
GET    /api/v1/closing/year-end/runs/{yearEndCloseRunId}/evidence
POST   /api/v1/closing/year-end/close
POST   /api/v1/closing/year-end/runs/{yearEndCloseRunId}/reverse
```

## Maintenance Mode Metadata

Every mutating Period & Year-End Closing endpoint (`POST`) attaches `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses all mutating closing routes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. Read-only `GET` queries (workspace summary, live checklist, run history, opening balance snapshots, and audit evidence packs) remain available.

## Idempotency & Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`PeriodCloseContracts.cs`) and published via OpenAPI 3.2 under the `"Period Closing"` tag.
- Every mutating command (`SoftClosePeriodRequest`, `HardClosePeriodRequest`, `ReopenPeriodRequest`, `ExecuteYearEndCloseRequest`, `ReverseYearEndCloseRequest`) requires a non-empty client-supplied `Guid CommandId` (ADR-013):
  - Replaying the exact same `CommandId` with identical parameters returns the original persisted run idempotently without duplicate side effects.
  - Reusing a `CommandId` with different parameters fails closed with `409 CLOSE_COMMAND_ID_REUSE_MISMATCH`.
  - Submitting a concurrent request while the same `CommandId` is still executing fails closed with `409 CLOSE_COMMAND_IN_PROGRESS`.
- Period close transitions enforce strict chronological ordering (`Period 1` -> `Period 2` -> ... -> `Period N`), while period reopening enforces strict LIFO ordering (`Period N` -> ... -> `Period 1`).
- Reopening a `Locked` period requires a reason of at least 10 characters and an approved `period-close-reopen` workflow authorization bound to the period's `RowVersion`.
- Year-end closing requires all periods in the fiscal year to be `Locked` and posts an atomic P&L closing journal to the specified active, postable `Equity` retained earnings account alongside an immutable SHA-256 opening balance snapshot for the subsequent fiscal year.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, and `correlationId`.

| Condition | Status | `code` |
| --- | --- | --- |
| Missing or non-positive identifier, empty `CommandId`, or missing reversal reason | 400 | `CLOSE_INVALID_COMMAND` |
| Invalid checklist or domain input parameters | 400 | `CLOSE_INVALID_INPUT` |
| Missing, too short (< 10 chars for Locked), or too long (> 500 chars) reopen reason | 400 | `CLOSE_REOPEN_REASON_REQUIRED` |
| Missing required `Closing.*` permission | 403 | `CLOSE_PERMISSION_DENIED` |
| Fiscal year, accounting period, close run, or year-end run not found | 404 | `CLOSE_RESOURCE_NOT_FOUND` |
| Invalid period state transition (e.g., already Open or already Locked) | 409 | `CLOSE_INVALID_TRANSITION` |
| Soft close requested when disabled by company policy | 409 | `CLOSE_SOFT_CLOSE_DISABLED` |
| Attempting to close a period while an earlier period is not closed | 409 | `CLOSE_CHRONOLOGICAL_ORDER_VIOLATION` |
| Mandatory close checklist blocker failed or trial balance is out of balance | 409 | `CLOSE_CHECKLIST_BLOCKED` |
| Attempting to reopen a period while a later period remains SoftClosed or Locked | 409 | `CLOSE_LIFO_REOPEN_VIOLATION` |
| Fiscal year is already closed | 409 | `CLOSE_FISCAL_YEAR_CLOSED` |
| An active year-end close exists for the fiscal year | 409 | `CLOSE_ACTIVE_YEAR_END_CLOSE` |
| Reopening a Locked period without an approved reopen workflow | 409 | `CLOSE_REOPEN_APPROVAL_REQUIRED` |
| Not all accounting periods in the fiscal year are Locked before year-end close | 409 | `CLOSE_YEAR_END_NOT_ELIGIBLE` |
| Unbalanced closing journal or opening balance snapshot | 409 | `CLOSE_UNBALANCED` |
| `CommandId` reused with different parameters | 409 | `CLOSE_COMMAND_ID_REUSE_MISMATCH` |
| `CommandId` execution already in progress | 409 | `CLOSE_COMMAND_IN_PROGRESS` |
| Optimistic concurrency conflict | 409 | `CLOSE_CONCURRENCY_CONFLICT` |
| Underlying year-end closing journal reversal failed | 409 | `CLOSE_YEAR_END_REVERSAL_FAILED` |
| Retained earnings account is missing, inactive, non-postable, or not `Equity` | 422 | `CLOSE_INVALID_RETAINED_EARNINGS_ACCOUNT` |
| Invalid account class encountered during closing or snapshot generation | 422 | `CLOSE_INVALID_ACCOUNT_CLASS` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
