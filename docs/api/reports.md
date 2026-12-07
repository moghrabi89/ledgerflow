# Reports API

LedgerFlow financial reports are server-authoritative projections of Journal history. Draft Journal entries never participate in official report results. Reversed originals remain visible, and their posted reversal entries remain visible as separate accounting history.

## Authorization

All report endpoints require the `Reports.View` permission in addition to authenticated access.

## Implemented reporting foundation

### General Journal

`GET /api/v1/reports/general-journal?fromDate=2026-12-01&toDate=2026-12-31`

The response is ordered by Posting Date, Journal Entry ID, then line number. It exposes source type, official Journal number, account/Party identity, reference, description, Debit/Credit values, and reversal-state indicators. The server verifies that the requested projection remains balanced.

### General Ledger

`GET /api/v1/reports/general-ledger?accountId=51&fromDate=2026-12-01&toDate=2026-12-31`

The response contains the Account identity and normal-balance convention, opening balance, period Debit/Credit movement, ordered ledger lines with running balances, and closing balance. Balances are represented as an amount plus a `Debit`, `Credit`, or `Zero` side rather than as ambiguous signed money.

### Trial Balance

`GET /api/v1/reports/trial-balance?fromDate=2026-01-01&toDate=2026-12-31`

The response exposes Account identity plus Opening Debit/Credit, Period Debit/Credit, and Closing Debit/Credit columns. Opening and closing values are netted to one side per Account while period movement preserves both sides. Official output is returned only when opening, period, and closing global Debit/Credit totals reconcile exactly; otherwise the server raises `TRIAL_BALANCE_OUT_OF_BALANCE`.

### Account Statement

`GET /api/v1/reports/account-statement?accountId=51&fromDate=2026-12-01&toDate=2026-12-31`

The Account Statement uses the same authoritative Account activity calculation as General Ledger, including identical opening balance, ordered movements, running balances, and closing balance. This prevents a second report-specific balance engine from drifting away from the GL.

### Customer Statement

`GET /api/v1/reports/customer-statement?partyId=320&fromDate=2026-12-01&toDate=2026-12-31`

Customer Statements are Party-linked subledger views over Accounts Receivable control-account Journal lines only. A Customer or Both Party is required. Opening, period, running, and closing balances are derived only from Posted/Reversed AR-control lines carrying that Party identity.

### Supplier Statement

`GET /api/v1/reports/supplier-statement?partyId=411&fromDate=2026-12-01&toDate=2026-12-31`

Supplier Statements use the same Party-dimension model over Accounts Payable control-account Journal lines. A Supplier or Both Party is required. V1 statements are GL subledger statements and are not invoice-aging reports.

### AR/AP reconciliation

`GET /api/v1/reports/reconciliation/ar`

`GET /api/v1/reports/reconciliation/ap`

Reconciliation is cumulative over all Posted/Reversed history. For each configured control account, LedgerFlow compares the complete GL net balance against the sum of eligible Party-linked subledger movement on that same control account. Missing Party attribution, an incompatible Party role, or any non-zero balance difference fails closed as an integrity fault. Successful reports therefore carry a difference of exactly `0.000`.

## Source-of-truth and integrity rules

- Only Journal entries in `Posted` or `Reversed` lifecycle state are read.
- A Reversed original remains in the report, while the separate reversal Journal carries the opposite effect.
- Company scoping is applied in the persistence query.
- JOD values are preserved exactly at the three-decimal business precision.
- Arabic and English Account/Party text is projected without normalization loss.
- Missing official numbers, invalid Journal states, invalid monetary sides, or an unbalanced General Journal projection are treated as reporting integrity faults.
- Customer/Supplier statements include only their matching AR/AP control-account Party dimension.
- AR/AP reconciliation includes configured control accounts even when their current movement is zero.
- Reconciliation does not hide orphaned or wrong-role control postings; they fail the report as an integrity fault.

## Deliberately not implemented in this slice

Report UI, printing/export, and performance-baseline evidence remain separate work. Printing/preview/export belongs to P10; the remaining P09 scope is the representative report-performance baseline and final integrated closure.
