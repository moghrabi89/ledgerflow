# Controlled Deployment Assurance

## Purpose

This document governs the transition from a frozen LedgerFlow release candidate to a controlled deployment. It is an operational control, not a claim that a production environment has already been exercised.

The governing rule is evidence first:

`artifact exists != artifact verified`
`service started != system ready`
`migration completed != ledger integrity proven`
`backup created != recovery proven`

## Scope and evidence boundary

Repository automation may verify release identity, locked restore, build/test gates, migration/model consistency, SQL Server integrity/recovery behavior, health/readiness semantics, version compatibility contracts and deployment-control metadata.

Machine-specific claims require evidence from the target environment. Repository CI must not be represented as proof that a Windows Service was installed correctly on the target machine, that office-LAN TLS trust works, that Windows Task Scheduler ran under the intended account, or that production backup-volume and secondary-copy permissions are correct.

Unavailable environment checks are recorded as limitations. They are never silently converted into PASS evidence.

## Pre-deployment gates

Deployment does not start until all of the following are true:

1. The exact frozen release identity is known and its required CI is green.
2. The release artifact SHA-256 is recorded and traceable to that identity.
3. A verified backup is available according to the backup/recovery policy.
4. The maintenance window and rollback path are ready.
5. The migration set is reviewed, or the release explicitly records that no migration is required.
6. No unresolved Blocker/Critical condition invalidates deployment.

## Controlled deployment sequence

The machine-readable authority is `docs/release/deployment-control.json`. The ordered sequence is:

1. `verify_release_identity`
2. `verify_verified_backup`
3. `enter_controlled_maintenance`
4. `record_pre_deployment_versions`
5. `apply_reviewed_migration_or_confirm_none`
6. `run_database_integrity_diagnostics`
7. `deploy_api_service`
8. `verify_health_and_readiness`
9. `deploy_compatible_desktop`
10. `verify_client_server_schema_compatibility`
11. `run_controlled_accounting_smoke`
12. `verify_audit_evidence`
13. `verify_backup_schedule`
14. `record_application_release`
15. `exit_controlled_maintenance`
16. `monitor_initial_operation`

A step is complete only when its output is verified and retained in the deployment evidence record.

## Rollback and recovery

When forward rollback is not proven safe, use recovery rather than improvised production repair:

`stop deployment`
→ `preserve failure evidence`
→ `restore verified backup`
→ `restore compatible application release`
→ `run database integrity diagnostics`
→ `reopen only after validation`

Manual repair of Posted financial rows, unreviewed production SQL and reopening service before integrity validation are prohibited recovery shortcuts.

## Closure evidence

The closure record must identify the exact Git SHA and CI runs; application/API/schema versions; artifact SHA-256; backup verification; migration outcome; integrity diagnostics; health/readiness; Desktop compatibility; login/authorization smoke; controlled posting smoke or an explicit not-applicable reason; Trial Balance, AR and AP differences; audit verification; backup-schedule verification; the `ApplicationRelease` record; rollback evidence; and environment limitations.

Financial closure values are exact:

- Trial Balance difference: `0.000`
- AR reconciliation difference: `0.000`
- AP reconciliation difference: `0.000`

A successful deployment record may not be created from assumptions or conversational memory.

## Environment-specific checks

The following require target-machine or operator evidence and are not fabricated by repository automation:

- Windows Service installation and service-account behavior;
- office-LAN routing and TLS trust;
- Windows Task Scheduler execution;
- production backup-volume permissions;
- independent/secondary-copy infrastructure;
- local WPF interaction;
- physical printer behavior.

If a check cannot be executed in the connected environment, record that limitation explicitly and preserve all compatible automated evidence instead.

## Repository-stage closure and operational handoff

The repository stage may be closed when all executable controls pass on the exact final candidate and exact merged-main SHA, while unavailable machine-specific checks are explicitly transferred to an operational handoff.

A repository-stage closure must record:

- `production_deployment_completed = false`;
- `production_deployment_claim = false`;
- the exact seven target-environment obligations;
- that no production `ApplicationRelease` row was written by CI;
- that production backup, Windows Service, Task Scheduler, office-LAN/TLS, WPF and printer evidence remains external.

This distinction is mandatory: **stage closure is not a production deployment claim**. Production deployment may only be declared after target-environment evidence exists.

## Change control

This document does not weaken the frozen release-candidate policy. Product feature additions remain prohibited after freeze. Deployment-control changes must preserve accounting integrity, rollback safety, security boundaries and the exact-SHA CI gate.
