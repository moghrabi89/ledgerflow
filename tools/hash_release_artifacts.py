from __future__ import annotations

import argparse
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "docs" / "release" / "release-manifest.json"
GIT_SHA = re.compile(r"^[0-9a-fA-F]{40}$")


def fail(message: str) -> None:
    raise SystemExit(f"release-artifact-provenance: {message}")


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def inventory(label: str, root: Path, required_file: str) -> dict:
    if not root.is_dir():
        fail(f"{label} artifact directory is missing: {root}")
    files = sorted(path for path in root.rglob("*") if path.is_file())
    if not files:
        fail(f"{label} artifact directory is empty")
    if not (root / required_file).is_file():
        fail(f"{label} artifact is missing required file: {required_file}")

    entries = []
    aggregate = hashlib.sha256()
    for path in files:
        relative = path.relative_to(root).as_posix()
        file_hash = sha256_file(path)
        size = path.stat().st_size
        entries.append({"path": relative, "size": size, "sha256": file_hash})
        aggregate.update(f"{relative}\0{size}\0{file_hash}\n".encode("utf-8"))

    return {
        "root": root.relative_to(ROOT).as_posix(),
        "file_count": len(entries),
        "sha256": aggregate.hexdigest(),
        "files": entries,
    }


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--api-root", required=True)
    parser.add_argument("--desktop-root", required=True)
    parser.add_argument("--git-sha", required=True)
    parser.add_argument("--output", required=True)
    args = parser.parse_args()

    if not GIT_SHA.fullmatch(args.git_sha):
        fail("git SHA must be exactly 40 hexadecimal characters")

    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    api = inventory("api", ROOT / args.api_root, "LedgerFlow.Api.dll")
    desktop = inventory("desktop", ROOT / args.desktop_root, "LedgerFlow.Desktop.dll")

    bundle = hashlib.sha256()
    for label, artifact in (("api", api), ("desktop", desktop)):
        bundle.update(
            f"{label}\0{artifact['file_count']}\0{artifact['sha256']}\n".encode("utf-8")
        )

    evidence = {
        "schema_version": 1,
        "product": "LedgerFlow",
        "git_sha": args.git_sha.lower(),
        "application_version": manifest["application_version"],
        "api_version": manifest["api_version"],
        "schema_version_id": manifest["database"]["expected_schema_version"],
        "build_configuration": "Release",
        "artifacts": {"api": api, "desktop": desktop},
        "bundle_sha256": bundle.hexdigest(),
        "evidence_boundary": {
            "hashes_cover_ci_published_files": True,
            "hashes_do_not_prove_target_machine_installation": True,
        },
    }

    output = ROOT / args.output
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    print(
        "release-artifact-provenance: PASS "
        f"(api_files={api['file_count']}; desktop_files={desktop['file_count']}; "
        f"bundle_sha256={evidence['bundle_sha256']})"
    )


if __name__ == "__main__":
    main()
