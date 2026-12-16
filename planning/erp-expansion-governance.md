# ERP Expansion Governance

## Purpose

This planning authority controls LedgerFlow's additive ERP expansion before business-feature coding begins. It translates the controlled expansion roadmap into an executable, resumable and auditable governance boundary while preserving the completed V1 accounting core.

## Frozen baseline

- Repository: `moghrabi89/ledgerflow`
- Branch: `main`
- Frozen expansion baseline SHA: `a8466dd0adf081a2a3423c044c4085b30a80a83d`
- Closed V1 predecessor SHA: `9569bbea9aacd46e4cd1ee92a39c28504dca818a`
- Expansion roadmap authority: Google Drive Document 18, `LEDGERFLOW_MARKET_READY_ERP_EXPANSION_MASTER_PLAN`
- Current product baseline: LedgerFlow V1 Accounting Core

The frozen SHA is a reference point, not a moving target. Expansion work is additive to this baseline.

## Green CI evidence at the frozen SHA

The frozen baseline has current successful GitHub Actions evidence on the exact SHA:

| Workflow | Run ID | Required job | Job ID | Result |
|---|---:|---|---:|---|
| Build and Test | 48026096224 | build-test | 147339007805 | PASS |
| Build and Test | 48026096224 | persistence-sql | 147339008177 | PASS |
| Build and Test | 48026096224 | deployment-rehearsal | 147340467922 | PASS |
| Governance | 48026096229 | governance-integrity | 147339007714 | PASS |
| Governance | 48026096229 | sdk-baseline | 147339008093 | PASS |

This evidence freezes the known-green starting state. Later expansion closure must use fresh exact-candidate-SHA evidence rather than reusing this snapshot.

## Authority hierarchy

When authorities conflict, apply this order:

1. non-negotiable accounting invariants and verified current legal/regulatory constraints;
2. accepted Architecture Decision Records;
3. controlled LedgerFlow Documents 01–17;
4. controlled ERP Expansion Master Plan, Document 18, for additive expansion scope and dependencies;
5. approved implementation specifications, traceability records and tests;
6. implementation detail.

Adaptive methods are an execution overlay, not product authority. KX, Job Intelligence V3 and ACRIP methods may select deeper verification, coverage-gap analysis, Shock & Enrichment, contradiction review, evidence graphs and closure checks, but may not weaken higher-authority controls.

## Preserved V1 invariants

The expansion may not introduce a second ledger or weaken these controls without an approved Class C decision and the required professional review:

- Posted/Reversed journal history remains the financial source of truth.
- Every financial posting remains double-entry and balanced.
- Posted financial payload remains immutable in the normal path.
- Correction uses reversal and a new correct transaction where applicable.
- Official numbering remains server-side.
- Financial retries remain protected by CommandId plus request identity and persisted outcome.
- Draft concurrency remains governed by rowversion or an approved equivalent.
- Closed periods reject posting.
- Desktop clients do not connect directly to SQL Server.
- Authorization remains server-side.
- Controlled financial actions remain attributable and auditable.
- JOD business precision remains three decimals until an approved currency policy governs another currency.

## Historical preservation boundary

The archived initial V1 delivery through P00–P15 is immutable historical evidence. Expansion work must not rewrite the archived execution plan, closure records or historical claims merely to simplify new implementation.

A corrective historical change requires explicit change-control evidence and must remain distinguishable from new expansion work.

## Execution and commit strategy

Business-feature coding is prohibited until the expansion-governance gate closes.

Development and validation occur on `validation/erp-expansion-governance`. Intermediate batch commits may exist only on this validation branch so work can be resumed and independently verified.

The final expansion-governance stage is integrated into `main` as one squash commit after the final candidate SHA passes every required closure gate. GitHub CI is a final verification gate, not the primary debugging mechanism.

## Controlled work batches

| Batch | Scope | Closure condition |
|---|---|---|
| Baseline and authority freeze | frozen SHA/CI, source hierarchy, preservation boundary, validation strategy | governance artifacts reconciled and CI green |
| Requirements and traceability | all 23 additions receive stable IDs, owners, dependencies, acceptance statements and source authorities | complete bidirectional registry with no orphan addition |
| Architecture decisions | module boundaries, governed posting, tax-rule versioning, integrations, document storage and localization | required ADRs accepted or explicitly test-gated |
| ERP core blueprints | accounting domain, data/migration and API/integration contracts | blueprints reconcile with V1 invariants and dependency map |
| Compliance and assurance blueprints | Jordan tax/e-invoicing, IFRS close/reporting, privacy/data governance, ERP test/acceptance, professional checkpoints | authoritative source registry and technical/non-claim boundaries complete |
| Reconciliation and closure | backward compatibility, feature-flag policy, authority review dates, non-regression and exact-SHA evidence | all expansion-governance requirements PASS and final main integration complete |

A batch may be PASS, BLOCKED or FAILED. Closure evidence records owner, date, evidence reference, remediation where needed and readback. A passed batch does not imply the parent expansion-governance stage is closed.

## Database and migration boundary

The current database is a development database produced by prior stages. Expansion governance may define migration policy but does not mutate schema or application data during this governance stage.

Any later persistent change requires reviewed migration generation, representative upgrade rehearsal, rollback/restore evidence and backward-compatibility analysis before closure.

## Feature-flag boundary

Feature flags are not a substitute for authorization, accounting integrity or migration safety. They are introduced only where a controlled staged rollout has a defined owner, default state, removal/retirement condition, observability and rollback behavior.

## Professional-review boundary

Engineering may close technical stages without claiming statutory compliance. Legal, tax, audit or market-facing compliance claims require the professional-review evidence defined by the controlled compliance baseline and the expansion roadmap.

## Non-regression and stopping rule

No gate, analyzer, test, security control, accounting invariant or evidence requirement may be weakened solely to make CI green.

If a material contradiction, unresolved critical defect or invalid baseline assumption is discovered, execution stops at the current batch and the finding is evaluated before additional implementation commits are added.

## Closure state model

The repository carries a SHA-independent closure contract in `docs/governance/erp-expansion-governance-closure.md`. The parent remains OPEN until all batches are reconciled, PR #28 is squash-integrated to `main`, every required exact-main check passes and the Google Drive execution ledger records the resulting SHA and evidence.

After that external exact-SHA evidence is persisted, the parent is CLOSED. A second evidence-only main commit is intentionally unnecessary because a Git commit cannot self-embed its own final SHA and post-commit CI results.
