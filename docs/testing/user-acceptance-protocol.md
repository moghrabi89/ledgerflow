# User Acceptance Protocol

This protocol defines task-based release acceptance for LedgerFlow. Automated tests establish technical readiness; they do not replace human observation of usability, readability, clarity or physical output.

## Acceptance rule

Human acceptance is a release decision separate from CI. The required task set below remains the authoritative UAT checklist, and automated evidence cannot be represented as a substitute for human judgment.

For the current release candidate, the repository owner was explicitly informed that Human UAT sign-off was the remaining release gate and then explicitly instructed final P14 closure and merge. That instruction is recorded as the owner UAT acceptance decision in `user-acceptance-signoff.md`.

This owner acceptance does **not** fabricate task-level manual artifacts that were not supplied. Physical-printer observations, machine-specific Windows Service behavior, office-LAN/TLS deployment and production backup infrastructure remain deployment-specific P15 checks.

A finding fails UAT when it can cause misposting, hide lifecycle state, block a normal task, make reversal ambiguous, make an official output misleading, or make a required action materially unclear.

## Representative environment

Use synthetic data only. The candidate must be the exact release candidate SHA, with the representative database migrated and restored through the approved recovery path. Record application/API/schema versions, machine/Windows version, display scaling, printer/PDF device used, start/end time and tester identity.

## Accountant tasks

1. Navigate by keyboard through Manual Journal, Receipt and Payment workflows. Verify Ctrl+N, Ctrl+S, Ctrl+F, F5 and Esc behavior; confirm Ctrl+P resolves to the Print/Preview intent without accidental posting. Actual preview/export fidelity is verified in task 8.
2. Select Cash/Bank, counterpart Accounts and Customer/Supplier Parties. Payment must label its primary Party as **Supplier**, never Customer.
3. Create and save a multi-line Receipt and Payment using three-decimal JOD values. Verify allocation feedback is understandable before posting.
4. Post Journal/Receipt/Payment and confirm the immutable Posted state and official number are obvious.
5. Trigger a stale RowVersion/concurrency conflict and an ambiguous network outcome. Verify the UI preserves local work and explains recovery without inviting a duplicate command.
6. Reverse a Posted Receipt and Payment. Verify the confirmation explains that the original remains immutable and a separate RX Journal is created.
7. Open Customer/Supplier statements and confirm dates, Party identity, opening/movement/closing values and three-decimal JOD presentation are readable.
8. Preview and export representative Voucher/Journal/Statement/Trial Balance output. Inspect page breaks, orientation, headings, totals, official identity, Arabic and mixed Arabic/English text.

## Administrator tasks

1. Authenticate with an administration-capable role and verify user/role administration is inaccessible without the required permission.
2. Review fiscal periods, including a locked period, and confirm state is clearly represented.
3. Review Audit Viewer paging/filtering and verify failures are surfaced as UI status rather than application crashes.
4. Review Company Settings and System Health; invalid input must be rejected before save and server rejection must remain understandable.
5. Verify backup/restore operational guidance is reachable and consistent with the tested recovery process.

## Reviewer tasks

1. Trace a Posted transaction from source Voucher/Journal to General Journal/General Ledger.
2. Reproduce Trial Balance equality and AR/AP reconciliation from the representative dataset.
3. Trace an original posting and its reversal without loss of the original evidence.
4. Review audit attribution and correlation identifiers.
5. Inspect official print/PDF outputs for identity, totals, status and bilingual readability.

## Observation record

For each task record:

- Pass / Fail / Blocked;
- observed result;
- defect or issue reference, if any;
- screenshot or output reference when useful;
- tester;
- timestamp.

## Sign-off

The current UAT status is **Accepted — owner attested**. The release owner accepted the integrated release for P14 closure after the pending UAT gate and residual deployment boundaries were explicitly disclosed.

The authoritative sign-off record is `docs/testing/user-acceptance-signoff.md`. CI evidence remains attached to the frozen candidate independently; the acceptance record does not assert execution of any manual observation artifact that is not actually stored.
