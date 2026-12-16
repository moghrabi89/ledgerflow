# Fiscal Years and Accounting Periods

LedgerFlow models fiscal configuration explicitly. A fiscal year may start in any month, but the configured V1 year spans twelve consecutive months. Accounting periods are generated deterministically from the fiscal-year start date.

## API surface

```http
GET  /api/v1/fiscal-years
POST /api/v1/fiscal-years
GET  /api/v1/fiscal-years/{id}/periods
POST /api/v1/fiscal-years/{id}/periods
POST /api/v1/periods/{id}/lock
POST /api/v1/periods/{id}/reopen
```

Posting-date resolution is an internal application boundary rather than a public endpoint. Journal and Voucher posting workflows consume that resolver in later accounting stages.

## Permissions

Structural fiscal configuration uses:

```text
Settings.Manage
```

Period-state operations use independent permissions:

```text
Periods.Lock
Periods.Reopen
```

Read endpoints remain authenticated by the API fallback policy. UI visibility is not an authorization boundary.

## Fiscal-year rules

- Code is unique per Company.
- Start/end range spans twelve consecutive months.
- Overlapping fiscal years are rejected.
- At most one fiscal year may be marked Current per Company.
- Creation is company-scoped and audited.
- Database and application ownership prevent cross-company period links.

## Period generation

`POST /api/v1/fiscal-years/{id}/periods` generates exactly twelve contiguous periods.

Generation is deterministic:

- period numbers are 1 through 12;
- period 1 begins on FiscalYear.StartDate;
- each next period begins the day after the previous period ends;
- period 12 ends on FiscalYear.EndDate;
- no gap or overlap is accepted;
- a second generation attempt for the same fiscal year is rejected.

## Posting-date resolution

The application resolver requires exactly one matching accounting period for the authenticated Company.

Resolution outcomes are controlled:

- no match -> not eligible;
- more than one match -> integrity conflict;
- closed fiscal year -> not eligible;
- locked period -> `PeriodLocked`;
- one Open or SoftClosed period in an Open fiscal year -> eligible.

This creates the server-authoritative boundary that later posting/reversal workflows must call. A locked period therefore cannot be accepted as an eligible posting period.

## Lock / reopen

Both operations require the current SQL Server `rowversion`, represented in API payloads as Base64, and a non-empty reason.

Lock:

```json
{
  "rowVersion": "AAAAAAAACAA=",
  "reason": "December 2026 close completed"
}
```

Reopen uses the same request shape.

A stale token returns:

```text
409 CONCURRENCY_CONFLICT
```

Lifecycle audit events are:

```text
PERIOD_LOCKED
PERIOD_REOPENED
```

The audit event preserves the reason and before/after state. Reopening clears the active lock metadata from the period row; historical lock evidence remains in the append-only audit trail.

## WPF

The Desktop Fiscal Periods workspace provides:

- fiscal-year list;
- fiscal-year creation;
- Current flag;
- accounting-period generation;
- period list and state;
- lock/reopen with mandatory reason;
- server-error status handling;
- typed fiscal-period API client.

The current Desktop shell still relies on the later session/sign-in workflow to supply bearer credentials to protected typed API clients. The server remains authoritative and rejects unauthorized calls.


## Administration validation

The operational administration gate additionally verifies the protected mutation matrix:

- anonymous lock/reopen request -> 401;
- authenticated principal without the relevant period permission -> 403;
- cross-company period identifier -> 404/not disclosed;
- authorized Company-scoped mutation -> success.

These checks complement the existing rowversion, reason, audit and posting-eligibility tests.
