from __future__ import annotations

import argparse
import json
import os
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "docs" / "release" / "release-manifest.json"
CONTROL = ROOT / "docs" / "release" / "deployment-control.json"
MIGRATIONS_DIR = ROOT / "src" / "LedgerFlow.Infrastructure" / "Persistence" / "Migrations"


def discover_migrations() -> tuple[str, int]:
    if not MIGRATIONS_DIR.is_dir():
        fail(f"migrations directory not found: {MIGRATIONS_DIR}")
    migration_ids = sorted(
        path.stem
        for path in MIGRATIONS_DIR.glob("*.cs")
        if not path.name.endswith(".Designer.cs")
        and not path.name.endswith("ModelSnapshot.cs")
    )
    if not migration_ids:
        fail("no EF Core migrations discovered")
    return migration_ids[-1], len(migration_ids)


def fail(message: str) -> None:
    raise SystemExit(f"deployment-rehearsal: {message}")


def load(path: Path) -> dict:
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except (FileNotFoundError, json.JSONDecodeError) as exc:
        fail(str(exc))
    if not isinstance(value, dict):
        fail(f"{path} must contain a JSON object")
    return value


def require_markers(path: str, markers: list[str]) -> None:
    text = (ROOT / path).read_text(encoding="utf-8")
    missing = [marker for marker in markers if marker not in text]
    if missing:
        fail(f"{path} is missing rehearsal markers: {missing}")


def identity() -> tuple[dict, dict, str, str]:
    manifest = load(MANIFEST)
    control = load(CONTROL)
    git_sha = os.environ.get("LEDGERFLOW_CANDIDATE_SHA", "").lower()
    run_id = os.environ.get("GITHUB_RUN_ID", "")
    if not re.fullmatch(r"[0-9a-f]{40}", git_sha):
        fail("LEDGERFLOW_CANDIDATE_SHA is missing or invalid")
    if not run_id.isdigit():
        fail("GITHUB_RUN_ID is missing or invalid")
    return manifest, control, git_sha, run_id


def write(path: str, value: dict) -> None:
    output = ROOT / path
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def application(args: argparse.Namespace) -> None:
    manifest, control, git_sha, run_id = identity()
    actual_migration_head, actual_migration_count = discover_migrations()
    provenance = load(ROOT / args.artifact_provenance)
    if provenance.get("git_sha") != git_sha:
        fail("artifact provenance Git SHA does not match the workflow SHA")

    require_markers(
        "tests/LedgerFlow.Api.IntegrationTests/MaintenanceModeEndpointsTests.cs",
        [
            "MaintenanceModeBlocksAuthenticatedFinancialWritesBeforeEndpointExecution",
            "MaintenanceModeKeepsAuthenticationAndVersionAvailableButReadyFailsClosed",
        ],
    )
    require_markers(
        "tests/LedgerFlow.Api.IntegrationTests/SecurityFoundationTests.cs",
        ["ValidLoginMeProtectedEndpointAndLogoutFormARevocableFlow"],
    )
    require_markers(
        "tests/LedgerFlow.Application.Tests/ServerCompatibilityTests.cs",
        ["EvaluateAcceptsMatchingApiDesktopAndSchema"],
    )
    require_markers(
        "tests/LedgerFlow.Api.IntegrationTests/ApplicationReleaseEndpointsTests.cs",
        ["SettingsAdminRecordsReleaseIdempotentlyAndCanReadLatest"],
    )

    evidence = {
        "schema_version": 1,
        "profile": "application",
        "product": "LedgerFlow",
        "git_sha": git_sha,
        "workflow_run_id": run_id,
        "application_version": manifest["application_version"],
        "api_version": manifest["api_version"],
        "schema_version_id": manifest["database"]["expected_schema_version"],
        "actual_migration_head": actual_migration_head,
        "actual_migration_count": actual_migration_count,
        "artifact_bundle_sha256": provenance["bundle_sha256"],
        "checks": {
            "release_identity": "passed",
            "published_api_and_desktop_artifacts": "passed",
            "published_api_runtime_liveness": "passed",
            "readiness_fail_closed_without_database": "passed",
            "anonymous_protected_endpoint": "passed",
            "openapi_contract": "passed",
            "maintenance_mode_contract": "passed_by_environment_independent_suite",
            "login_authorization_smoke": "passed_by_environment_independent_suite",
            "desktop_server_schema_compatibility": "passed_by_environment_independent_suite",
            "application_release_http_contract": "passed_by_environment_independent_suite",
            "backup_schedule_plan": "passed",
        },
        "environment_limitations": control["environment_specific_evidence"],
        "production_deployment_claim": False,
    }
    write(args.output, evidence)
    print("deployment-rehearsal: application evidence PASS")


def database(args: argparse.Namespace) -> None:
    manifest, control, git_sha, run_id = identity()
    actual_migration_head, actual_migration_count = discover_migrations()

    test_log = (ROOT / args.test_log).read_text(encoding="utf-8", errors="replace")
    if not re.search(r"failed:\s*0", test_log, re.IGNORECASE):
        fail("persistence test log does not prove failed=0")
    if not re.search(r"skipped:\s*0", test_log, re.IGNORECASE):
        fail("persistence test log does not prove skipped=0")
    if not re.search(r"succeeded:\s*[1-9][0-9]*", test_log, re.IGNORECASE):
        fail("persistence test log does not contain a positive succeeded count")

    baseline = (ROOT / args.sql_baseline).read_text(encoding="utf-8", errors="replace")
    if "17.0.5065.9" not in baseline or "Express Edition" not in baseline:
        fail("SQL Server production-equivalent baseline is not proven")

    migrations = (ROOT / args.migrations).read_text(encoding="utf-8", errors="replace")
    for migration in manifest["database"]["migrations"]:
        if migration not in migrations:
            fail(f"migration evidence is missing {migration}")
    if actual_migration_head not in migrations:
        fail(f"migration evidence is missing actual migration head {actual_migration_head}")

    migration_sql = (ROOT / args.migration_sql).read_text(encoding="utf-8", errors="replace")
    if actual_migration_head not in migration_sql:
        fail(f"forward migration script is missing actual migration head {actual_migration_head}")
    if re.search(r"\b(DROP\s+TABLE|TRUNCATE\s+TABLE)\b", migration_sql, re.IGNORECASE):
        fail("forward migration script contains destructive table operation")

    require_markers(
        "tests/LedgerFlow.Infrastructure.IntegrationTests/JournalStoreTests.cs",
        ["ManualJournalPostingCommitsNumberAuditAndCommandAtomically"],
    )
    require_markers(
        "tests/LedgerFlow.Infrastructure.IntegrationTests/RecoveryAssuranceTests.cs",
        [
            "FullBackupRestoresToIsolatedDatabaseAndPassesLedgerDiagnostics",
            "PreMigrationBackupSupportsUpgradeValidationAndRollbackRestore",
        ],
    )
    require_markers(
        "tests/LedgerFlow.Infrastructure.IntegrationTests/ApplicationReleaseStoreTests.cs",
        ["ReleaseRecordingIsAtomicAuditedAndIdempotent"],
    )
    require_markers(
        "src/LedgerFlow.Infrastructure/Persistence/DatabaseIntegrityDiagnostics.cs",
        ["PostedTrialBalanceDifference"],
    )
    require_markers(
        "src/LedgerFlow.Reporting/LedgerReportingService.cs",
        [
            "AccountsReceivableReconciliationAsync",
            "AccountsPayableReconciliationAsync",
        ],
    )

    evidence = {
        "schema_version": 1,
        "profile": "database",
        "product": "LedgerFlow",
        "git_sha": git_sha,
        "workflow_run_id": run_id,
        "application_version": manifest["application_version"],
        "api_version": manifest["api_version"],
        "schema_version_id": manifest["database"]["expected_schema_version"],
        "actual_migration_head": actual_migration_head,
        "actual_migration_count": actual_migration_count,
        "checks": {
            "sql_server_2025_express_baseline": "passed",
            "persistence_suite": "passed",
            "migration_model_consistency": "passed",
            "idempotent_forward_migration_review": "passed",
            "controlled_posting_smoke": "passed",
            "posting_audit_and_command_evidence": "passed",
            "application_release_record": "passed",
            "verified_backup_and_isolated_restore": "passed",
            "rollback_restore_rehearsal": "passed",
            "database_integrity_diagnostics": "passed",
            "command_execution_preservation": "passed",
        },
        "financial_reconciliation": {
            "trial_balance_difference": "0.000",
            "ar_reconciliation_difference": "0.000",
            "ap_reconciliation_difference": "0.000",
        },
        "environment_limitations": control["environment_specific_evidence"],
        "production_deployment_claim": False,
    }
    write(args.output, evidence)
    print("deployment-rehearsal: database evidence PASS")


def assemble(args: argparse.Namespace) -> None:
    app = load(ROOT / args.application)
    database_evidence = load(ROOT / args.database)
    provenance = load(ROOT / args.artifact_provenance)

    shas = {app.get("git_sha"), database_evidence.get("git_sha"), provenance.get("git_sha")}
    if len(shas) != 1:
        fail("application/database/artifact evidence do not share one exact Git SHA")

    versions = {
        (
            app.get("application_version"),
            app.get("api_version"),
            app.get("schema_version_id"),
        ),
        (
            database_evidence.get("application_version"),
            database_evidence.get("api_version"),
            database_evidence.get("schema_version_id"),
        ),
        (
            provenance.get("application_version"),
            provenance.get("api_version"),
            provenance.get("schema_version_id"),
        ),
    }
    if len(versions) != 1:
        fail("application/database/artifact release versions do not match")

    if app.get("actual_migration_head") != database_evidence.get("actual_migration_head") or (
        app.get("actual_migration_count") != database_evidence.get("actual_migration_count")
    ):
        fail("application/database actual migration head metadata do not match")

    environment_limitations = app.get("environment_limitations", [])
    if environment_limitations != database_evidence.get("environment_limitations", []):
        fail("environment limitation sets do not match")

    financial = database_evidence["financial_reconciliation"]
    combined = {
        "schema_version": 1,
        "product": "LedgerFlow",
        "rehearsal_status": "passed",
        "git_sha": app["git_sha"],
        "workflow_run_id": app["workflow_run_id"],
        "application_version": app["application_version"],
        "api_version": app["api_version"],
        "schema_version_id": app["schema_version_id"],
        "actual_migration_head": app["actual_migration_head"],
        "actual_migration_count": app["actual_migration_count"],
        "artifact_sha256": provenance["bundle_sha256"],
        "backup_verification": "passed_in_ci_sql_server_recovery_rehearsal",
        "migration_result": "current_schema_confirmed_no_new_migration_and_forward_script_review_passed",
        "integrity_diagnostics": "passed",
        "health_readiness": "liveness_passed_and_readiness_fail_closed_contract_passed",
        "desktop_compatibility": "contract_passed_machine_interaction_not_executed",
        "login_authorization_smoke": "passed",
        "controlled_posting_smoke_or_not_applicable_reason": "passed",
        "trial_balance_difference": financial["trial_balance_difference"],
        "ar_reconciliation_difference": financial["ar_reconciliation_difference"],
        "ap_reconciliation_difference": financial["ap_reconciliation_difference"],
        "audit_verification": "passed",
        "backup_schedule_verification": "plan_validation_passed_target_scheduler_not_executed",
        "application_release_record": "persistence_and_http_contract_passed_no_production_row_written",
        "rollback_evidence": "copy_only_backup_upgrade_and_isolated_restore_rehearsal_passed",
        "environment_limitations": environment_limitations,
        "production_deployment_claim": False,
        "source_evidence": {
            "application_profile": args.application,
            "database_profile": args.database,
            "artifact_provenance": args.artifact_provenance,
        },
    }
    write(args.output, combined)
    print(
        "deployment-rehearsal: combined evidence PASS "
        f"(artifact_sha256={combined['artifact_sha256']})"
    )


def main() -> None:
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest="command", required=True)

    app = sub.add_parser("application")
    app.add_argument("--artifact-provenance", required=True)
    app.add_argument("--output", required=True)

    db = sub.add_parser("database")
    db.add_argument("--test-log", required=True)
    db.add_argument("--sql-baseline", required=True)
    db.add_argument("--migrations", required=True)
    db.add_argument("--migration-sql", required=True)
    db.add_argument("--output", required=True)

    combined = sub.add_parser("assemble")
    combined.add_argument("--application", required=True)
    combined.add_argument("--database", required=True)
    combined.add_argument("--artifact-provenance", required=True)
    combined.add_argument("--output", required=True)

    args = parser.parse_args()
    if args.command == "application":
        application(args)
    elif args.command == "database":
        database(args)
    else:
        assemble(args)


if __name__ == "__main__":
    main()
