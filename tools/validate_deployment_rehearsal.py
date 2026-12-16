from __future__ import annotations

import argparse
import json
import re
from pathlib import Path

REQUIRED_ZERO = {
    "trial_balance_difference",
    "ar_reconciliation_difference",
    "ap_reconciliation_difference",
}
REQUIRED_TEXT = {
    "backup_verification",
    "migration_result",
    "integrity_diagnostics",
    "health_readiness",
    "desktop_compatibility",
    "login_authorization_smoke",
    "controlled_posting_smoke_or_not_applicable_reason",
    "audit_verification",
    "backup_schedule_verification",
    "application_release_record",
    "rollback_evidence",
}


def fail(message: str) -> None:
    raise SystemExit(f"deployment-rehearsal-validation: {message}")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("path")
    args = parser.parse_args()

    path = Path(args.path)
    try:
        evidence = json.loads(path.read_text(encoding="utf-8"))
    except (FileNotFoundError, json.JSONDecodeError) as exc:
        fail(str(exc))

    if evidence.get("schema_version") != 1:
        fail("schema_version must be 1")
    if evidence.get("product") != "LedgerFlow":
        fail("product identity changed")
    if evidence.get("rehearsal_status") != "passed":
        fail("rehearsal_status is not passed")
    if not re.fullmatch(r"[0-9a-f]{40}", evidence.get("git_sha", "")):
        fail("git_sha is missing or invalid")
    if not re.fullmatch(r"[0-9a-f]{64}", evidence.get("artifact_sha256", "")):
        fail("artifact_sha256 is missing or invalid")
    if evidence.get("production_deployment_claim") is not False:
        fail("repository rehearsal must not claim production deployment")

    for field in REQUIRED_ZERO:
        if evidence.get(field) != "0.000":
            fail(f"{field} must be exactly 0.000")

    for field in REQUIRED_TEXT:
        value = evidence.get(field)
        if not isinstance(value, str) or not value:
            fail(f"{field} is missing")

    limitations = evidence.get("environment_limitations")
    if not isinstance(limitations, list) or len(limitations) < 7:
        fail("environment limitations are incomplete")

    print(
        "deployment-rehearsal-validation: PASS "
        f"(git_sha={evidence['git_sha']}; artifact_sha256={evidence['artifact_sha256']})"
    )


if __name__ == "__main__":
    main()
