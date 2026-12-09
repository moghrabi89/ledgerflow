# Approval Workflow Validation

The workflow validation suite proves the reusable approval engine, its persistence boundary and its integration with materially different modules.

## Domain and application evidence

Automated tests cover:

- non-overlapping threshold routing and route-boundary selection;
- contiguous approval steps;
- SHA-256 payload-fingerprint validation;
- maker/checker self-approval denial;
- stale payload rejection;
- threshold-selected approval chains;
- active and expired delegation behavior;
- optimistic-concurrency conflict handling;
- privileged emergency override with explicit reason;
- workflow inbox filtering by segregation of duties, direct approval permission and bounded delegation;
- exact latest-workflow-by-subject lookup;
- reusable approval-gate state handling.

## Cross-module non-regression

Manual Journal tests prove:

- eligible persisted Journals can be submitted through the reusable workflow;
- posting remains unchanged when no effective workflow policy applies;
- an effective policy blocks posting without exact Approved state;
- stale approval cannot authorize a materially edited Journal.

Party tests prove:

- Supplier/Both creation under an effective policy is persisted inactive and pending approval;
- pending approval cannot be bypassed by ordinary activation;
- an eligible pending Supplier can be submitted through the same workflow engine;
- approved activation requires the exact current payload.

## API and Desktop evidence

API integration verifies runtime workflow endpoints, workflow administration, authorization and OpenAPI metadata.

Desktop integration verifies:

- approval inbox loading;
- Approve, Return and Reject operations;
- required reason behavior for Return/Reject;
- Journal Submit Approval;
- Party Submit Approval;
- no direct Desktop persistence bypass.

## Persistence and migration evidence

SQL integration verifies workflow persistence, rowversion concurrency, delegation/policy boundaries and append-only audit effects.

Migration-shape tests verify:

- the workflow foundation migration is additive and its rollback is scoped;
- the Party approval-state migration adds only `acct.Party.IsPendingApproval bit NOT NULL DEFAULT 0`;
- the Party approval rollback removes only that column;
- the EF model snapshot identifies the latest migration;
- controlled recovery keeps earlier organizational-dimension and integrity baselines intact.

CI also generates and reviews idempotent forward SQL and controlled rollback SQL.

## Closure gate

The capability is acceptable only when all of the following remain green on the same candidate SHA:

- Governance and SDK baseline;
- Release build with warnings-as-errors;
- locked restore and NuGet Audit;
- environment-independent domain/application/API/accounting/architecture tests;
- critical-module coverage policy;
- targeted accounting mutation gate;
- formatting and analyzers;
- SQL Server persistence integration;
- migration/model consistency;
- idempotent forward SQL;
- controlled rollback SQL;
- performance regression policy;
- Runtime API/OpenAPI probe;
- exact-SHA combined deployment rehearsal.

No threshold, authorization check, analyzer, accounting invariant, migration-safety check or test may be weakened to obtain closure.

## Environment boundary

The interactive execution environment does not provide the project .NET/SQL toolchain. Executable closure evidence therefore comes from the repository's controlled exact-SHA GitHub CI. This limitation does not authorize simulated test claims.
