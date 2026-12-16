from __future__ import annotations

import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CI = (ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8")
PROPS = (ROOT / "Directory.Build.props").read_text(encoding="utf-8")


def require(pattern: str, description: str, errors: list[str]) -> None:
    if re.search(pattern, CI, re.MULTILINE) is None:
        errors.append(description)


def main() -> None:
    errors: list[str] = []

    require(
        r"^\s{2}deployment-rehearsal:\s*$",
        "deployment-rehearsal job is missing",
        errors,
    )
    require(
        r"^\s{4}needs:\s*\[build-test, persistence-sql\]\s*$",
        "deployment-rehearsal must require build-test and persistence-sql",
        errors,
    )
    for command in (
        "python tools/validate_deployment_rehearsal.py",
        "python tools/validate_frontend_quality.py",
        "python tools/validate_release_gate_topology.py",
        "python tools/validate_advanced_risk_tests.py",
        "python tools/validate_coverage.py",
        "python tools/run_targeted_mutation_tests.py",
        "python tools/validate_performance_regression.py",
        "python tools/validate_sbom.py",
    ):
        if command not in CI:
            errors.append(f"required release gate command missing from ci.yml: {command}")

    if "NU1903" not in PROPS or "NU1904" not in PROPS:
        errors.append("High/Critical NuGet advisory codes must remain warnings-as-errors")
    if "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>" not in PROPS:
        errors.append("application build warnings must remain errors")

    if errors:
        print("release-gate-topology: FAILED")
        for error in errors:
            print(f" - {error}")
        raise SystemExit(1)

    print(
        "release-gate-topology: PASS "
        "(deployment-rehearsal depends on build-test+persistence-sql; "
        "quality/security gates registered)"
    )


if __name__ == "__main__":
    main()
