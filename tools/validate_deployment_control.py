from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CONTROL = ROOT / "docs" / "release" / "deployment-control.json"
RUNBOOK = ROOT / "docs" / "operations" / "deployment-assurance.md"
RELEASE_MANIFEST = ROOT / "docs" / "release" / "release-manifest.json"

EXPECTED_SEQUENCE = [
    "verify_release_identity",
    "verify_verified_backup",
    "enter_controlled_maintenance",
    "record_pre_deployment_versions",
    "apply_reviewed_migration_or_confirm_none",
    "run_database_integrity_diagnostics",
    "deploy_api_service",
    "verify_health_and_readiness",
    "deploy_compatible_desktop",
    "verify_client_server_schema_compatibility",
    "run_controlled_accounting_smoke",
    "verify_audit_evidence",
    "verify_backup_schedule",
    "record_application_release",
    "exit_controlled_maintenance",
    "monitor_initial_operation",
]
EXPECTED_ROLLBACK_SEQUENCE = [
    "stop_deployment",
    "preserve_failure_evidence",
    "restore_verified_backup",
    "restore_compatible_application_release",
    "run_database_integrity_diagnostics",
    "reopen_only_after_validation",
]
REQUIRED_CLOSURE_EVIDENCE = {
    "git_sha",
    "ci_runs",
    "application_version",
    "api_version",
    "schema_version",
    "artifact_sha256",
    "backup_verification",
    "migration_result",
    "integrity_diagnostics",
    "health_readiness",
    "desktop_compatibility",
    "login_authorization_smoke",
    "controlled_posting_smoke_or_not_applicable_reason",
    "trial_balance_difference",
    "ar_reconciliation_difference",
    "ap_reconciliation_difference",
    "audit_verification",
    "backup_schedule_verification",
    "application_release_record",
    "rollback_evidence",
    "environment_limitations",
}
REQUIRED_ENVIRONMENT_EVIDENCE = {
    "windows_service_installation_and_service_account_behavior",
    "office_lan_routing_and_tls_trust",
    "windows_task_scheduler_execution",
    "production_backup_volume_permissions",
    "secondary_copy_infrastructure",
    "local_wpf_interaction",
    "physical_printer_behavior",
}
REQUIRED_REFERENCES = {
    "docs/release/release-manifest.json",
    "docs/release/release-notes.md",
    "docs/operations/backup-policy.md",
    "docs/operations/restore-runbook.md",
    "docs/operations/migration-rehearsal.md",
    "docs/operations/maintenance-mode.md",
    "docs/operations/https-deployment.md",
    "planning/environment-limitations.md",
    "docs/operations/deployment-rehearsal.md",
    "docs/release/deployment-closure.md",
}


def fail(message: str) -> None:
    print(f"deployment-control: {message}", file=sys.stderr)
    raise SystemExit(1)


def load_json(path: Path) -> dict:
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except (FileNotFoundError, json.JSONDecodeError) as exc:
        fail(str(exc))
    if not isinstance(value, dict):
        fail(f"{path.relative_to(ROOT)} must contain a JSON object")
    return value


def main() -> None:
    control = load_json(CONTROL)
    release = load_json(RELEASE_MANIFEST)

    if control.get("schema_version") != 1:
        fail("schema_version must be 1")
    if control.get("product") != "LedgerFlow":
        fail("product identity changed")
    if control.get("lifecycle") != "release_candidate_to_controlled_deployment":
        fail("deployment lifecycle changed")
    if control.get("source_release_manifest") != "docs/release/release-manifest.json":
        fail("source release manifest reference changed")
    if control.get("state") not in {"prepared", "executing", "closed"}:
        fail("unsupported deployment-control state")
    if control.get("deployment_sequence") != EXPECTED_SEQUENCE:
        fail("controlled deployment sequence changed or is incomplete")

    rollback = control.get("rollback")
    if not isinstance(rollback, dict):
        fail("rollback contract is required")
    if rollback.get("strategy") != "restore_when_forward_rollback_is_not_proven_safe":
        fail("rollback strategy changed")
    if rollback.get("sequence") != EXPECTED_ROLLBACK_SEQUENCE:
        fail("rollback sequence changed or is incomplete")
    forbidden = set(rollback.get("forbidden_actions", []))
    for action in {
        "manual_repair_of_posted_financial_rows",
        "unreviewed_production_sql",
        "reopen_service_before_integrity_validation",
    }:
        if action not in forbidden:
            fail(f"rollback safety action missing: {action}")

    evidence = set(control.get("closure_evidence_required", []))
    missing_evidence = REQUIRED_CLOSURE_EVIDENCE - evidence
    if missing_evidence:
        fail(f"closure evidence incomplete: {sorted(missing_evidence)}")

    environment = set(control.get("environment_specific_evidence", []))
    missing_environment = REQUIRED_ENVIRONMENT_EVIDENCE - environment
    if missing_environment:
        fail(f"environment-specific evidence incomplete: {sorted(missing_environment)}")

    policy = control.get("evidence_policy")
    if not isinstance(policy, dict):
        fail("evidence_policy is required")
    if policy.get("production_claim_requires_deployment_environment_evidence") is not True:
        fail("production claims must require deployment-environment evidence")
    if policy.get("ci_may_substitute_for_machine_specific_checks") is not False:
        fail("CI must not substitute for machine-specific checks")
    if policy.get("unavailable_checks_must_be_documented_not_fabricated") is not True:
        fail("unavailable checks must be documented rather than fabricated")
    if policy.get("repository_stage_may_close_with_external_operational_handoff") is not True:
        fail("repository stage closure must permit explicit operational handoff")
    if policy.get("closure_effective_only_after_exact_merged_main_ci_green") is not True:
        fail("closure must require exact merged-main CI")

    refs = set(control.get("references", []))
    if refs != REQUIRED_REFERENCES:
        fail("controlled reference set changed or is incomplete")
    for rel in refs:
        if not (ROOT / rel).is_file():
            fail(f"referenced control file is missing: {rel}")

    if release.get("product") != "LedgerFlow":
        fail("source release manifest product identity changed")
    if not release.get("application_version") or not release.get("api_version"):
        fail("release application/API version is missing")
    database = release.get("database")
    if not isinstance(database, dict) or not database.get("expected_schema_version"):
        fail("release schema version is missing")
    backup = release.get("backup_restore_prerequisite")
    if not isinstance(backup, dict) or backup.get("mandatory_before_production_deployment") is not True:
        fail("release no longer requires backup/restore readiness before deployment")

    release_recording = control.get("application_release_recording")
    if not isinstance(release_recording, dict):
        fail("application_release_recording contract is required")
    if release_recording.get("endpoint") != "POST /api/v1/system/releases":
        fail("application release recording endpoint changed")
    if release_recording.get("latest_endpoint") != "GET /api/v1/system/releases/latest":
        fail("application release latest endpoint changed")
    if release_recording.get("permission") != "Settings.Manage":
        fail("application release recording permission changed")
    if release_recording.get("requires_database_readiness") is not True:
        fail("application release recording must require database readiness")
    if release_recording.get("requires_schema_compatibility") is not True:
        fail("application release recording must require schema compatibility")
    if release_recording.get("audit_event") != "APPLICATION_RELEASE_RECORDED":
        fail("application release audit event changed")
    required_provenance = {
        "application_version",
        "api_version",
        "schema_version",
        "git_commit_sha",
        "artifact_sha256",
        "installed_at_utc",
        "installed_by_user_id",
    }
    if set(release_recording.get("provenance_fields", [])) != required_provenance:
        fail("application release provenance fields changed or are incomplete")

    rehearsal = control.get("rehearsal_evidence")
    if not isinstance(rehearsal, dict):
        fail("rehearsal_evidence contract is required")
    expected_rehearsal = {
        "artifact_provenance_file": "release-artifact-provenance.json",
        "application_profile": "deployment-application-evidence.json",
        "database_profile": "deployment-database-evidence.json",
        "combined_profile": "deployment-rehearsal-evidence.json",
        "exact_git_sha_required": True,
        "exact_financial_zero_required": True,
        "production_deployment_claim_allowed": False,
    }
    if rehearsal != expected_rehearsal:
        fail("deployment rehearsal evidence contract changed")

    if control["state"] == "prepared":
        if release.get("release_status") != "release_candidate_frozen":
            fail("prepared deployment control requires a frozen release candidate")
        freeze = release.get("freeze_policy")
        if not isinstance(freeze, dict) or freeze.get("freeze_status") != "active":
            fail("prepared deployment control requires active RC freeze")
        if control.get("closure_record") is not None:
            fail("prepared deployment control must not claim a closure record")

    if control["state"] == "closed":
        closure = control.get("closure_record")
        if not isinstance(closure, dict):
            fail("closed deployment control requires closure_record")
        missing = REQUIRED_CLOSURE_EVIDENCE - set(closure)
        if missing:
            fail(f"closed deployment record is missing evidence: {sorted(missing)}")
        if closure.get("closure_scope") != "repository_release_engineering_and_controlled_deployment_assurance":
            fail("closed deployment control has an unsupported closure scope")
        if closure.get("stage_status") != "closed_repository_scope":
            fail("repository closure status changed")
        if closure.get("production_deployment_completed") is not False:
            fail("repository closure must not claim production deployment completion")
        if closure.get("production_deployment_claim") is not False:
            fail("repository closure must not make a production deployment claim")
        if closure.get("operational_handoff_required") is not True:
            fail("closed repository scope must retain operational handoff")
        if set(closure.get("environment_limitations", [])) != REQUIRED_ENVIRONMENT_EVIDENCE:
            fail("closure environment obligations changed or are incomplete")
        for field in {
            "trial_balance_difference",
            "ar_reconciliation_difference",
            "ap_reconciliation_difference",
        }:
            if closure.get(field) != "0.000":
                fail(f"{field} must be exactly 0.000 at closure")
        if "no production ApplicationRelease row was written" not in closure.get("application_release_record", ""):
            fail("closure must state that CI did not write a production ApplicationRelease row")
        if "exact merged-main Build/Test, Governance and CodeQL" not in closure.get("closure_effective_condition", ""):
            fail("closure effective condition must require exact merged-main gates")

    try:
        runbook = RUNBOOK.read_text(encoding="utf-8")
    except FileNotFoundError as exc:
        fail(str(exc))
    for heading in [
        "# Controlled Deployment Assurance",
        "## Scope and evidence boundary",
        "## Pre-deployment gates",
        "## Controlled deployment sequence",
        "## Rollback and recovery",
        "## Closure evidence",
        "## Environment-specific checks",
        "## Change control",
    ]:
        if heading not in runbook:
            fail(f"deployment assurance runbook missing heading: {heading}")
    for step in EXPECTED_SEQUENCE:
        if f"`{step}`" not in runbook:
            fail(f"deployment assurance runbook missing sequence step: {step}")

    print(
        "deployment-control: PASS "
        f"({len(EXPECTED_SEQUENCE)} deployment steps; "
        f"{len(EXPECTED_ROLLBACK_SEQUENCE)} rollback steps; "
        f"{len(REQUIRED_CLOSURE_EVIDENCE)} closure evidence fields; "
        f"state={control['state']})"
    )


if __name__ == "__main__":
    main()
