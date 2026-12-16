from __future__ import annotations

import argparse
import json
import re
import uuid
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import quote

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "docs" / "release" / "release-manifest.json"
SHA = re.compile(r"^[0-9a-fA-F]{40}$")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--dependency-graph", required=True)
    parser.add_argument("--git-sha", required=True)
    parser.add_argument("--output", required=True)
    args = parser.parse_args()

    if not SHA.fullmatch(args.git_sha):
        raise SystemExit("sbom-generation: git SHA must be 40 hexadecimal characters")

    dependency_graph = json.loads((ROOT / args.dependency_graph).read_text(encoding="utf-8-sig"))
    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))

    packages: dict[tuple[str, str], dict] = {}
    projects = dependency_graph.get("projects") or dependency_graph.get("Projects") or []
    for project in projects:
        frameworks = project.get("frameworks") or project.get("Frameworks") or []
        for framework in frameworks:
            for key in ("topLevelPackages", "transitivePackages", "TopLevelPackages", "TransitivePackages"):
                for package in framework.get(key, []) or []:
                    name = package.get("id") or package.get("Id")
                    version = (
                        package.get("resolvedVersion")
                        or package.get("ResolvedVersion")
                        or package.get("version")
                        or package.get("Version")
                    )
                    if not name or not version:
                        continue
                    packages[(name, version)] = {
                        "type": "library",
                        "name": name,
                        "version": version,
                        "purl": f"pkg:nuget/{quote(name, safe='')}@{quote(version, safe='')}",
                    }

    if not packages:
        raise SystemExit("sbom-generation: resolved NuGet dependency graph contained no packages")

    git_sha = args.git_sha.lower()
    serial = uuid.uuid5(
        uuid.NAMESPACE_URL,
        f"ledgerflow:{git_sha}:{manifest['application_version']}",
    )
    sbom = {
        "bomFormat": "CycloneDX",
        "specVersion": "1.6",
        "serialNumber": f"urn:uuid:{serial}",
        "version": 1,
        "metadata": {
            "timestamp": datetime.now(timezone.utc).isoformat().replace("+00:00", "Z"),
            "tools": {
                "components": [
                    {
                        "type": "application",
                        "name": "LedgerFlow repository SBOM generator",
                        "version": "1",
                    }
                ]
            },
            "component": {
                "type": "application",
                "name": "LedgerFlow",
                "version": manifest["application_version"],
                "bom-ref": f"pkg:generic/LedgerFlow@{manifest['application_version']}?commit={git_sha}",
                "properties": [
                    {"name": "ledgerflow:git-sha", "value": git_sha},
                    {"name": "ledgerflow:api-version", "value": manifest["api_version"]},
                    {
                        "name": "ledgerflow:schema-version",
                        "value": manifest["database"]["expected_schema_version"],
                    },
                ],
            },
        },
        "components": sorted(packages.values(), key=lambda item: (item["name"].lower(), item["version"])),
    }

    output = ROOT / args.output
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(sbom, indent=2) + "\n", encoding="utf-8")
    print(f"sbom-generation: PASS (components={len(sbom['components'])}; git_sha={git_sha})")


if __name__ == "__main__":
    main()
