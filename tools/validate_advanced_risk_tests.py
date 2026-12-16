from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
POLICY = ROOT / "docs" / "testing" / "advanced-risk-test-policy.json"
CI = ROOT / ".github" / "workflows" / "ci.yml"


def fail(errors: list[str]) -> None:
    print("advanced-risk-validation: FAILED")
    for error in errors:
        print(f" - {error}")
    raise SystemExit(1)


def main() -> None:
    policy = json.loads(POLICY.read_text(encoding="utf-8"))
    ci_text = CI.read_text(encoding="utf-8")
    errors: list[str] = []

    required_tests = policy.get("required_tests", [])
    if not required_tests:
        errors.append("Policy must declare required_tests.")

    categories: set[str] = set()
    for item in required_tests:
        category = item.get("category")
        rel_file = item.get("file")
        test_name = item.get("test")
        ci_job = item.get("ci_job")

        if not all([category, rel_file, test_name, ci_job]):
            errors.append(f"Incomplete required test entry: {item!r}")
            continue

        categories.add(category)
        path = ROOT / rel_file
        if not path.is_file():
            errors.append(f"Missing required risk-test file: {rel_file}")
            continue

        source = path.read_text(encoding="utf-8")
        declaration = re.compile(
            rf"\b(?:Task|void)\s+{re.escape(test_name)}\s*\(",
            re.MULTILINE,
        )
        if not declaration.search(source):
            errors.append(f"Missing required risk test {test_name} in {rel_file}")

        if f"name: {ci_job}" not in ci_text:
            errors.append(f"CI job {ci_job} is not declared in ci.yml")

    for project in policy.get("required_ci_projects", []):
        if project not in ci_text:
            errors.append(f"Required risk-test project is not executed by ci.yml: {project}")

    required_families = {
        "property-journal",
        "property-voucher",
        "property-idempotency",
        "api-fuzz",
        "concurrency-journal",
        "concurrency-voucher",
        "fault-journal",
        "fault-voucher",
    }
    missing_families = sorted(required_families - categories)
    if missing_families:
        errors.append(
            "Policy is missing advanced-risk families: " + ", ".join(missing_families)
        )

    if errors:
        fail(errors)

    print(
        "advanced-risk-validation: PASS "
        f"({len(required_tests)} tests; {len(categories)} risk families)"
    )


if __name__ == "__main__":
    main()
