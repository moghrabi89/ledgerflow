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

EXPECTED_MIGRATIONS = [
    "20261206102910_InitialLedgerSchema",
    "20261206110000_AddPersistenceIntegrityGuards",
]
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
    if data.get("release_status") != "release_notes_complete_rc_freeze_pending":
        fail("release status must remain pre-freeze until the RC freeze gate")
    if data.get("release_candidate_commit_sha") is not None:
        fail("release_candidate_commit_sha must remain null until the RC freeze gate")
    if data.get("release_candidate_commit_bound_at_freeze") is not True:
        fail("RC commit binding policy changed")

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

    database = data.get("database", {})
    if database.get("migrations") != EXPECTED_MIGRATIONS:
        fail("migration list changed or is incomplete")
    if database.get("expected_schema_version") != EXPECTED_MIGRATIONS[-1]:
        fail("expected schema version must equal the latest migration")

    migration_files = {p.name for p in MIGRATIONS.glob("*.cs")}
    for migration in EXPECTED_MIGRATIONS:
        if not any(migration in name for name in migration_files):
            fail(f"migration file missing for {migration}")

    if database.get("database_collation") != "Arabic_100_CI_AS_SC_UTF8":
        fail("database collation changed")
    if database.get("invariant_code_collation") != "Latin1_General_100_BIN2":
        fail("invariant-code collation changed")

    acceptance = data.get("acceptance", {})
    if acceptance.get("accounting_acceptance") != "passed_20_release_blocking_scenarios":
        fail("accounting acceptance status is incomplete")
    if acceptance.get("professional_review") != "completed_owner_attested":
        fail("professional review status is incomplete")
    if acceptance.get("human_uat") != "pending_human_signoff":
        fail("human UAT must remain pending until actual freeze acceptance")
    if acceptance.get("rc_freeze") != "pending":
        fail("RC freeze must remain pending in the release-notes batch")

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
        "maker_checker_workflow",
        "binary_attachment_storage",
        "sales_purchase_invoicing_and_national_e_invoicing_runtime_integration",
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
        f"{len(limitations)} limitations; RC freeze pending)"
    )

if __name__ == "__main__":
    main()
