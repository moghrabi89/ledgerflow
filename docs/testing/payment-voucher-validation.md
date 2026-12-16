# Payment Voucher Validation

## Scope

This validation note covers the Payment Voucher vertical implementation developed on the temporary validation branch before promotion to `main`.

The project database is a development/test database produced by the preceding implementation stages. It is treated as rebuildable from migrations and seed/test setup rather than as production data that must be preserved at all costs. Destructive schema work is still avoided unless it is technically justified and represented correctly in migrations.

The implementation reuses the existing Voucher, Journal, financial-command, sequence-allocation, audit, rowversion, reversal, and SQL transaction infrastructure. It does not introduce a second accounting engine.

## Accounting transformation

A posted Payment Voucher generates exactly one posted Journal Entry:

```text
Dr counterpart allocation line(s)
    Cr Cash/Bank
```

The Payment Voucher is the visible source document. Its official number uses the `PV-YYYY-NNNNNN` sequence and the generated Journal reuses the same value as `JournalNo`.

## Draft and posting coverage

Automated coverage verifies:

- Payment Draft creation, replacement, discard, and rowversion concurrency;
- `Payment.Create` and `Payment.Post` server-side authorization;
- shared Voucher route dispatch by persisted Voucher type without weakening type-specific application permissions;
- canonical `PV-*` allocation with `JournalNo == VoucherNo`;
- supplier settlement through Accounts Payable with an active Supplier/Both Party;
- direct-expense payment without an unnecessary Party;
- exactly one Cash/Bank credit line per posted Payment Voucher;
- source-voucher-line linkage on counterpart Journal lines;
- CommandId retry returning the durable original outcome without a second Journal or sequence allocation;
- CommandId reuse with different material returning a conflict;
- append-only `PAYMENT_POSTED` audit evidence;
- ledger-derived Supplier Statement evidence from Posted Party-linked AP lines;
- AP control-to-Supplier subledger reconciliation difference = 0 after posting;
- zero posted Trial Balance difference for the covered Payment scenarios.

## Payment reversal

Payment reversal uses the same common financial reversal engine as Receipt reversal. The source Payment Journal remains immutable and a separate `RX-*` Reversal Journal is created by swapping the original debits and credits.

Automated coverage verifies:

- only Posted Payment Vouchers are reversible;
- Payment reversal uses `ReversePaymentVoucher` command identity and Payment-specific request hashing;
- the reversal source must be the canonical Payment Journal;
- the Payment Voucher lifecycle changes from Posted to Reversed using rowversion concurrency;
- same CommandId retry returns the durable original reversal;
- changed reversal material with the same CommandId is rejected;
- `PAYMENT_REVERSED` and `JOURNAL_REVERSED` audit events are attributable;
- supplier/AP and Cash/Bank effects are neutralized by the reversal;
- Supplier Statement carries the original Payment and exact opposite Reversal effect, yielding zero net balance in the covered scenario;
- AP control-to-Supplier subledger reconciliation difference remains zero after reversal;
- Trial Balance remains balanced.

## Reporting and reconciliation closure boundary

P08 does not create the formal Supplier Statement or AP reconciliation report surfaces because those report/query surfaces are owned by P09. The P08 closure gate is verified directly from the authoritative Posted Journal lines, consistent with the Journal-as-source-of-truth architecture:

- Supplier Statement evidence filters Posted Journal lines by Supplier Party and proves the `PV-*` AP debit appears with the correct Party and amount;
- AP reconciliation compares the posted AP control-account balance with the aggregate Party-linked AP subledger balance and requires a difference of exactly zero;
- Payment reversal proves the Supplier statement receives the exact opposite Party-linked AP effect and that AP reconciliation remains zero;
- Trial Balance difference remains exactly zero.

This is accounting-effect evidence, not a placeholder for the later reporting UI/API surface.

## Desktop workflow

The WPF Payment workspace follows the same reliability boundary as the Receipt workspace while applying Payment semantics:

- active posting Cash/Bank selection;
- Supplier/Both primary-Party lookup;
- active Party lookup for allocation lines;
- multiple counterpart allocations;
- JOD three-decimal validation and exact allocation-total validation;
- direct-expense Drafts without a Party when the selected account does not require one;
- Draft save/discard, posting, and reversal;
- immutable posted/reversed presentation;
- ambiguous network-result recovery using durable financial CommandId lookup and safe same-command retry.

## Non-regression boundary

Receipt Voucher semantics remain unchanged:

- Receipt posting debits Cash/Bank and credits counterpart allocations;
- Receipt numbering remains `RV-*`;
- Receipt posting and reversal retain their own command identities and request hashes;
- Receipt and Payment share infrastructure but retain type-specific permissions and accounting transformations.

## Schema and migration boundary

No new schema migration is required for the current Payment implementation. The existing schema already supports Voucher types `R` and `P`, Payment Journal type, Payment document numbering, common reversal journals, rowversion, audit events, and durable financial commands.

Migration/model consistency and idempotent migration SQL validation remain required CI gates even though the database is rebuildable during development.
