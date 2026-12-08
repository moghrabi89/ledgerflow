# ERP feature modules remain bounded slices inside the modular monolith

- **ID:** ADR-019
- **Status:** Accepted

## Context

LedgerFlow V1 is a layered modular monolith. The ERP expansion adds 23 capabilities, but expanding product scope must not create a project-per-feature topology, circular dependencies or independent financial kernels.

The controlled expansion plan keeps the modular monolith as the default and defines bounded feature slices across the existing Domain, Application, Contracts, Infrastructure, API, Desktop, Reporting, tests and documentation surfaces.

## Decision

ERP additions are implemented as bounded feature modules inside the existing layered solution.

A feature may introduce responsibility-based folders/slices within:

- `LedgerFlow.Domain/<Module>`;
- `LedgerFlow.Application/<Module>`;
- `LedgerFlow.Contracts/<Module>`;
- `LedgerFlow.Infrastructure/<Module>`;
- `LedgerFlow.Api/<Module>`;
- `LedgerFlow.Desktop/<Module>`;
- `LedgerFlow.Reporting/<Module>`;
- the corresponding test and documentation surfaces.

A separate project/assembly per feature is forbidden by default. A new assembly requires a later governed ADR demonstrating measurable coupling pressure, security isolation, independent deployment/testing need or package-boundary pressure.

Cross-module behavior uses controlled contracts/application boundaries. Desktop remains API-mediated and no module may introduce direct client-to-database access.

## Invariants

- ADR-001 modular-monolith architecture remains in force.
- ADR-003 API-mediated desktop data access remains in force.
- No module may create a second ledger or competing accounting source of truth.
- Shared foundations such as workflow, privacy, integration, currency, tax and dimensions are consumed through governed boundaries rather than copied into each feature.
- Permanent artifact names describe responsibilities and do not encode planning stage/work-package numbers.

## Consequences

- Feature ownership can expand without multiplying deployable units by default.
- Architecture tests may enforce allowed project references and dependency direction.
- A future split into a new assembly is possible only through explicit evidence and ADR review.
- Business-feature implementation remains blocked until its prerequisite architecture and governance gates are satisfied.

## Related requirements

`ERP-001` through `ERP-023`, with direct foundation impact on `ERP-011`, `ERP-013`, `ERP-018`, `ERP-020`, `ERP-022` and `ERP-023`.

## Verification

Repository architecture tests and governance validation must preserve the approved dependency graph, responsibility-based naming and absence of direct Desktop-to-persistence coupling.
