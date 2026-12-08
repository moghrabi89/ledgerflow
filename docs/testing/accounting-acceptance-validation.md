# Accounting Acceptance Validation

LedgerFlow release acceptance uses existing automated tests as the executable source of truth and binds them to the twenty release-blocking accounting scenarios through `accounting-acceptance-matrix.json`.

The matrix deliberately does not duplicate lower-level tests. A scenario is accepted only when its mapped test method still exists and the owning test project is executed by the authoritative GitHub CI workflow. `tools/validate_acceptance_matrix.py` enforces those invariants before the Release build.

## Evidence layers

- SQL Server persistence tests prove transaction atomicity, official numbering, idempotency, reversal, fault recovery, backup/restore, Arabic persistence and exact JOD values.
- API/Application tests prove validation, stale-rowversion conflicts, reporting/reconciliation contracts and authorization-safe behavior.
- Windows output tests prove bilingual rendering, stored financial snapshot usage and printer-failure isolation.
- The CI workflow runs the mapped projects and fails when the acceptance registry drifts from executable tests.

## Release rule

All twenty scenarios are release-blocking. Removing, renaming or de-scheduling mapped evidence must fail CI until the acceptance registry is deliberately reconciled with equivalent-or-stronger executable evidence. A green registry is traceability evidence; the underlying mapped tests must also pass on the same candidate commit.

No statutory-compliance claim is implied by this technical acceptance evidence.
