# Database-level financial immutability guards and CommandExecution retention policy

- **ID:** ADR-032
- **Status:** Accepted

## Context

ADR-007 establishes that posted and reversed financial records are immutable and that corrections occur only by reversal, while ADR-013 and ADR-014 establish financial command idempotency and posted-history retention. Relying solely on application-layer checks leaves a gap against direct SQL updates, maintenance-script mistakes, or future code-path regressions that could mutate or delete posted ledger rows.

## Decision

### SQL Server CHECK constraint and immutability triggers

Migration `20261216125454_AddFinancialImmutabilityGuards` enforces financial immutability directly in SQL Server on the `[acct]` schema:

1. **Posted journal balance invariant (`CK_JournalEntry_PostedBalance`):** non-Draft `JournalEntry` rows (`[Status] <> 0`) must satisfy `[TotalDebit] = [TotalCredit]`, `[TotalDebit] > 0`, `[JournalNo] IS NOT NULL`, and `[PostedAtUtc] IS NOT NULL`.
2. **Strict posted immutability triggers (`AFTER UPDATE, DELETE`):**
   - `[acct].[TR_JournalEntry_ImmutablePosted]` blocks any update or delete of a `JournalEntry` whose status is not Draft (`Status <> 0`).
   - `[acct].[TR_JournalEntryLine_ImmutablePosted]` blocks any update or delete of a `JournalEntryLine` belonging to a non-Draft `JournalEntry`.
   - `[acct].[TR_JournalLineCurrencyFact_AppendOnly]` and `[acct].[TR_JournalLineTaxFact_AppendOnly]` enforce strict append-only semantics (no updates or deletes).
   - `[acct].[TR_VoucherLine_ImmutablePosted]` and `[acct].[TR_SupplierDocumentLine_ImmutablePosted]` block any update or delete of line rows belonging to a posted or reversed parent document.
3. **Governed Posted-to-Reversed header transition triggers:**
   - `[acct].[TR_Voucher_ImmutablePosted]` and `[acct].[TR_SupplierDocument_ImmutablePosted]` block deletion of posted/reversed headers and block all column modifications except the single governed `Posted -> Reversed` status transition while every immutable financial, party, date, amount, and journal-link column remains unchanged.

All triggers fail closed via `THROW 51002..51009`, rolling back the offending transaction.

### `CommandExecution` retention policy

`[acct].[CommandExecution]` records are retained alongside posted accounting history for idempotent replay detection and audit traceability. Routine pruning, purging, or truncation of `CommandExecution` rows is prohibited; any future archival strategy requires an approved governance review that preserves idempotency guarantees and posted-history traceability.

## Consequences

- Posted financial truth is protected at both the application boundary and the SQL Server storage engine boundary.
- Forward and rollback migration scripts remain fully verified in CI without dropping or truncating accounting tables.
- Controlled test harnesses and operational procedures cannot silently mutate posted records; corrections must always use the governed reversal path.
