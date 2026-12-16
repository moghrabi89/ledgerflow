from __future__ import annotations

import json
import sys
from pathlib import Path

if len(sys.argv) != 2:
    raise SystemExit("usage: validate_openapi.py <openapi-json>")

path = Path(sys.argv[1])
document = json.loads(path.read_text(encoding="utf-8"))

errors: list[str] = []
if document.get("openapi") != "3.2.0":
    errors.append(f"Expected OpenAPI 3.2.0, got {document.get('openapi')!r}")

paths = document.get("paths", {})
for required in ("/health/live", "/health/ready", "/api/v1/system/version"):
    if required not in paths:
        errors.append(f"Missing OpenAPI path: {required}")

if errors:
    print("OpenAPI validation FAILED")
    for error in errors:
        print(f" - {error}")
    raise SystemExit(1)

print("OpenAPI validation PASSED")
