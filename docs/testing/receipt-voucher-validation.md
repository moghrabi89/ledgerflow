# Receipt Voucher Validation

## Scope

This document records cumulative validation evidence for the complete Receipt Voucher vertical slice through Voucher-linked reversal and the P07 accounting closure gate.

Implemented through this checkpoint:

- create, update and discard Receipt Drafts;
- SQL Server rowversion optimistic concurrency;
- server-computed Voucher amount from allocation lines;
- JOD three-decimal business-precision validation;
- Cash/Bank and Party/control-account validation;
- Receipt posting in one Serializable transaction;
- authoritative server-side `RV-*` allocation;
- exactly one canonical Journal per posted Receipt;
- `JournalNo = VoucherNo` with no separate JV allocation;
- one generated Cash/Bank debit and counterpart credits from VoucherLine;
- VoucherLine-to-JournalEntryLine source linkage;
- Customer AR Party propagation;
- common JournalRules validation of the generated accounting effect;
- durable financial CommandId idempotency and mismatch rejection;
- authenticated command-outcome recovery for ambiguous/lost responses;
- concurrent distinct Receipt numbering;
- pre-commit rollback and post-commit/pre-response recovery using the shared financial fault-injection checkpoints;
- attributable Receipt posting audit evidence;
- authenticated server-side Receipt.Create and Receipt.Post permissions;
- WPF Receipt workspace integrated into the desktop shell and dependency-injection graph;
- active posting Cash/Bank selector;
- Customer/Both primary-Party lookup and active Party lookup for counterpart lines;
- multiple counterpart allocation lines with add/remove workflow;
- explicit Receipt Amount entry with three-decimal JOD validation;
- exact allocation validation before Draft save and posting;
- Draft create/update/discard from the WPF workflow;
- Posted read-only result state showing the authoritative RV number and equal Journal number;
- Receipt API client recovery for ambiguous post responses through durable command lookup and one exact same-command retry;
- WPF preservation of the CommandId when a posting outcome remains unknown;
- local concurrency-conflict preservation with no silent merge;
- Voucher-linked Receipt reversal through the common financial reversal persistence primitive;
- prevention of direct Journal reversal for Voucher-generated Journals, avoiding Voucher/ledger lifecycle split-brain;
- one Serializable reversal transaction containing CommandExecution, RX allocation, exact-opposite Journal, Voucher lifecycle update and attributable audit;
- Voucher lifecycle transition Posted -> Reversed while preserving the original Receipt number, amount and original Journal link;
- exact opposite reversal lines preserving Account/Party identity and intentionally omitting duplicate SourceVoucherLineId linkage;
- durable ReverseReceiptVoucher CommandId idempotency, mismatch rejection and lost-response recovery;
- WPF Posted -> Reversed workflow with required reason/date, RX result display and unknown-outcome protection;
- ledger-derived Customer Statement evidence from Posted Party-linked AR lines;
- AR control-to-Customer Party reconciliation difference = 0 before and after Receipt reversal;
- Posted Trial Balance difference = 0 before and after Receipt reversal.

Intentionally not implemented in P07:

- formal Customer Statement report/query surface, owned by P09;
- formal AR reconciliation reporting surface, owned by P09;
- Receipt print rendering/export, owned by P10.

P07 proves the accounting effects required by its closure gate directly from Posted Journal history without prematurely implementing later reporting/output stages.

Those capabilities remain later Receipt Voucher checkpoints. The posting implementation reuses the common financial primitives introduced by P06: CommandExecution, Serializable transaction discipline, DocumentSequence allocation, JournalRules, durable outcomes, and fault-injection checkpoints. The WPF workflow uses the existing Desktop MVVM/API-client conventions and does not introduce a parallel posting path or direct database access.

## Canonical Receipt accounting effect

For a Receipt amount of 500.000 JOD against Customer A:

- Dr Cash/Bank 500.000;
- Cr Accounts Receivable 500.000 with Party = Customer A.

For multi-line Receipts, Cash/Bank is debited exactly once for the Voucher amount and each VoucherLine becomes one counterpart credit. The generated Journal is Posted atomically with the Voucher, has JournalType Receipt, and uses the same visible number as the Voucher.

## Reliability contract

Receipt posting uses a versioned canonical request hash over:

- command type `PostReceiptVoucher`;
- target type `Voucher`;
- Voucher id;
- expected SQL Server rowversion.

The same CommandId with the same material returns the original durable outcome. Reuse with different material returns `COMMAND_ID_REUSE_MISMATCH`. A committed response-loss scenario is recoverable through both a safe retry and `GET /api/v1/commands/{commandId}` without another Voucher, Journal, audit event, or sequence consumption.

## WPF workflow contract

The Receipt workspace is a desktop client of the existing authenticated HTTP boundary. It does not write accounting persistence directly.

The workflow provides:

- New Receipt Draft;
- Cash/Bank selection from active posting accounts flagged Cash or Bank;
- optional Primary Customer lookup restricted to active Customer/Both Parties;
- active Party lookup for counterpart allocation lines;
- multiple counterpart lines with Account, Party, Description, Amount and Reference;
- explicit Receipt Amount entry and exact equality with total allocations;
- three-decimal JOD validation for Receipt and line amounts;
- Draft create/update/discard through the Receipt API;
- posting only after the current Draft is saved and allocation totals match;
- read-only Posted state with RV number and canonical Journal number;
- recovery of a lost posting response using the original CommandId;
- safe exact same-command retry only when the durable command endpoint reports Not Found;
- visible unknown-outcome state that retains the CommandId and warns against manual reposting;
- concurrency conflicts preserve the local edit state and never silently merge.

The WPF checkpoint intentionally does not add a Voucher GET endpoint merely for UI convenience; it stays inside the current P07 contract and session workflow.

## Receipt reversal contract

A Receipt-generated Journal cannot be reversed through the generic Journal reversal endpoint. The generic common reversal persistence primitive rejects any Journal currently owned by a Voucher and returns a stable lifecycle conflict. The operator must reverse through the Voucher workflow so source lifecycle and ledger effect cannot diverge.

Receipt reversal requires:

- Receipt Voucher type;
- current Voucher state Posted;
- current eight-byte SQL Server rowversion;
- non-empty reason up to 500 characters;
- eligible open reversal posting period;
- intact original Receipt Journal link;
- original Journal type Receipt;
- original JournalNo equal to VoucherNo;
- original Journal totals equal to Voucher amount.

The reversal then:

- allocates one RX-* number through the shared DocumentSequence allocator;
- creates one Posted Reversal Journal whose ReversalOfJournalEntryId points to the original Receipt Journal;
- swaps debit and credit exactly for every original line;
- preserves Account and Party identity;
- leaves original Journal and original JournalEntryLine payload unchanged;
- does not duplicate SourceVoucherLineId onto reversal lines;
- changes only the source Voucher lifecycle from Posted to Reversed, preserving VoucherNo, Amount and original JournalEntryId;
- writes JOURNAL_REVERSED and RECEIPT_REVERSED audit events;
- persists the durable ReverseReceiptVoucher outcome atomically.

## P07 accounting closure evidence

The canonical multi-line Receipt remains:

- Dr Cash/Bank 500.000;
- Cr Accounts Receivable 300.000 / Customer A;
- Cr Other Income 200.000.

Before reversal, the ledger-derived Customer A AR statement movement is -300.000 and the AR control-versus-Party reconciliation difference is 0.000. Trial Balance difference is 0.000.

The linked reversal contributes the exact opposite:

- Cr Cash/Bank 500.000;
- Dr Accounts Receivable 300.000 / Customer A;
- Dr Other Income 200.000.

After reversal, Customer A retains both historical statement movements (-300.000 and +300.000), their net is 0.000, AR reconciliation difference remains 0.000, and Trial Balance difference remains 0.000. Formal report/query surfaces remain P09 scope.

## Persistence impact

The existing `acct.Voucher`, `acct.VoucherLine`, `acct.JournalEntry`, `acct.JournalEntryLine`, `acct.DocumentSequence`, `core.CommandExecution`, and `audit.AuditEvent` schema already supports this checkpoint.

No EF mapping change is introduced and no migration is required.

The existing constraints remain authoritative:

- Voucher type Receipt/Payment;
- Draft/Posted/Reversed lifecycle;
- filtered uniqueness for official Voucher numbers;
- one Voucher-to-Journal link;
- unique VoucherLine source linkage into JournalEntryLine;
- same-company foreign keys;
- SQL Server rowversion;
- unique Company/FiscalYear/DocumentType sequence.

## Verification contract

Environment-compatible automated verification is executed by GitHub Actions on the validation candidate:

- Release build;
- locked restore and NuGet Audit;
- Domain tests;
- Application tests;
- API integration tests;
- SQL Server integration tests;
- Accounting acceptance tests;
- Architecture tests;
- formatting/analyzers;
- runtime API probe;
- OpenAPI 3.2 validation;
- EF pending-model-change check;
- migration script review;
- governance and SDK baseline.

The SQL integration suite verifies the canonical Receipt Journal, Customer AR Party line, Trial Balance difference zero for the posted Receipt effect, one Voucher-to-one Journal linkage, unique/contiguous `RV-*` allocation, durable CommandId recovery, locked-period rejection, full pre-commit rollback, and post-commit response-loss recovery.

Desktop/API-client tests verify Cash/Bank and Customer filtering, exact allocation enforcement, three-decimal amount validation, multi-line Draft transmission, Posted read-only state, canonical RV/Journal result display, concurrency preservation, durable posting/reversal outcome recovery, exact same-command retry, Posted-to-Reversed lifecycle, RX result display, and retained CommandId when posting or reversal outcome remains unknown.

SQL Server tests verify direct linked-Journal reversal is blocked, Voucher-linked reversal uses the shared common engine, original Receipt payload remains immutable, exact-opposite lines are produced, Voucher state becomes Reversed, reversal idempotency/mismatch behavior, locked-period rejection, transaction rollback, post-commit response-loss recovery, Customer AR history, AR reconciliation and Trial Balance integrity.

The chat execution container cannot clone github.com because external DNS/network access is unavailable. Therefore a local pre-commit dotnet build is not falsely claimed. Static architecture/dependency/YAML/secrets review is performed before the single cumulative validation commit, while executable build/test evidence comes from exact-SHA GitHub CI.

## Non-regression

No analyzer, accounting invariant, test, dependency policy, migration policy or security rule is weakened. No package reference, packages.lock.json, migration, or CI workflow/YAML change is required by this checkpoint.
