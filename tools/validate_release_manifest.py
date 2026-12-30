from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "docs" / "release" / "release-manifest.json"
NOTES = ROOT / "docs" / "release" / "release-notes.md"
BUILD_PROPS = ROOT / "Directory.Build.props"
PROGRAM = ROOT / "src" / "LedgerFlow.Api" / "Program.cs"
MIGRATIONS = ROOT / "src" / "LedgerFlow.Infrastructure" / "Persistence" / "Migrations"

def discover_migrations() -> list[str]:
    if not MIGRATIONS.is_dir():
        fail(f"migrations directory not found: {MIGRATIONS}")
    discovered = sorted(
        path.stem
        for path in MIGRATIONS.glob("*_*.cs")
        if not path.name.endswith(".Designer.cs")
        and not path.name.endswith("ModelSnapshot.cs")
    )
    if not discovered:
        fail("no EF Core migrations discovered")
    return discovered


EXPECTED_LIMITATIONS = {f"LIMIT-{i:03d}" for i in range(1, 9)}
REQUIRED_REFERENCES = {
    "docs/operations/backup-policy.md",
    "docs/operations/restore-runbook.md",
    "docs/operations/migration-rehearsal.md",
    "docs/testing/recovery-assurance-validation.md",
}

def fail(message: str) -> None:
    print(f"release-manifest: {message}", file=sys.stderr)
    raise SystemExit(1)

def main() -> None:
    try:
        data = json.loads(MANIFEST.read_text(encoding="utf-8"))
    except (FileNotFoundError, json.JSONDecodeError) as exc:
        fail(str(exc))

    if data.get("schema_version") != 1:
        fail("schema_version must be 1")
    if data.get("product") != "LedgerFlow":
        fail("product identity changed")
    if data.get("release_status") != "post_p39_hardening_candidate":
        fail("release status must be post_p39_hardening_candidate")
    if data.get("release_candidate_commit_sha") is not None:
        fail("release_candidate_commit_sha must remain null to avoid impossible self-referential SHA embedding")
    if data.get("release_candidate_commit_bound_at_freeze") is not True:
        fail("RC commit binding policy changed")
    identity = data.get("release_candidate_identity")
    if not isinstance(identity, dict):
        fail("release_candidate_identity is required")
    if identity.get("binding_mode") != "git_commit_containing_this_manifest":
        fail("candidate identity binding mode changed")
    if not identity.get("branch") or not identity.get("frozen_on"):
        fail("candidate branch and freeze date are required")

    build_props = BUILD_PROPS.read_text(encoding="utf-8")
    match = re.search(r"<Version>([^<]+)</Version>", build_props)
    if not match:
        fail("Directory.Build.props Version is missing")
    if data.get("application_version") != match.group(1):
        fail("application version does not match Directory.Build.props")

    program = PROGRAM.read_text(encoding="utf-8")
    if f'"{data.get("api_version")}"' not in program:
        fail("API version is not represented by the runtime version endpoint")
    if f'"{data.get("minimum_desktop_version")}"' not in program:
        fail("minimum Desktop version is not represented by the runtime version endpoint")
    if "OpenApiSpecVersion.OpenApi3_2" not in program:
        fail("runtime no longer declares OpenAPI 3.2")
    if data.get("openapi_version") != "3.2.0":
        fail("manifest OpenAPI version must be 3.2.0")

    discovered_migrations = discover_migrations()
    database = data.get("database", {})
    if database.get("migrations") != discovered_migrations:
        fail("migration list changed or is incomplete")
    if database.get("expected_schema_version") != discovered_migrations[-1]:
        fail("expected schema version must equal the latest migration")

    migration_files = {p.name for p in MIGRATIONS.glob("*.cs")}
    for migration in discovered_migrations:
        if not any(migration in name for name in migration_files):
            fail(f"migration file missing for {migration}")

    if database.get("database_collation") != "Arabic_100_CI_AS_SC_UTF8":
        fail("database collation changed")
    if database.get("invariant_code_collation") != "Latin1_General_100_BIN2":
        fail("invariant-code collation changed")

    capabilities = data.get("capabilities", {})
    cash_treasury = capabilities.get("cash_and_treasury")
    if (
        not isinstance(cash_treasury, dict)
        or cash_treasury.get("enabled") is not True
        or cash_treasury.get("requirement_id") != "ERP-007"
    ):
        fail("capabilities.cash_and_treasury must be enabled with requirement_id ERP-007")
    inventory_warehousing = capabilities.get("inventory_and_warehousing")
    if (
        not isinstance(inventory_warehousing, dict)
        or inventory_warehousing.get("enabled") is not True
        or inventory_warehousing.get("requirement_id") != "ERP-008"
    ):
        fail("capabilities.inventory_and_warehousing must be enabled with requirement_id ERP-008")
    fixed_assets = capabilities.get("fixed_assets")
    if (
        not isinstance(fixed_assets, dict)
        or fixed_assets.get("enabled") is not True
        or fixed_assets.get("requirement_id") != "ERP-009"
    ):
        fail("capabilities.fixed_assets must be enabled with requirement_id ERP-009")
    period_closing = capabilities.get("period_and_year_end_closing")
    if (
        not isinstance(period_closing, dict)
        or period_closing.get("enabled") is not True
        or period_closing.get("requirement_id") != "ERP-006"
    ):
        fail("capabilities.period_and_year_end_closing must be enabled with requirement_id ERP-006")
    ifrs_readiness = capabilities.get("ifrs_reporting_readiness")
    if (
        not isinstance(ifrs_readiness, dict)
        or ifrs_readiness.get("enabled") is not True
        or ifrs_readiness.get("requirement_id") != "ERP-015"
    ):
        fail("capabilities.ifrs_reporting_readiness must be enabled with requirement_id ERP-015")
    financial_statements = capabilities.get("financial_statements")
    if (
        not isinstance(financial_statements, dict)
        or financial_statements.get("enabled") is not True
        or financial_statements.get("requirement_id") != "ERP-005"
    ):
        fail("capabilities.financial_statements must be enabled with requirement_id ERP-005")
    budgeting_and_forecasting = capabilities.get("budgeting_and_forecasting")
    if (
        not isinstance(budgeting_and_forecasting, dict)
        or budgeting_and_forecasting.get("enabled") is not True
        or budgeting_and_forecasting.get("requirement_id") != "ERP-012"
    ):
        fail("capabilities.budgeting_and_forecasting must be enabled with requirement_id ERP-012")
    payroll_and_employee_accounting = capabilities.get("payroll_and_employee_accounting")
    if (
        not isinstance(payroll_and_employee_accounting, dict)
        or payroll_and_employee_accounting.get("enabled") is not True
        or payroll_and_employee_accounting.get("requirement_id") != "ERP-016"
        or payroll_and_employee_accounting.get("production_activation_boundary")
        != "fail_closed_pending_PR-PAYROLL_and_PR-PRIVACY"
    ):
        fail(
            "capabilities.payroll_and_employee_accounting must be enabled with requirement_id ERP-016 "
            "and fail_closed_pending_PR-PAYROLL_and_PR-PRIVACY production_activation_boundary"
        )
    advanced_audit_and_compliance = capabilities.get("advanced_audit_and_compliance")
    if (
        not isinstance(advanced_audit_and_compliance, dict)
        or advanced_audit_and_compliance.get("enabled") is not True
        or advanced_audit_and_compliance.get("requirement_id") != "ERP-017"
        or advanced_audit_and_compliance.get("compliance_claim_boundary")
        != "technical_assurance_only_professional_review_checkpoints_remain_required"
    ):
        fail(
            "capabilities.advanced_audit_and_compliance must be enabled with requirement_id ERP-017 "
            "and technical_assurance_only_professional_review_checkpoints_remain_required "
            "compliance_claim_boundary"
        )
    reporting_and_business_intelligence = capabilities.get("reporting_and_business_intelligence")
    if (
        not isinstance(reporting_and_business_intelligence, dict)
        or reporting_and_business_intelligence.get("enabled") is not True
        or reporting_and_business_intelligence.get("requirement_id") != "ERP-019"
        or reporting_and_business_intelligence.get("indicator_boundary")
        != "operational_indicators_distinct_from_statutory_statements"
    ):
        fail(
            "capabilities.reporting_and_business_intelligence must be enabled with requirement_id ERP-019 "
            "and operational_indicators_distinct_from_statutory_statements indicator_boundary"
        )
    enterprise_operations = capabilities.get("enterprise_operations")
    if (
        not isinstance(enterprise_operations, dict)
        or enterprise_operations.get("enabled") is not True
        or enterprise_operations.get("requirement_id") != "ERP-021"
        or enterprise_operations.get("deployment_claim_boundary")
        != "rehearsal_evidence_only_target_environment_handoff_and_PR-MARKET_remain_required"
    ):
        fail(
            "capabilities.enterprise_operations must be enabled with requirement_id ERP-021 "
            "and rehearsal_evidence_only_target_environment_handoff_and_PR-MARKET_remain_required "
            "deployment_claim_boundary"
        )

    acceptance = data.get("acceptance", {})
    if acceptance.get("accounting_acceptance") != "passed_20_release_blocking_scenarios":
        fail("accounting acceptance status is incomplete")
    if acceptance.get("professional_review") != "completed_owner_attested_with_module_activation_gates":
        fail("professional review status is incomplete")
    if acceptance.get("human_uat") != "accepted_owner_attested":
        fail("human UAT must be accepted by owner attestation")
    if acceptance.get("human_uat_evidence") != "docs/testing/user-acceptance-signoff.md":
        fail("human UAT evidence reference changed")
    if acceptance.get("rc_freeze") != "post_p39_hardening_wave":
        fail("RC freeze status must be post_p39_hardening_wave")
    if acceptance.get("critical_blocker_status") != "none_open_at_wave1_hardening":
        fail("Critical/Blocker hardening status is not closed")

    backup = data.get("backup_restore_prerequisite", {})
    refs = set(backup.get("references", []))
    if refs != REQUIRED_REFERENCES:
        fail("backup/restore reference set changed")
    for rel in refs:
        if not (ROOT / rel).is_file():
            fail(f"backup/restore reference missing: {rel}")

    limitations = data.get("known_limitations")
    if not isinstance(limitations, list):
        fail("known_limitations must be a list")
    ids = {item.get("id") for item in limitations if isinstance(item, dict)}
    if ids != EXPECTED_LIMITATIONS:
        fail("known limitations are incomplete or changed unexpectedly")

    deferred = set(data.get("deferred_decisions", []))
    required_deferred = {
        "jofotara_live_production_activation_pending_JO-ISTD-EINV_and_PR-EINV",
        "payroll_statutory_production_activation_pending_PR-PAYROLL_and_PR-PRIVACY",
        "target_environment_production_handoff_and_PR-MARKET_signoff",
    }
    if deferred != required_deferred:
        fail("deferred decision set changed")

    compliance = data.get("security_compliance_notes", {})
    if compliance.get("blanket_statutory_claim_allowed") is not False:
        fail("blanket statutory claim must remain disabled")

    freeze = data.get("freeze_policy", {})
    if freeze.get("feature_additions_after_freeze") is not False:
        fail("freeze policy must prohibit feature additions")
    if freeze.get("final_sha_requires_all_applicable_ci_green") is not True:
        fail("final SHA CI policy changed")
    if freeze.get("freeze_status") != "wave1_hardening" or not freeze.get("frozen_on"):
        fail("freeze control is not active")
    if "new candidate identity" not in freeze.get("change_control", ""):
        fail("post-freeze defect change-control rule is incomplete")

    notes = NOTES.read_text(encoding="utf-8")
    required_note_sections = [
        "## Version identity",
        "## Database and schema",
        "## Functional release scope",
        "## Acceptance state",
        "## Known limitations",
        "## Deferred decisions",
        "## Security and compliance notes",
        "## Backup and restore prerequisite",
        "## Release Candidate freeze rule",
    ]
    for section in required_note_sections:
        if section not in notes:
            fail(f"release notes missing section: {section}")

    print(
        "release-manifest: PASS "
        f"(app {data['application_version']}; API {data['api_version']}; "
        f"schema {database['expected_schema_version']}; "
        f"{len(limitations)} limitations; RC frozen; owner UAT accepted)"
    )

if __name__ == "__main__":
    main()
