from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
POLICY = ROOT / "docs" / "testing" / "github-action-runtime-policy.json"
WORKFLOWS = [
    ROOT / ".github" / "workflows" / "ci.yml",
    ROOT / ".github" / "workflows" / "governance.yml",
]
USES = re.compile(r"uses:\s*([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)@([0-9a-f]{40})")


def main() -> None:
    policy = json.loads(POLICY.read_text(encoding="utf-8"))
    expected = {
        name: details["sha"]
        for name, details in policy["actions"].items()
    }
    observed: dict[str, set[str]] = {}
    errors: list[str] = []

    for workflow in WORKFLOWS:
        text = workflow.read_text(encoding="utf-8")
        for name, sha in USES.findall(text):
            observed.setdefault(name, set()).add(sha)
            if name in expected and sha != expected[name]:
                errors.append(
                    f"{workflow.relative_to(ROOT)} uses unreviewed {name} SHA {sha}; "
                    f"expected {expected[name]}"
                )

    for name, sha in expected.items():
        values = observed.get(name, set())
        if values != {sha}:
            errors.append(f"{name} reviewed SHA is not consistently present: {sorted(values)}")

    unexpected = sorted(set(observed) - set(expected))
    if unexpected:
        errors.append(
            "third-party actions are not registered in runtime policy: "
            + ", ".join(unexpected)
        )

    if errors:
        print("action-runtime-validation: FAILED")
        for error in errors:
            print(f" - {error}")
        raise SystemExit(1)

    print(
        "action-runtime-validation: PASS "
        f"({len(expected)} reviewed actions; runtime=node24)"
    )


if __name__ == "__main__":
    main()
