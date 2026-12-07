from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MATRIX = ROOT / "docs" / "testing" / "user-acceptance-matrix.json"
CI = ROOT / ".github" / "workflows" / "ci.yml"
EXPECTED_IDS = [f"UAT-{index:03d}" for index in range(1, 9)]

def fail(message: str) -> None:
    print(f"uat-readiness: {message}", file=sys.stderr)
    raise SystemExit(1)

def main() -> None:
    try:
        data = json.loads(MATRIX.read_text(encoding="utf-8"))
    except (FileNotFoundError, json.JSONDecodeError) as exc:
        fail(str(exc))

    if data.get("schema_version") != 1:
        fail("schema_version must be 1")
    criteria = data.get("criteria")
    if not isinstance(criteria, list):
        fail("criteria must be a list")
    ids = [item.get("id") for item in criteria if isinstance(item, dict)]
    if ids != EXPECTED_IDS:
        fail(f"criteria must be exactly {EXPECTED_IDS}; got {ids}")
    if data.get("human_acceptance_status") != "pending":
        fail("human_acceptance_status must remain 'pending' until a real UAT sign-off record exists")

    ci_text = CI.read_text(encoding="utf-8")
    for criterion in criteria:
        cid = criterion["id"]
        if criterion.get("human_observation_required") is not True:
            fail(f"{cid}: human_observation_required must be true")
        evidence = criterion.get("evidence")
        if not isinstance(evidence, list) or not evidence:
            fail(f"{cid}: evidence is required")

        for item in evidence:
            kind = item.get("kind")
            rel = item.get("file")
            if not isinstance(rel, str) or not rel:
                fail(f"{cid}: evidence file is required")
            path = ROOT / rel
            if not path.is_file():
                fail(f"{cid}: missing evidence file {rel}")
            text = path.read_text(encoding="utf-8")

            if kind == "test":
                project = item.get("project")
                test = item.get("test")
                if not isinstance(project, str) or not (ROOT / project).is_file():
                    fail(f"{cid}: missing test project {project}")
                if project not in ci_text:
                    fail(f"{cid}: test project {project} is not executed by ci.yml")
                if not isinstance(test, str) or re.search(rf"\b(?:Task(?:<[^>]+>)?|void)\s+{re.escape(test)}\s*\(", text) is None:
                    fail(f"{cid}: test method {test!r} not found in {rel}")
            elif kind == "source":
                for token in item.get("contains", []):
                    if token not in text:
                        fail(f"{cid}: expected source token {token!r} missing from {rel}")
                for token in item.get("excludes", []):
                    if token in text:
                        fail(f"{cid}: forbidden source token {token!r} remains in {rel}")
            else:
                fail(f"{cid}: unsupported evidence kind {kind!r}")

    print(f"uat-readiness: PASS ({len(criteria)} criteria; human sign-off remains pending)")

if __name__ == "__main__":
    main()
