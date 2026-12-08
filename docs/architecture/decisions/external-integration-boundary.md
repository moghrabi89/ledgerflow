# External integrations are adapters with explicit state and failure isolation

- **ID:** ADR-022
- **Status:** Accepted

## Context

LedgerFlow will integrate with JoFotara, bank/import channels and future external systems. Remote availability, retries, duplicate messages and contract changes must not control or corrupt local accounting truth.

The expansion plan requires a reusable adapter framework with canonical external references, durable messaging where required, idempotency, retry control, dead-letter state, correlation, audit and credential isolation.

## Decision

External systems are accessed through explicit integration contracts and adapter implementations. Local business/accounting state and external-submission/import state are stored and reasoned about separately.

Integration contracts use, where applicable:

- canonical external reference identifiers;
- inbox/outbox durability for commands/events that must survive process or transport failure;
- duplicate detection and idempotency;
- bounded retry/backoff;
- poison/dead-letter state;
- correlation identifiers;
- integration audit evidence;
- contract/version metadata;
- credential-provider abstraction;
- per-environment endpoint/configuration separation.

Remote success alone is not accounting completion. In particular, an external HTTP success response cannot by itself prove JoFotara/accounting completion without the required persisted local/external state reconciliation.

Secrets never belong in source code, logs, exported diagnostics or ordinary business fields.

## Invariants

- ADR-003 API-mediated application access remains in force.
- ADR-013 financial-command idempotency remains in force for financial effects.
- External failure cannot corrupt or roll back an already-valid local accounting state except through an explicit governed compensating/reversal action.
- External state cannot become a competing ledger.
- Replays/retries cannot create duplicate local financial effects.

## Consequences

- JoFotara and future connectors can evolve independently behind stable contracts.
- Integration outages become explicit recoverable states rather than ambiguous accounting outcomes.
- Import/replay tooling must preserve provenance, identity and duplicate controls.
- External contract changes are versioned and tested before activation.

## Related requirements

`ERP-004`, `ERP-007`, `ERP-022`, `ERP-021`, `ERP-017` and any future external-channel requirement.

## Verification

Adapter contract tests cover timeout/lost-response, retry/idempotency, malformed input, duplicate import/replay, dead-letter behavior, contract-version handling, secret redaction and reconciliation proving that external failures do not create duplicate or missing local financial effects.
