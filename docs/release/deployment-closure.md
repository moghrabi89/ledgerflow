# Deployment-Assurance Closure Contract

## Status

The LedgerFlow repository release-engineering and controlled-deployment-assurance stage is **closed in repository scope** when the exact merged `main` SHA passes all required Build/Test, Governance and CodeQL gates.

This document deliberately does **not** claim that production deployment occurred.

## Closure scope

Included in the closed scope are frozen release identity, Release build, locked restore/audit, published API/Desktop artifacts, deterministic artifact provenance, runtime/readiness contracts, authentication/authorization, maintenance mode, Desktop/API/schema compatibility, controlled accounting posting, Trial Balance, AR/AP reconciliation, audit evidence, ApplicationRelease contracts, SQL Server migration/model validation, backup/restore, rollback rehearsal and CommandExecution preservation.

The automated acceptance baseline at closure is **302 passed, 0 failed, 0 skipped**.

## Financial closure invariants

- Trial Balance difference: `0.000`
- AR reconciliation difference: `0.000`
- AP reconciliation difference: `0.000`

These values are proven by controlled SQL Server rehearsal evidence, not by production financial activity.

## Exact-SHA identity

The repository does not self-embed the commit SHA of the commit containing this document because that would change the SHA.

The binding rule is:

`closure identity = Git commit containing this closure contract`

The exact candidate SHA, exact merged-main SHA, workflow run IDs and final artifact SHA-256 are retained in GitHub PR #26 / GitHub Actions and in the controlled Google Drive final closure checkpoint.

## Production deployment boundary

At repository closure:

- `production_deployment_completed = false`
- `production_deployment_claim = false`
- no production `ApplicationRelease` row is asserted;
- no production financial posting is asserted;
- no target Windows Service installation is asserted.

Repository automation is not allowed to convert missing target-machine evidence into PASS.

## Operational handoff obligations

The following seven controls require target-environment/operator evidence before anyone may claim a production deployment:

1. Windows Service installation and service-account behavior.
2. Office-LAN routing and TLS trust.
3. Windows Task Scheduler execution.
4. Production backup-volume permissions.
5. Independent/secondary-copy infrastructure.
6. Local WPF interaction.
7. Physical printer behavior.

These obligations remain open operational controls after repository-stage closure. They are not software-stage defects and they do not weaken the tested recovery, accounting or compatibility guarantees.

## Effective closure condition

The closure represented by this contract becomes externally effective only after:

1. the final validation candidate passes all required CI/CodeQL gates;
2. PR #26 is merged according to the controlled merge procedure;
3. the resulting exact `main` SHA independently passes Build/Test, Governance and CodeQL;
4. the final Google Drive closure checkpoint records the merged SHA, run IDs, final artifact hash and the seven operational handoff obligations.

Until those four conditions are met, this document is a closure contract awaiting final merge verification rather than proof of completed closure.
