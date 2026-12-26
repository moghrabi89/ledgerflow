from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

METRICS = ("overall_line", "overall_branch", "critical_line", "critical_branch")


def fail(message: str) -> None:
    raise SystemExit(f"coverage-validation: {message}")


def normalize(filename: str) -> str:
    return filename.replace("\\", "/").lstrip("./")


def is_under_src(filename: str) -> bool:
    value = "/" + normalize(filename)
    if "/src/" not in value:
        return False
    if "/obj/" in value:
        return False
    if value.endswith(".Designer.cs") or value.endswith("ModelSnapshot.cs"):
        return False
    return True


def module_is_critical(filename: str, modules: list[str]) -> bool:
    value = "/" + normalize(filename)
    return any(f"/src/{module}/" in value for module in modules)


def percent(covered: int, total: int) -> float:
    if total <= 0:
        return 100.0
    return round(covered * 100.0 / total, 4)


def main() -> None:
    if len(sys.argv) != 4:
        fail("usage: validate_coverage.py <cobertura.xml> <policy.json> <summary.json>")

    coverage_path = Path(sys.argv[1])
    policy_path = Path(sys.argv[2])
    summary_path = Path(sys.argv[3])

    if not coverage_path.is_file():
        fail(f"coverage report missing: {coverage_path}")
    if not policy_path.is_file():
        fail(f"coverage policy missing: {policy_path}")

    policy = json.loads(policy_path.read_text(encoding="utf-8"))
    critical_modules = policy.get("critical_modules", [])
    if not critical_modules:
        fail("coverage policy must declare at least one critical module")

    try:
        root = ET.parse(coverage_path).getroot()
    except ET.ParseError as exc:
        fail(f"invalid Cobertura XML: {exc}")

    line_hits: dict[tuple[str, int], bool] = {}
    branch_hits: dict[tuple[str, int], tuple[int, int]] = {}
    critical_line_keys: set[tuple[str, int]] = set()
    critical_branch_keys: set[tuple[str, int]] = set()

    condition_pattern = re.compile(r"\((\d+)\s*/\s*(\d+)\)")

    for class_node in root.findall(".//class"):
        filename = normalize(class_node.attrib.get("filename", ""))
        if not filename or not is_under_src(filename):
            continue

        critical = module_is_critical(filename, critical_modules)
        for line in class_node.findall("./lines/line"):
            try:
                number = int(line.attrib["number"])
                hits = int(line.attrib.get("hits", "0"))
            except (KeyError, ValueError):
                continue

            key = (filename, number)
            line_hits[key] = line_hits.get(key, False) or hits > 0
            if critical:
                critical_line_keys.add(key)

            if line.attrib.get("branch", "false").lower() == "true":
                match = condition_pattern.search(line.attrib.get("condition-coverage", ""))
                if match:
                    covered, total = int(match.group(1)), int(match.group(2))
                    previous = branch_hits.get(key)
                    if previous is None or total > previous[1] or (total == previous[1] and covered > previous[0]):
                        branch_hits[key] = (covered, total)
                    if critical:
                        critical_branch_keys.add(key)

    if not line_hits:
        fail("Cobertura report contained no source lines under src/")
    if not critical_line_keys:
        fail("Cobertura report contained no lines for declared critical modules")

    overall_line_covered = sum(1 for hit in line_hits.values() if hit)
    overall_line_total = len(line_hits)
    critical_line_covered = sum(1 for key in critical_line_keys if line_hits.get(key, False))
    critical_line_total = len(critical_line_keys)

    overall_branch_covered = sum(covered for covered, _ in branch_hits.values())
    overall_branch_total = sum(total for _, total in branch_hits.values())
    critical_branch_covered = sum(branch_hits[key][0] for key in critical_branch_keys if key in branch_hits)
    critical_branch_total = sum(branch_hits[key][1] for key in critical_branch_keys if key in branch_hits)

    measured = {
        "overall_line": percent(overall_line_covered, overall_line_total),
        "overall_branch": percent(overall_branch_covered, overall_branch_total),
        "critical_line": percent(critical_line_covered, critical_line_total),
        "critical_branch": percent(critical_branch_covered, critical_branch_total),
    }
    counts = {
        "overall_lines": {"covered": overall_line_covered, "total": overall_line_total},
        "overall_branches": {"covered": overall_branch_covered, "total": overall_branch_total},
        "critical_lines": {"covered": critical_line_covered, "total": critical_line_total},
        "critical_branches": {"covered": critical_branch_covered, "total": critical_branch_total},
    }

    summary = {
        "schema_version": 1,
        "measurement": measured,
        "counts": counts,
        "critical_modules": critical_modules,
        "recommended_targets": policy.get("recommended_targets", {}),
        "enforcement": policy.get("enforcement", {}),
    }
    summary_path.parent.mkdir(parents=True, exist_ok=True)
    summary_path.write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")

    print(
        "coverage-validation: MEASURED "
        + " ".join(f"{metric}={measured[metric]:.4f}%" for metric in METRICS)
    )

    enforcement = policy.get("enforcement", {})
    if not enforcement.get("enabled", False):
        print("coverage-validation: MEASUREMENT-ONLY (threshold enforcement intentionally disabled for baseline capture)")
        return

    minimums = enforcement.get("minimums", {})
    missing = [metric for metric in METRICS if metric not in minimums]
    if missing:
        fail("enabled enforcement is missing minimums: " + ", ".join(missing))

    failures = [
        f"{metric} {measured[metric]:.4f}% < {float(minimums[metric]):.4f}%"
        for metric in METRICS
        if measured[metric] + 1e-9 < float(minimums[metric])
    ]
    if failures:
        print("coverage-validation: FAILED")
        for item in failures:
            print(f" - {item}")
        sys.exit(1)

    print("coverage-validation: PASS (all enforced minimums satisfied)")


if __name__ == "__main__":
    main()
