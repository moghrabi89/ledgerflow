# ERP Expansion Governance Closure

## Purpose and status model

This artifact reconciles the governance gate that precedes LedgerFlow ERP business-feature coding.

The repository copy is intentionally SHA-independent: a Git commit cannot truthfully embed its own final SHA and post-merge CI result. Final closure identity therefore consists of:

1. this reconciled closure contract in the candidate;
2. one squash integration of PR #28 to `main`;
3. required CI green on that exact resulting `main` SHA;
4. durable final SHA/run/test/limitation evidence recorded in the Google Drive execution ledger and PR conversation.

Until steps 2–4 occur the parent gate is OPEN/closure-candidate. After they occur it is CLOSED without requiring a second evidence-only main commit.

## Frozen baseline

- Expansion baseline main SHA: `a8466dd0adf081a2a3423c044c4085b30a80a83d`.
- Completed V1 predecessor remains preserved as historical evidence.
- Business-feature coding was prohibited throughout this governance gate.
- All validation work occurred on `validation/erp-expansion-governance`.

## Batch reconciliation

| Batch | Validation SHA | Decision |
|---|---|---|
| Baseline and authority freeze | `ce202b0cfe09ce7acdaf4e635ba0031b96c5e8d4` | PASS |
| Requirements and traceability | `d56e5b265339161038c348aa8e440e14600bfe6e` | PASS |
| Architecture decisions | `96e05aea22139ab277740c3f0e735acbe3ffe090` | PASS |
| ERP core blueprints | `6090142d5fa034373405763225cdf53068398be0` | PASS |
| Compliance and assurance blueprints | `45b7bdc2d285ef9a6a78027627008069eb4c8528` | PASS |
| Reconciliation and final closure | exact candidate and final main SHA recorded by GitHub/Drive evidence | IN FINAL VERIFICATION |

## Requirements reconciliation

- Approved additions: **23**.
- Stable IDs: `ERP-001` through `ERP-023`.
- Missing/orphan additions: **0**.
- Every addition has classification, dependency class, functional owner, primary stage, prerequisites, acceptance statement and source-authority mapping.
- Requirements remain `REGISTERED — NOT IMPLEMENTED`; governance closure does not falsely claim business features exist.

## Architecture reconciliation

Accepted expansion ADRs: ADR-019 through ADR-024. They remain additive to ADR-001 through ADR-018 and preserve the V1 financial source-of-truth, immutability, reversal, idempotency, API-mediated access, authorization, audit and collation controls.

## Required blueprint reconciliation

All seven required expansion-governance documents exist:

1. `docs/architecture/erp-accounting-domain-blueprint.md`;
2. `docs/database/erp-data-model-migration-strategy.md`;
3. `docs/api/erp-api-integration-contracts.md`;
4. `docs/compliance/jordan-tax-einvoicing-baseline.md`;
5. `docs/architecture/ifrs-reporting-close-blueprint.md`;
6. `docs/compliance/privacy-data-governance-baseline.md`;
7. `docs/testing/erp-test-acceptance-master-plan.md`.

Additional controls include the ERP authority registry and ERP professional-review checkpoints.

## Backward-compatibility policy

Persistence evolution uses:

- **BC-A Additive** — preferred; prior data remains readable/compatible.
- **BC-B Coordinated** — ordered application/schema rollout with explicit compatibility window.
- **BC-C Breaking** — explicit ADR, migration/restore evidence, client compatibility gate and approval.

API evolution uses **API-A Additive**, **API-B Versioned** and **API-C Breaking**.

Expand-before-contract is the default. Existing V1 posted history may not be silently recalculated or reinterpreted. A schema rollback is not a mechanism for deleting or rewriting valid financial history.

## Feature-flag policy

A feature flag is permitted only for a controlled staged rollout with a named owner, explicit default state, eligibility scope, observability, tested enable/disable and rollback behavior, compatibility analysis and a removal/retirement trigger.

Flags must never substitute for server-side authorization, accounting balance/immutability/idempotency, migration safety, mandatory audit evidence, legal retention/hold controls, mandatory regulated configuration or professional-review gates.

Incomplete/unapproved regulated features default disabled and cannot be enabled in production without their owning gate.

## Authority review reconciliation

Engineering authority review date: **2026-12-08**.

- Jordan tax/e-invoicing and privacy entries: next review no later than **2027-03-08** or before activation, whichever is earlier.
- IFRS 2026/Jordan IFRS 18 entries: refresh by **2026-12-31** because the registered authority records a 2027-01-01 effective boundary.
- Current authority outranks stale historical material.
- Stale/unavailable mandatory authority blocks affected production activation.

## Professional-review checkpoints

The existing V1 owner-attested review remains scoped to V1. Future ERP activation/claims use PR-TAX, PR-EINV, PR-IFRS, PR-PAYROLL, PR-PRIVACY and PR-MARKET. No checkpoint is falsely marked complete for unimplemented ERP capabilities.

## Non-regression reconciliation

The full PR from the frozen main baseline contains only documentation/governance/planning and governance-validator changes. It contains no application/business-code, database-schema, migration, dependency/package or workflow-YAML change.

The gate preserves posted Journal financial source of truth, balanced atomic posting, posted-history immutability/reversal correction, server-side numbering, CommandId/request-identity retry safety, concurrency tokens, closed-period enforcement, no WPF direct SQL access, server-side authorization, attributable audit, JOD three-decimal baseline and the prohibition on an independent second ledger.

## Environment limitations

The connected environment validates repository governance, locked restore/audit, Release build, analyzers, repository tests, SQL Server 2025 Express persistence/migration behavior, deployment rehearsal and CodeQL.

Not claimed as executed here: owner-local Rider workflow, local Windows SQL service configuration, Windows Task Scheduler/production backup-volume infrastructure, interactive WPF/UI operation, Windows Service installation/service-account behavior, office-LAN/TLS trust deployment and physical printer behavior.

## Final closure protocol

1. run all required checks on the exact validation closure candidate;
2. confirm PR #28 head is unchanged and mergeable;
3. mark PR ready for review;
4. squash-merge PR #28 into `main` as the single governance integration commit;
5. read the exact resulting main SHA;
6. require Build and Test, persistence-sql, deployment-rehearsal, Governance/sdk-baseline and CodeQL to pass on that exact main SHA;
7. record final SHA, runs/jobs, tests, environment limitations and closure decision in the Google Drive execution ledger and PR;
8. only then mark the parent expansion-governance gate CLOSED.

No business-feature implementation is authorized before step 7 completes.
