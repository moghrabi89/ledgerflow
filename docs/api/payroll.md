# Payroll & Employee Accounting API

## Purpose

The Payroll & Employee Accounting surface manages employee payroll master records (with server-side PII masking and SHA-256 hashing of sensitive identifiers), versioned statutory rule sets (Social Security Corporation rates/ceilings and progressive annual income tax brackets), `PR-PAYROLL` regime activation governance (authority verification, professional review, and privacy assessment tracking), server-calculated payroll runs, balanced General Ledger posting and reversal, payroll liability reconciliation against posted GL credits, and bilingual payslip and payroll register print/export models.

All salary rounding (JOD 3 decimals), SSC and progressive income tax calculations, balanced GL composition, PII masking, `PR-PAYROLL` activation gating, workflow approval bindings (`payroll-run-post`), and liability reconciliation execute exclusively on the server.

## Authorization

Every route requires an authenticated user scoped to a company (`401` if unauthenticated, `403` if missing the required permission). Users with unrelated permissions (such as `Journal.View` or `Audit.View`) are denied by default.

| Permission | Routes |
| --- | --- |
| `Payroll.View` | `GET /employees`, `GET /statutory-rules`, `GET /activations`, `GET /runs`, `GET /runs/{runId}`, `GET /runs/{runId}/reconciliation`, `GET /runs/{runId}/payslips/{employeeId}` |
| `Payroll.View` + `Reports.Print` | `GET /runs/{runId}/print-model?purpose=Print`, `GET /runs/{runId}/payslips/{employeeId}/print-model?purpose=Print` (default `purpose`) |
| `Payroll.View` + `Reports.Export` | `GET /runs/{runId}/print-model?purpose=Export`, `GET /runs/{runId}/payslips/{employeeId}/print-model?purpose=Export` |
| `Payroll.Employees.Manage` | `POST /employees`, `PUT /employees/{employeeId}` |
| `Payroll.Rules.Manage` | `POST /statutory-rules`, `POST /statutory-rules/{ruleVersionId}/activate` |
| `Payroll.Activation.Manage` | `POST /activations`, `POST /activations/{activationId}/revoke` |
| `Payroll.Runs.Manage` | `POST /runs` |
| `Payroll.Runs.Post` | `POST /runs/{runId}/post` |
| `Payroll.Runs.Reverse` | `POST /runs/{runId}/reverse` |

## Routes

Published in OpenAPI 3.2 (`/openapi/v1.json`) under the `"Payroll"` tag:

```text
GET    /api/v1/payroll/employees[?status={Active|Suspended|Terminated}]
POST   /api/v1/payroll/employees
PUT    /api/v1/payroll/employees/{employeeId}
GET    /api/v1/payroll/statutory-rules[?ruleCode={code}&status={Draft|Active|Superseded}]
POST   /api/v1/payroll/statutory-rules
POST   /api/v1/payroll/statutory-rules/{ruleVersionId}/activate
GET    /api/v1/payroll/activations
POST   /api/v1/payroll/activations
POST   /api/v1/payroll/activations/{activationId}/revoke
GET    /api/v1/payroll/runs[?fiscalYearId={id}&status={Draft|Calculated|PendingApproval|Approved|Posted|Reversed|Cancelled}]
GET    /api/v1/payroll/runs/{runId}
POST   /api/v1/payroll/runs
POST   /api/v1/payroll/runs/{runId}/post
POST   /api/v1/payroll/runs/{runId}/reverse
GET    /api/v1/payroll/runs/{runId}/reconciliation
GET    /api/v1/payroll/runs/{runId}/payslips/{employeeId}
GET    /api/v1/payroll/runs/{runId}/print-model[?purpose={Print|Export}]
GET    /api/v1/payroll/runs/{runId}/payslips/{employeeId}/print-model[?purpose={Print|Export}]
```

## Maintenance Mode Metadata

All 9 mutating endpoints (`POST /employees`, `PUT /employees/{employeeId}`, `POST /statutory-rules`, `POST /statutory-rules/{ruleVersionId}/activate`, `POST /activations`, `POST /activations/{activationId}/revoke`, `POST /runs`, `POST /runs/{runId}/post`, `POST /runs/{runId}/reverse`) attach `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses these writes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. All 9 read-only `GET` endpoints remain available.

## Idempotency, Concurrency & Privacy Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`PayrollContracts.cs`).
- Payroll run mutations (`POST /runs`, `POST /runs/{runId}/post`, `POST /runs/{runId}/reverse`) require a non-empty client-supplied `Guid CommandId` (ADR-013):
  - Replaying the same `CommandId` with identical parameters returns the original result idempotently.
  - Reusing a `CommandId` with different parameters fails closed with `409 PAYROLL_COMMAND_ID_REUSE_MISMATCH`.
  - Submitting a concurrent mutation while the same `CommandId` is still executing fails closed with `409 PAYROLL_COMMAND_IN_PROGRESS`.
- Optimistic concurrency is enforced via required base64-encoded 8-byte `RowVersionBase64` tokens on employee updates, statutory rule activation, regime activation revocation, run posting, and run reversal; stale tokens fail closed with `409 PAYROLL_CONCURRENCY_CONFLICT`.
- Sensitive employee identifiers (`NationalId`, `Iban`) are masked on the server (`****` + last 4 characters) and never returned in raw form by API responses or print models.
- Executing or posting a payroll run requires an active, non-expired `PR-PAYROLL` regime activation (`409 PAYROLL_ACTIVATION_REQUIRED` / `409 PAYROLL_ACTIVATION_EXPIRED`).
- When workflow policy `payroll-run-post` is active, posting a payroll run requires an approved workflow bound to the run's immutable totals and rowversion; otherwise posting fails closed with `409 PAYROLL_WORKFLOW_APPROVAL_REQUIRED`.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, and `correlationId`.

| Condition | Status | `code` |
| --- | --- | --- |
| Missing/invalid identifier, enum, `CommandId`, `RowVersionBase64`, or output `purpose` | 400 | `PAYROLL_VALIDATION_FAILED` |
| Invalid statutory rule rates, dates, or non-contiguous/non-monotonic tax brackets | 400 | `PAYROLL_STATUTORY_RULE_INVALID` |
| Missing active statutory rule version covering the run pay date | 400 | `PAYROLL_STATUTORY_RULE_REQUIRED` |
| Invalid or missing GL account mapping | 400 | `PAYROLL_INVALID_ACCOUNT` |
| No active eligible employees for the payroll run | 400 | `PAYROLL_NO_ACTIVE_EMPLOYEES` |
| Calculated employee net pay is negative | 400 | `PAYROLL_NEGATIVE_NET_PAY` |
| Missing required `Payroll.*`, `Reports.Print`, or `Reports.Export` permission | 403 | `PAYROLL_FORBIDDEN` |
| Employee, statutory rule, activation, run, or payslip not found | 404 | `PAYROLL_RESOURCE_NOT_FOUND` |
| Active, professionally reviewed `PR-PAYROLL` regime activation missing or expired | 409 | `PAYROLL_ACTIVATION_REQUIRED` / `PAYROLL_ACTIVATION_EXPIRED` |
| Required workflow approval (`payroll-run-post`) missing, pending, stale, or rejected | 409 | `PAYROLL_WORKFLOW_APPROVAL_REQUIRED` / `PAYROLL_WORKFLOW_APPROVAL_PENDING` / `PAYROLL_WORKFLOW_APPROVAL_STALE` / `PAYROLL_WORKFLOW_APPROVAL_REJECTED` |
| Duplicate employee code or national ID, or invalid run/rule/activation state transition | 409 | `PAYROLL_DUPLICATE_EMPLOYEE_CODE` / `PAYROLL_DUPLICATE_NATIONAL_ID` / `PAYROLL_CONFLICT` |
| Target accounting period is locked | 409 | `PAYROLL_PERIOD_LOCKED` |
| Optimistic concurrency conflict (`RowVersionBase64` mismatch) | 409 | `PAYROLL_CONCURRENCY_CONFLICT` |
| `CommandId` reused with different parameters or already executing | 409 | `PAYROLL_COMMAND_ID_REUSE_MISMATCH` / `PAYROLL_COMMAND_IN_PROGRESS` |
| Payroll register or payslip requested for a `Draft` or `Cancelled` run | 409 | `PAYROLL_PRINT_RUN_NOT_PRINTABLE` |
| Company profile missing or non-JOD/3-decimal policy invalid on print-model | 500 | `PAYROLL_PRINT_COMPANY_PROFILE_MISSING` / `PAYROLL_PRINT_COMPANY_POLICY_INVALID` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
