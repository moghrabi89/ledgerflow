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

info = document.get("info")
if not isinstance(info, dict):
    errors.append("Missing OpenAPI info object")
else:
    if not isinstance(info.get("title"), str) or not info["title"].strip():
        errors.append("OpenAPI info.title must be non-empty")
    if not isinstance(info.get("version"), str) or not info["version"].strip():
        errors.append("OpenAPI info.version must be non-empty")

components = document.get("components")
if not isinstance(components, dict):
    errors.append("Missing OpenAPI components object")
else:
    security_schemes = components.get("securitySchemes")
    if not isinstance(security_schemes, dict):
        errors.append("Missing OpenAPI components.securitySchemes object")
    else:
        for scheme in ("Bearer", "IntegrationWebhook"):
            if scheme not in security_schemes:
                errors.append(f"Missing OpenAPI security scheme: {scheme}")

    schemas = components.get("schemas")
    if not isinstance(schemas, dict) or not schemas:
        errors.append("OpenAPI components.schemas must be non-empty")

paths = document.get("paths")
if not isinstance(paths, dict):
    errors.append("Missing OpenAPI paths object")
else:
    if len(paths) < 100:
        errors.append(f"Expected at least 100 OpenAPI paths, got {len(paths)}")
    for required in ("/health/live", "/health/ready", "/api/v1/system/version"):
        if required not in paths:
            errors.append(f"Missing OpenAPI path: {required}")

if errors:
    print("OpenAPI validation FAILED")
    for error in errors:
        print(f" - {error}")
    raise SystemExit(1)

print("OpenAPI validation PASSED")
