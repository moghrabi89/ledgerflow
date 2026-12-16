from __future__ import annotations

import subprocess
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[1]
projects = list((root / "src").rglob("*.csproj")) + list((root / "tests").rglob("*.csproj"))
locks = list((root / "src").rglob("packages.lock.json")) + list((root / "tests").rglob("packages.lock.json"))

errors: list[str] = []
if len(projects) != 13:
    errors.append(f"Expected 13 project files, found {len(projects)}")
if len(locks) != len(projects):
    errors.append(f"Expected {len(projects)} package lock files, found {len(locks)}")

for project in projects:
    lock = project.parent / "packages.lock.json"
    if not lock.is_file():
        errors.append(f"Missing lock file: {lock.relative_to(root)}")

status = subprocess.run(
    ["git", "status", "--porcelain", "--", "src", "tests"],
    cwd=root,
    capture_output=True,
    text=True,
    check=True,
).stdout

lock_changes = [line for line in status.splitlines() if "packages.lock.json" in line]
if lock_changes:
    errors.append("Package lock files are modified or untracked after restore:")
    errors.extend(f"  {line}" for line in lock_changes)

if errors:
    print("Lock-file validation FAILED")
    for error in errors:
        print(f" - {error}")
    sys.exit(1)

print(f"Lock-file validation PASSED ({len(locks)} lock files)")
