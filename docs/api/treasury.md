# Cash, Banking & Treasury API

## Purpose

The Treasury surface exposes bank account, cashbox, and petty cash fund administration; idempotent CSV bank statement import; GL-anchored bank reconciliation and finalization; post-dated cheque (PDC) lifecycle management; inter-account transfers; bank charge, interest, and petty cash adjustments; atomic reversals; and real-time cash position with short-horizon liquidity forecasting.

All double-entry journal postings (`TRF`, `BCH`, `PCR`, `CHQ`), currency precision checks, FX conversions, approval gating, and reconciliation proofs execute exclusively on the server through governed Financial Commands.

## Authorization

Dedicated `Treasury.*` permissions govern every route. Every route requires an authenticated user scoped to a company; an unauthenticated request returns `401` and a missing permission returns `403`.

| Permission | Routes |
| --- | --- |
| `Treasury.View` | `GET /accounts`, `GET /accounts/{id}`, `GET /statements`, `GET /statements/{id}`, `GET /reconciliations`, `GET /reconciliations/{id}`, `GET /reconciliations/{id}/suggestions`, `GET /cheques`, `GET /cheques/{id}`, `GET /transfers`, `GET /transfers/{id}`, `GET /adjustments`, `GET /adjustments/{id}`, `GET /cash-position` |
| `Treasury.Accounts.Manage` | `POST /accounts` |
| `Treasury.Statements.Import` | `POST /statements/import` |
| `Treasury.Reconciliation.Manage` | `POST /reconciliations`, `POST /reconciliations/{id}/matches`, `DELETE /reconciliations/{id}/matches/{matchId}` |
| `Treasury.Reconciliation.Finalize` | `POST /reconciliations/{id}/finalize` |
| `Treasury.Cheques.Manage` | `POST /cheques`, `POST /cheques/{id}/transition` (non-clearing transitions) |
| `Treasury.Cheques.Clear` | `POST /cheques/{id}/transition` (clearing / bounce financial transitions) |
| `Treasury.Transfers.Post` | `POST /transfers` |
| `Treasury.Adjustments.Post` | `POST /adjustments` |
| `Treasury.Reverse` | `POST /transfers/{id}/reverse`, `POST /adjustments/{id}/reverse` |

## Routes

```text
GET    /api/v1/treasury/accounts
GET    /api/v1/treasury/accounts/{id}
POST   /api/v1/treasury/accounts

GET    /api/v1/treasury/statements[?treasuryAccountId=N]
GET    /api/v1/treasury/statements/{id}
POST   /api/v1/treasury/statements/import

GET    /api/v1/treasury/reconciliations[?treasuryAccountId=N]
GET    /api/v1/treasury/reconciliations/{id}
POST   /api/v1/treasury/reconciliations
GET    /api/v1/treasury/reconciliations/{id}/suggestions
POST   /api/v1/treasury/reconciliations/{id}/matches
DELETE /api/v1/treasury/reconciliations/{id}/matches/{matchId}
POST   /api/v1/treasury/reconciliations/{id}/finalize

GET    /api/v1/treasury/cheques[?treasuryAccountId=N][&status=...]
GET    /api/v1/treasury/cheques/{id}
POST   /api/v1/treasury/cheques
POST   /api/v1/treasury/cheques/{id}/transition

GET    /api/v1/treasury/transfers
GET    /api/v1/treasury/transfers/{id}
POST   /api/v1/treasury/transfers
POST   /api/v1/treasury/transfers/{id}/reverse

GET    /api/v1/treasury/adjustments
GET    /api/v1/treasury/adjustments/{id}
POST   /api/v1/treasury/adjustments
POST   /api/v1/treasury/adjustments/{id}/reverse

GET    /api/v1/treasury/cash-position[?asOfDate=YYYY-MM-DD]
```

## Maintenance Mode Metadata

Every mutating Treasury endpoint (`POST`, `DELETE`) attaches `FinancialWriteMetadata.Instance` in ASP.NET Core endpoint metadata. While `Operations:MaintenanceMode` is enabled, `MaintenanceModeMiddleware` refuses all mutating Treasury routes fail-closed with HTTP `503 Service Unavailable` and RFC 9457 error code `MAINTENANCE_MODE_ACTIVE`. Read-only `GET` queries (accounts, statements, reconciliations, cheques, transfers, adjustments, and cash position/forecast) remain available.

## Conventions

- All request and response contracts are immutable sealed records defined in `LedgerFlow.Contracts` (`TreasuryContracts.cs`) and published via OpenAPI 3.2.
- `RowVersion` is a Base64-encoded 8-byte SQL Server concurrency token returned on accounts, reconciliations, cheques, transfers, and adjustments, and required on concurrency-sensitive transitions and reversals.
- Financial posting and reversal commands (`TransitionChequeRequest`, `PostTreasuryTransferRequest`, `PostTreasuryAdjustmentRequest`, `ReverseTreasuryDocumentRequest`) accept a client-supplied `Guid CommandId` for idempotent Financial Command execution (ADR-013).
- Monetary amounts follow currency-specific decimal precision (`JOD` = 3 decimal places, `MidpointRounding.ToEven`).
- `TreasuryCashPositionResponse.ForecastBuckets` is an operational short-horizon liquidity projection (e.g., 7, 14, 30, 60, and 90 days) and is never treated as a statutory ledger balance.

## Reconciliation-to-GL Invariants

1. **1:1 GL Account Ownership:** Every `TreasuryAccount` (`BankAccount`, `Cashbox`, `PettyCashFund`) binds exclusively to one active, posting, non-control GL account via `UNIQUE (CompanyId, GlAccountId)`. A GL account cannot be mapped to multiple treasury accounts.
2. **Sidecar Persistence & Immutability:** Reconciliation headers (`BankReconciliation`) and match links (`BankReconciliationMatch`) are stored in dedicated sidecar tables referencing posted `acct.JournalEntryLine` rows. Posted `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.Voucher`, and `acct.VoucherLine` tables are **never** mutated to record reconciliation state, preserving SQL Server immutability triggers (`51002`–`51007`).
3. **Finalization Lock (SQL Trigger `51013`):** Finalizing a reconciliation verifies zero difference across the exact proof equation:
   $$\text{Statement Closing Balance} + \text{Outstanding Deposits} - \text{Unpresented Cheques} = \text{Adjusted GL Book Balance}$$
   Once finalized, SQL Server trigger `51013` blocks any `UPDATE` or `DELETE` on the finalized `BankReconciliation` and its `BankReconciliationMatch` rows.
4. **No Double-Matching & Exact Sum:** Every `BankStatementLine` and every posted `acct.JournalEntryLine` may be matched at most once across active or finalized reconciliations. Manual and suggested `1:1` and `N:1` matches require the sum of matched GL line signed amounts to equal the statement line signed amount with zero variance.
5. **Dual Reversal Guards:**
   - Reversing any posted `JournalEntry` or `Voucher` that has lines linked to an active or finalized `BankReconciliationMatch` fails closed with `409 JOURNAL_BANK_RECONCILED`.
   - Direct generic journal reversal of a treasury-owned journal (`TRF`, `BCH`, `PCR`, `CHQ`) is blocked fail-closed (`409 TREASURY_DIRECT_JOURNAL_REVERSAL_BLOCKED`); reversals must execute through the owning treasury reversal endpoint so subledger status and GL reverse atomically.
6. **Reproducible Cash Position:** `GET /api/v1/treasury/cash-position` aggregates posted `acct.JournalEntryLine` balances per mapped treasury account, reproducing the exact Cash and Bank section of the Trial Balance.

## Fail-Closed Results (RFC 9457)

Error responses follow RFC 9457 Problem Details with `code`, `traceId`, `correlationId`, and `errors` where applicable.

| Condition | Status | `code` |
| --- | --- | --- |
| Validation failure or malformed request payload | 400 | `VALIDATION_FAILED` |
| Invalid treasury account setup, GL flag mismatch, or negative limit | 400 | `TREASURY_INVALID_ACCOUNT` |
| Malformed statement CSV, arithmetic mismatch, or invalid column mapping | 400 | `TREASURY_INVALID_STATEMENT` |
| Invalid manual match input or invalid reconciliation proof input | 400 | `TREASURY_INVALID_MATCH_INPUT`, `TREASURY_INVALID_RECONCILIATION_PROOF` |
| Invalid cheque registration fields or date order | 400 | `TREASURY_INVALID_CHEQUE` |
| Invalid transfer request (same source/destination, non-positive amount, missing FX rate) | 400 | `TREASURY_INVALID_TRANSFER` |
| Treasury account, statement, reconciliation, cheque, transfer, or adjustment not found | 404 | `RESOURCE_NOT_FOUND` |
| Duplicate `(CompanyId, GlAccountId)` or duplicate treasury account code | 409 | `TREASURY_DUPLICATE_GL_MAPPING` |
| Duplicate bank statement fingerprint (`FingerprintSha256`) | 409 | `TREASURY_DUPLICATE_STATEMENT` |
| Statement line or GL journal line already matched | 409 | `TREASURY_DUPLICATE_MATCH` |
| Manual match book-line sum does not equal statement-line signed amount | 409 | `TREASURY_MATCH_AMOUNT_MISMATCH` |
| Reconciliation finalization attempted with non-zero difference | 409 | `TREASURY_RECONCILIATION_UNBALANCED` |
| Mutation attempted on a finalized reconciliation | 409 | `TREASURY_RECONCILIATION_IMMUTABLE` |
| Invalid cheque state transition or transition on terminal cheque (`Cleared`, `Bounced`, `Cancelled`, `Replaced`) | 409 | `TREASURY_CHEQUE_INVALID_TRANSITION`, `TREASURY_CHEQUE_TERMINAL_IMMUTABLE` |
| Post-dated cheque clearing attempted before `MaturityDate` | 409 | `TREASURY_PDC_EARLY_CLEARING_BLOCKED` |
| Invalid transfer status transition | 409 | `TREASURY_TRANSFER_INVALID_TRANSITION` |
| Reversal attempted on a bank-reconciled journal or voucher | 409 | `JOURNAL_BANK_RECONCILED` |
| Direct generic journal reversal attempted on a treasury-owned journal (`TRF`, `BCH`, `PCR`, `CHQ`) | 409 | `TREASURY_DIRECT_JOURNAL_REVERSAL_BLOCKED` |
| Stale `RowVersion` concurrency token | 409 | `CONCURRENCY_CONFLICT` |
| Mutating request received while Maintenance Mode is active | 503 | `MAINTENANCE_MODE_ACTIVE` |
