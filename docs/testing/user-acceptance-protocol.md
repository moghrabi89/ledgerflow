# User Acceptance Protocol

This protocol defines task-based release acceptance for LedgerFlow. Automated tests establish technical readiness; they do not replace human observation of usability, readability, clarity or physical output.

## Acceptance rule

Human acceptance remains **Pending** until the required personas perform the tasks below on a representative Windows desktop and record the result. A release candidate cannot claim UAT acceptance from CI alone.

A finding fails UAT when it can cause misposting, hide lifecycle state, block a normal task, make reversal ambiguous, make an official output misleading, or make a required action materially unclear.

## Representative environment

Use synthetic data only. The candidate must be the exact release candidate SHA, with the representative database migrated and restored through the approved recovery path. Record application/API/schema versions, machine/Windows version, display scaling, printer/PDF device used, start/end time and tester identity.

## Accountant tasks

1. Navigate by keyboard through Manual Journal, Receipt and Payment workflows. Verify Ctrl+N and Ctrl+S behavior and Journal F5 reload without accidental posting.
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

UAT status may change from **Pending** to **Accepted** only after all release-blocking tasks pass and no unresolved issue meets the failure rule above. CI evidence is attached to the same release candidate SHA, but human sign-off is a separate release record.
