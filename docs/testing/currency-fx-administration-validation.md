# Currency and FX Administration Validation

## Scope

This evidence validates P24 Batch 5: API, Desktop and administration surfaces over the already-governed currency and revaluation core.

## Automated evidence

Application tests verify:

- dedicated currency permissions;
- code normalization and governed precision;
- append-only rate validation;
- independent FX post/reverse permissions;
- revaluation paging validation.

API integration verifies:

- currency, rate and revaluation routes;
- OpenAPI publication;
- a limited principal is denied the FX administration surface;
- revaluation post and reversal use the governed service routes.

SQL Server integration verifies:

- company-scoped currency visibility;
- currency creation/state audit;
- SQL rowversion stale-write rejection;
- company base currency deactivation rejection;
- exchange-rate natural-provenance idempotency;
- conflicting rate material fails closed;
- only one append-only rate row is created;
- durable revaluation run readback and cross-company isolation.

Desktop ViewModel tests verify:

- currency/rate/revaluation loading;
- client-side scale validation and code normalization;
- locale-aware rate parsing;
- safe reversal preconditions;
- server rejection is surfaced as UI status.

Frontend quality policy includes `FxAdministrationViewModel` and bilingual shell navigation, so en-US/ar-JO resource parity is release-gated.

## Safety boundary

The Desktop does not accept internal currency-fact IDs for manual revaluation posting. Future owning AR/AP/Treasury modules must derive open exposures from their own authoritative source state and invoke the same governed server lifecycle.

No external FX provider, credential, AP/AR subledger or competing financial ledger is introduced by this batch.
