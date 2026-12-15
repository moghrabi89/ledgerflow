# Jordan Tax and E-Invoicing Compliance Baseline

## Purpose

This baseline defines the engineering boundary for `ERP-003` Jordan Tax and `ERP-004` JoFotara. It does not implement tax rates, invoice issuance or a live government adapter.

## Current authority baseline

The current official source routes are recorded in `authority-registry.md`. On 2026-12-08 the ISTD National E-Invoicing portal exposed the 2023 invoicing regulation, registration/linking route, official guidance index, announcements and instructions. The guide index exposed joining procedures, invoice-organization procedures and a technical integration guide.

Tax/e-invoicing source material must be refreshed again before production activation.

## Tax-engine design

Tax is an effective-dated rules engine, not a UI percentage field. A rule version records stable identity, effective interval, tax treatment/configuration, source provenance/version, activation status and attributable audit evidence.

No Jordan tax rate/treatment is hard-coded by this governance stage. The owning implementation must load and professionally validate the current applicable rules for the target entity/profile.

The shared calculation and rate-resolution contract is defined by ADR-026 (`tax-calculation-and-rate-resolution.md`). It implements the concepts below as configuration-driven rules; it still embeds no Jordan rate, treatment mapping or legal rounding rule. Those remain governed configuration subject to the production activation gate and PR-TAX. The P25 engine enforces that gate in code: tax posting fails closed without a tax regime activation that records the ISTD authority reference and the PR-TAX review reference within a validity window of at most 366 days. A tax period can be filed only when its tax subledger reconciles to the posted tax-control accounts. JoFotara (`ERP-004`) remains out of scope.

Required concepts include, as supported by approved current authority:

- tax code/rate versions and effective dates;
- inclusive/exclusive treatment;
- taxable/exempt/zero/special treatment;
- input/output tax;
- recoverable/non-recoverable purchase tax;
- local/import/export treatment;
- adjustment/credit/debit behavior;
- tax periods and configuration audit.

## Accounting boundary

Tax effects post only through the central financial posting boundary. Tax subledger/report totals must reconcile exactly to posted GL tax-control accounts. Posted historical tax/accounting payload is not rewritten when a later rule version becomes effective.

## E-invoicing boundary

JoFotara is an external regulated adapter behind the integration contract. Local accounting/business state and external submission state remain separate.

The adapter must support as required by the then-current official technical contract:

- per-environment endpoint/configuration separation;
- protected credentials;
- canonical external IDs/correlation;
- durable outbox/inbox or equivalent recovery state;
- idempotent submission/retry;
- bounded retry/backoff and dead-letter state;
- persisted request/response/status evidence with secret redaction;
- readback/reconciliation after ambiguous transport outcomes.

An HTTP 2xx response alone never proves complete local accounting/e-invoice state.

## Production activation gate

Before activating tax or JoFotara behavior:

1. reload ISTD current laws/regulations/instructions/technical guides;
2. compare versions/effective dates against the stored authority record;
3. record deltas;
4. classify configuration/contract/accounting/legal-review impact;
5. update effective-dated rules/contracts;
6. run tax calculation, posting/reconciliation and adapter contract matrices;
7. obtain qualified Jordan tax/accounting review and legal review where the claim requires it;
8. persist source/version/effective-date evidence;
9. deploy and perform readback.

## Required acceptance evidence

- effective-date boundary tests;
- inclusive/exclusive and rounding tests;
- reversal/credit/adjustment tests;
- recoverability/treatment tests;
- period and authorization tests;
- configuration-change audit;
- tax-subledger-to-GL zero-difference reconciliation;
- duplicate/lost-response JoFotara simulation;
- external-state readback and duplicate prevention;
- secret redaction and authorization;
- exact contract/version evidence.

## Claim policy

Until implementation and the relevant professional checkpoints close, LedgerFlow must not claim production Jordan tax/e-invoicing compliance. The V1 owner-attested professional review does not cover future ERP tax/e-invoicing functionality.
