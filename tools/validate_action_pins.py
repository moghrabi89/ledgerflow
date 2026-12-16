from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
WORKFLOWS = ROOT / ".github" / "workflows"
USES = re.compile(r"^\s*uses:\s*([^\s#]+)", re.MULTILINE)
FULL_SHA = re.compile(r"^[0-9a-fA-F]{40}$")

errors: list[str] = []
checked = 0

for workflow in sorted([*WORKFLOWS.glob("*.yml"), *WORKFLOWS.glob("*.yaml")]):
    text = workflow.read_text(encoding="utf-8")
    for match in USES.finditer(text):
        reference = match.group(1)
        if reference.startswith("./") or reference.startswith("docker://"):
            continue
        checked += 1
        if "@" not in reference:
            errors.append(f"{workflow.relative_to(ROOT)}: action reference has no revision: {reference}")
            continue
        action, revision = reference.rsplit("@", 1)
        if not action or not FULL_SHA.fullmatch(revision):
            errors.append(
                f"{workflow.relative_to(ROOT)}: third-party action must be pinned to a full 40-character commit SHA: {reference}"
            )

if checked == 0:
    errors.append("No third-party GitHub Actions references were found.")

if errors:
    print("action-pin-validation: FAILED")
    for error in errors:
        print(f" - {error}")
    sys.exit(1)

print(f"action-pin-validation: PASS ({checked} references)")
