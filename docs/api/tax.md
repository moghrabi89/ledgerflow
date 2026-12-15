# Tax API

## Purpose

The tax surface exposes the governed tax engine (ADR-026) over HTTP: tax document posting and reversal, tax period administration, the tax regime activation gate and the tax subledger. The posted Journal remains the financial source of truth; the API never writes the ledger outside the shared financial posting boundary.

## Authorization

Dedicated permissions are used instead of broad `Journal.Post`, `Settings.Manage` or `Reports.View`:

- `Tax.Documents.Post`
- `Tax.Documents.Reverse`
- `Tax.Periods.Manage`
- `Tax.Activation.Manage`
- `Tax.Reports.View` (periods list, activation read, subledger)

Every route requires an authenticated user; a missing permission returns `403`.

## Routes

```text
POST /api/v1/tax/documents
POST /api/v1/tax/documents/{journalEntryId}/reverse
GET  /api/v1/tax/periods
POST /api/v1/tax/periods
POST /api/v1/tax/periods/{taxPeriodId}/status
GET  /api/v1/tax/activation
PUT  /api/v1/tax/activation
GET  /api/v1/tax/subledger?fromDate=YYYY-MM-DD&toDate=YYYY-MM-DD
GET  /api/v1/tax/reconciliation?fromDate=YYYY-MM-DD&toDate=YYYY-MM-DD
```

### Tax documents

`Direction` (`Output`, `Input`), `AdjustmentKind` (`Original`, `Credit`, `Debit`) and `PricingBasis` (`Exclusive`, `Inclusive`) are accepted only as names, case-insensitively; numeric values are rejected. A new posting returns `201`; a retry with the same `CommandId` and the same material returns the committed outcome with `200`; the same `CommandId` with different material returns `409 COMMAND_ID_REUSE_MISMATCH`.

Reversal requires a reason, posts an `RX` Journal and returns `200`. A second reversal of the same document returns `409 JOURNAL_ALREADY_REVERSED`; a non-tax or chained reversal returns `409 TAX_DOCUMENT_REVERSAL_SOURCE_INVALID`.

### Fail-closed results

| Condition | Status | `code` |
| --- | --- | --- |
| No fresh tax regime activation | 400 | `TAX_ACTIVATION_REQUIRED` |
| No open tax period for the posting date | 400 | `TAX_PERIOD_NOT_OPEN` |
| Tax period closed or filed | 423 | `TAX_PERIOD_NOT_OPEN` |
| Accounting period locked | 423 | `PERIOD_LOCKED` |
| Account, Party or dimension rule violated | 400 | `TAX_DOCUMENT_ACCOUNT_INVALID` / `TAX_DOCUMENT_DIMENSION_REQUIRED` |

Problem responses follow RFC 9457 with `code`, `traceId` and, where applicable, `errors`.

### Tax periods and activation

Tax periods are created `Open`. Status changes use `Open`, `Closed` or `Filed` by name with the Base64 rowversion and a reason; a stale rowversion returns `409 CONCURRENCY_CONFLICT` and a forbidden transition (for example reopening a filed period) returns `409 TAX_PERIOD_TRANSITION_INVALID`. Overlapping periods return `400 TAX_PERIOD_OVERLAP`.

The activation is created with a null rowversion and updated with the current one. It records the tax authority reference, the authority verification date, the PR-TAX professional review reference and a review validity date at most 366 days after verification. `GET` returns `404` until an activation exists.

### Ledger reconciliation and filing

`GET /api/v1/tax/reconciliation` returns, for every configured tax-control account, the expected net debit derived from the tax subledger, the posted ledger net debit, the difference and the overall `isBalanced` flag (`Tax.Reports.View`). Filing a tax period (`Status = Filed`) is refused with `409 TAX_RECONCILIATION_UNBALANCED` while its reconciliation is not exact.

### Tax subledger

Returns signed lines (credit adjustments and reversals carry a negative effect), totals per tax code, output tax, recoverable and non-recoverable input tax and the net tax payable for an inclusive posting-date range of at most 366 days.

## Desktop surface

The Desktop shell adds a **Tax Administration** workspace (`TaxAdministrationView`, `TaxAdministrationViewModel`) localized in en-US and ar-JO. It calls only the routes above through `TaxAdministrationApiClient`:

- **Tax Periods**: create a period, then close, reopen or mark it filed with a mandatory reason. The selected row's rowversion is sent with every change.
- **Tax Activation**: shows whether tax posting is activated, and edits the authority reference, verification date, professional review reference, validity date and reason. The current rowversion is carried automatically.
- **Tax Subledger**: has a **Reconcile with ledger** action that lists every tax account with its expected, ledger and difference amounts and says whether filing is blocked. It also loads a date range (prefilled from the selected tax period) and shows output tax, recoverable and non-recoverable input tax, net tax payable, per-code totals and signed lines, with amounts at three decimals and dates in the active culture. Selecting an original tax-document line reverses the whole document with a reason and a fresh CommandId. Reversal lines cannot be selected for reversal.

The Desktop does not post tax documents: they are posted through the governed API by their owning source module. Server rejections are shown with their HTTP status and problem `code`, and the workspace never exposes internal tax-fact identifiers for typing.

