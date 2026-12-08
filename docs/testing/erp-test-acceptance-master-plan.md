# ERP Test & Acceptance Master Plan

## Purpose

This plan governs test evidence for `ERP-001` through `ERP-023`. A feature is not complete because it compiles, renders or returns HTTP success.

## Evidence pyramid

| Layer | Primary evidence |
|---|---|
| Domain | accounting/business rules, tax, FX, valuation, close, workflow policy |
| Application | commands/queries, permission, approvals, posting definitions, retry/failure |
| Infrastructure | SQL constraints, concurrency, migrations, document metadata, inbox/outbox, reconciliation |
| API | authn/authz, RFC 9457, validation, idempotency, OpenAPI compatibility |
| Accounting acceptance | source -> approval -> posting -> Journal -> audit -> reconciliation -> report |
| Desktop | ViewModel/API client, validation, localization, RTL/keyboard/manual protocol |
| External integration | JoFotara/bank/import adapter contracts, replay/lost-response/contract versions |
| Operations | backup/restore, upgrade/rollback, install, capacity, health/readiness |
| Compliance/privacy | authority version, effective-date, retention/legal-hold, masking, professional checkpoints |

## Universal financial acceptance chain

Every implemented financial module proves:

```text
valid source document
-> valid approval when required
-> open period
-> Party/dimension/tax/currency validity
-> atomic idempotent posting
-> balanced Journal
-> unique official identity/number where required
-> source-to-Journal linkage
-> attributable audit
-> retry produces no duplicate effect
-> reversal/correction valid
-> subsystem equals GL control
-> reports derive expected amount
```

The chain applies to Purchase Invoice, Sales Invoice, tax adjustment, FX realization/revaluation, inventory COGS/adjustment, asset depreciation/disposal, treasury adjustment, payroll posting and closing entries.

## Required risk techniques

Use according to failure impact:

- property-based tests for monetary invariants;
- mutation testing for accounting/tax/FX/valuation rules;
- concurrency stress;
- deterministic fault injection;
- duplicate/lost-response simulation;
- fuzzing for externally reachable input;
- migration-from-prior-release tests;
- performance regression/capacity tests;
- deterministic report snapshots where appropriate.

Critical accounting/regulatory invariants must not depend only on UI/manual inspection.

## Migration/recovery acceptance

Persistence-changing stages require predecessor-schema upgrade, migration/model consistency, pre-upgrade backup, forward verification, affected reconciliation and isolated restore/rollback evidence. Financial history is never “rolled back” destructively after successful business use.

## External integration acceptance

Adapters prove malformed input rejection, duplicate detection, idempotent replay, timeout/lost response, dead-letter behavior, correlation/readback, contract/version compatibility, authorization and secret redaction.

## Privacy acceptance

Personal-data surfaces prove least privilege, masking, subject-request state transitions, retention/legal-hold conflicts, audit, export correctness and backup/restore reconciliation.

## Localization acceptance

User-facing modules prove resource completeness, Arabic Unicode/search semantics, locale format/parse round-trip, RTL critical views, keyboard navigation and bilingual print/export samples without canonical-value drift.

## CI closure

A stage closes only when:

- exact candidate SHA is identified;
- Release restore/build and analyzers pass;
- applicable unit/architecture/integration/accounting/security/privacy/API/Desktop tests pass;
- NuGet/dependency audit passes;
- applicable advanced risk tests pass;
- documentation/ADR/traceability are current;
- migration/recovery evidence exists when applicable;
- reconciliation differences are zero for affected controls;
- no Blocker/Critical or stop-the-line condition remains;
- required GitHub checks are green;
- after integration, exact-main CI/readback is green;
- residual risks/limitations are recorded.

## Environment limitations

Tests that cannot execute in the connected environment are documented, not invented. Owner-local Rider workflow, interactive WPF use, Windows Service installation, Windows Task Scheduler, office LAN/TLS deployment and physical printer behavior remain deployment/local acceptance checks unless a compatible automated environment is later added.

## Professional acceptance checkpoints

Tax/e-invoicing, IFRS-sensitive reporting, payroll/statutory configuration and privacy/legal claims require the checkpoints in `docs/compliance/erp-professional-review-checkpoints.md`. Technical green CI does not substitute for those reviews.
