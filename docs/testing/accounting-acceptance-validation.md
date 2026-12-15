# Accounting Acceptance Validation

LedgerFlow release acceptance uses existing automated tests as the executable source of truth and binds them to the twenty-four release-blocking accounting scenarios through `accounting-acceptance-matrix.json`.

The matrix deliberately does not duplicate lower-level tests. A scenario is accepted only when its mapped test method still exists and the owning test project is executed by the authoritative GitHub CI workflow. `tools/validate_acceptance_matrix.py` enforces those invariants before the Release build.

## Evidence layers

- SQL Server persistence tests prove transaction atomicity, official numbering, idempotency, reversal, fault recovery, backup/restore, Arabic persistence and exact JOD values.
- API/Application tests prove validation, stale-rowversion conflicts, reporting/reconciliation contracts and authorization-safe behavior.
- Domain/Accounting Acceptance tests prove governed FX realization arithmetic for partial and multiple settlements, including carrying-value reconciliation and receivable/payable gain-loss direction.
- SQL persistence tests prove period-end FX revaluation uses one durable RunKey identity, cannot duplicate a financial effect across retries, and reverses through one exact-opposite RX Journal before the exposure can be revalued again.
- Windows output tests prove bilingual rendering, stored financial snapshot usage and printer-failure isolation.
- The CI workflow runs the mapped projects and fails when the acceptance registry drifts from executable tests.

## Release rule

All twenty-four scenarios are release-blocking. Removing, renaming or de-scheduling mapped evidence must fail CI until the acceptance registry is deliberately reconciled with equivalent-or-stronger executable evidence. A green registry is traceability evidence; the underlying mapped tests must also pass on the same candidate commit.

No statutory-compliance claim is implied by this technical acceptance evidence.


## FX administration surface evidence

ACCT-023 makes the new currency/FX administrative boundary release-blocking. The evidence verifies that revaluation post/reversal requests travel through dedicated authorized routes instead of bypassing the governed Batch 4 lifecycle, and that a principal without FX permissions cannot cross the administration boundary.

## FX-to-GL reconciliation evidence

ACCT-024 closes the multi-currency accounting reconciliation gate with SQL Server evidence. The test proves that the persisted source currency fact, prior base carrying amount, active revaluation line and canonical FX Journal produce one exact reconciled GL carrying value. It then reverses the governed FX run and proves the FX control-account and gain-account effects net to zero while the active revaluation effect is released.

ACCT-025 binds the tax engine to the ledger with SQL Server evidence. A posted tax document creates one canonical `TaxDocument` Journal whose line-level tax facts sum exactly to the net movement on the configured GL tax account, and a retry with the same CommandId returns the committed outcome without a second Journal, sequence number or tax fact.

ACCT-026 makes the tax compliance controls release-blocking. Without an activation, with an expired authority verification, without a tax period or inside a closed tax period, tax posting is rejected and no financial effect is written; the tax period close, reopen, file and rejected reopen-after-filing transitions are rowversion-checked and audited.

ACCT-027 proves governed tax-document reversal end to end: one `RX` Journal mirrors the original, every original tax fact is copied once with its reversal link, a CommandId retry returns the committed outcome, a second or chained reversal is rejected, a closed tax period blocks the reversal, and the tax subledger nets the reversed output tax to zero.

ACCT-028 makes the tax administrative boundary release-blocking: every tax route is reachable only with its dedicated permission, and a principal without tax permissions cannot post, reverse, administer periods or activation, or read the tax subledger.

ACCT-029 makes the tax ledger reconciliation release-blocking. After posting, reversing and reposting tax documents, the subledger reconciles exactly to the tax-control accounts. A manual journal on the output tax account produces a reported difference and blocks filing of the closed tax period with `TAX_RECONCILIATION_UNBALANCED`. Once the difference is corrected, filing succeeds.
