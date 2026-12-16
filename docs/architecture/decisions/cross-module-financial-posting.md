# ERP modules post financial effects through one governed posting boundary

- **ID:** ADR-020
- **Status:** Accepted

## Context

Purchasing, Sales, Tax, Treasury, Inventory, Fixed Assets, Payroll, FX and Closing introduce business states that can have accounting consequences. Allowing each module to write its own GL records would create competing ledgers and break the V1 reconciliation model.

Posted Journal history is already the financial source of truth, posted payload is immutable in the normal path, correction uses reversal, financial commands are idempotent and controlled actions require attributable audit evidence.

## Decision

No ERP source module writes directly to GL/Journal persistence.

Every financial effect flows through one governed posting path:

1. source business transaction;
2. domain/application validation;
3. approval/workflow gate when applicable;
4. accounting posting definition;
5. Financial Command / posting orchestration;
6. atomic Journal creation;
7. attributable audit evidence;
8. source-to-Journal linkage;
9. reconciliation.

Source business state, external-integration state and accounting state remain distinct. A source transition is not treated as proof that a Journal exists unless the posting boundary records the financial outcome.

Retryable financial commands preserve the established `CommandId + RequestHash + persisted outcome` contract. Corrections to posted financial history use reversal/new-correct-transaction behavior rather than mutation of posted payload.

## Invariants

- ADR-005 Posted JournalEntryLine records remain the financial source of truth.
- ADR-007 posted immutability/reversal remains in force.
- ADR-013 financial-command idempotency remains in force.
- Every financial posting balances.
- Closed periods reject posting.
- Official numbering remains server-side where applicable.
- No Sales, Purchasing, Inventory, Payroll, Asset, Tax, Treasury, FX or Closing module may implement an independent GL.

## Consequences

- Source modules may evolve their own lifecycle without corrupting financial truth.
- External or workflow failures cannot silently alter already-established accounting state.
- Reconciliation can prove source-to-Journal completeness and detect missing/duplicate effects.
- New financial command types must define posting material identity, idempotency and reconciliation evidence before implementation.

## Related requirements

`ERP-001`, `ERP-002`, `ERP-003`, `ERP-006`, `ERP-007`, `ERP-008`, `ERP-009`, `ERP-010`, `ERP-016`, `ERP-017` and downstream reporting requirements.

## Verification

Accounting acceptance, SQL integration and reconciliation tests must prove balanced atomic posting, idempotency, source linkage, reversal behavior, period enforcement and zero unexplained subledger-to-GL differences for each implemented financial module.
