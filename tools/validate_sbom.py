from __future__ import annotations

import json
import re
import sys
from pathlib import Path

SHA = re.compile(r"^[0-9a-fA-F]{40}$")


def main() -> None:
    if len(sys.argv) != 3:
        raise SystemExit("usage: validate_sbom.py <sbom.json> <git-sha>")

    path = Path(sys.argv[1])
    expected_sha = sys.argv[2].lower()
    if not SHA.fullmatch(expected_sha):
        raise SystemExit("sbom-validation: expected git SHA is invalid")

    sbom = json.loads(path.read_text(encoding="utf-8"))
    errors: list[str] = []
    if sbom.get("bomFormat") != "CycloneDX":
        errors.append("bomFormat must be CycloneDX")
    if sbom.get("specVersion") != "1.6":
        errors.append("specVersion must be 1.6")

    metadata = sbom.get("metadata", {})
    component = metadata.get("component", {})
    if component.get("name") != "LedgerFlow":
        errors.append("metadata.component.name must be LedgerFlow")

    properties = {
        item.get("name"): item.get("value")
        for item in component.get("properties", [])
        if isinstance(item, dict)
    }
    if properties.get("ledgerflow:git-sha") != expected_sha:
        errors.append("SBOM git SHA does not match the candidate SHA")

    components = sbom.get("components", [])
    if len(components) < 5:
        errors.append("SBOM must contain resolved dependency components")

    identities: set[tuple[str, str]] = set()
    for item in components:
        name = item.get("name")
        version = item.get("version")
        purl = item.get("purl")
        if not name or not version or not purl:
            errors.append(f"incomplete component: {item!r}")
            continue
        identity = (name.lower(), version)
        if identity in identities:
            errors.append(f"duplicate component identity: {name}@{version}")
        identities.add(identity)
        if not str(purl).startswith("pkg:nuget/"):
            errors.append(f"unexpected package URL for {name}@{version}: {purl}")

    if errors:
        print("sbom-validation: FAILED")
        for error in errors:
            print(f" - {error}")
        raise SystemExit(1)

    print(f"sbom-validation: PASS ({len(components)} components; git_sha={expected_sha})")


if __name__ == "__main__":
    main()
