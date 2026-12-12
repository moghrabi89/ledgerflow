from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MATRIX_PATH = ROOT / "docs" / "testing" / "accounting-acceptance-matrix.json"
CI_PATH = ROOT / ".github" / "workflows" / "ci.yml"
EXPECTED_IDS = [f"ACCT-{index:03d}" for index in range(1, 25)]
ALLOWED_JOBS = {"build-test", "persistence-sql"}

def fail(message: str) -> None:
    print(f"acceptance-matrix: {message}", file=sys.stderr)
    raise SystemExit(1)

def load_matrix() -> dict[str, object]:
    try:
        return json.loads(MATRIX_PATH.read_text(encoding="utf-8"))
    except FileNotFoundError:
        fail(f"missing {MATRIX_PATH.relative_to(ROOT)}")
    except json.JSONDecodeError as exc:
        fail(f"invalid JSON: {exc}")
    raise AssertionError("unreachable")

def main() -> None:
    matrix = load_matrix()
    if matrix.get("schema_version") != 1:
        fail("schema_version must be 1")
    scenarios = matrix.get("scenarios")
    if not isinstance(scenarios, list):
        fail("scenarios must be a list")
    ids = [scenario.get("id") for scenario in scenarios if isinstance(scenario, dict)]
    if ids != EXPECTED_IDS:
        fail(f"scenario IDs/order must be exactly {EXPECTED_IDS}; got {ids}")
    ci_text = CI_PATH.read_text(encoding="utf-8")
    for scenario in scenarios:
        if not isinstance(scenario, dict):
            fail("each scenario must be an object")
        scenario_id = scenario["id"]
        if scenario.get("release_blocking") is not True:
            fail(f"{scenario_id}: release_blocking must be true")
        title = scenario.get("title")
        if not isinstance(title, str) or not title.strip():
            fail(f"{scenario_id}: title is required")
        evidence = scenario.get("evidence")
        if not isinstance(evidence, list) or not evidence:
            fail(f"{scenario_id}: at least one automated evidence item is required")
        for item in evidence:
            if not isinstance(item, dict):
                fail(f"{scenario_id}: evidence item must be an object")
            project_rel = item.get("project")
            source_rel = item.get("file")
            test_name = item.get("test")
            ci_job = item.get("ci_job")
            if not all(isinstance(value, str) and value for value in (project_rel, source_rel, test_name, ci_job)):
                fail(f"{scenario_id}: project/file/test/ci_job must be non-empty strings")
            if ci_job not in ALLOWED_JOBS:
                fail(f"{scenario_id}: unsupported ci_job {ci_job!r}")
            project_path = ROOT / project_rel
            source_path = ROOT / source_rel
            if not project_path.is_file():
                fail(f"{scenario_id}: missing project {project_rel}")
            if not source_path.is_file():
                fail(f"{scenario_id}: missing test source {source_rel}")
            if project_rel not in ci_text:
                fail(f"{scenario_id}: project {project_rel} is not executed by ci.yml")
            source_text = source_path.read_text(encoding="utf-8")
            method_pattern = re.compile(rf"\b(?:Task(?:<[^>]+>)?|void)\s+{re.escape(test_name)}\s*\(")
            if method_pattern.search(source_text) is None:
                fail(f"{scenario_id}: test method {test_name} not found in {source_rel}")
    print(f"acceptance-matrix: PASS ({len(scenarios)} release-blocking scenarios)")

if __name__ == "__main__":
    main()
