from __future__ import annotations

import json
import sys
from pathlib import Path


def fail(errors: list[str]) -> None:
    print("performance-regression: FAILED")
    for error in errors:
        print(f" - {error}")
    raise SystemExit(1)


def validate_contract(actual: dict, expected: dict, mapping: dict[str, str], label: str, errors: list[str]) -> None:
    for policy_key, evidence_key in mapping.items():
        expected_value = expected[policy_key]
        actual_value = actual.get(evidence_key)
        if actual_value != expected_value:
            errors.append(
                f"{label} workload drift: {evidence_key}={actual_value!r}; expected {expected_value!r}"
            )


def validate_measurements(
    actual: list[dict],
    baselines: dict[str, int],
    multiplier: float,
    label: str,
    errors: list[str],
) -> list[dict]:
    by_name = {item.get("Name"): item for item in actual}
    summary: list[dict] = []
    for name, baseline in baselines.items():
        item = by_name.get(name)
        if item is None:
            errors.append(f"{label} measurement missing: {name}")
            continue
        median = int(item.get("MedianMicroseconds", -1))
        limit = int(round(baseline * multiplier))
        passed = 0 <= median <= limit
        if not passed:
            errors.append(
                f"{label} {name} median regression: {median}us > {limit}us "
                f"(baseline={baseline}us; multiplier={multiplier})"
            )
        summary.append(
            {
                "name": name,
                "median_microseconds": median,
                "baseline_microseconds": baseline,
                "limit_microseconds": limit,
                "passed": passed,
            }
        )
    return summary


def main() -> None:
    if len(sys.argv) != 5:
        raise SystemExit(
            "usage: validate_performance_regression.py "
            "<report.json> <system.json> <policy.json> <summary.json>"
        )

    report = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
    system = json.loads(Path(sys.argv[2]).read_text(encoding="utf-8"))
    policy = json.loads(Path(sys.argv[3]).read_text(encoding="utf-8"))
    errors: list[str] = []

    validate_contract(
        report,
        policy["workload_contract"]["report"],
        {
            "journal_count": "JournalCount",
            "journal_line_count": "JournalLineCount",
            "party_count": "PartyCount",
            "measurement_iterations": "MeasurementIterations",
        },
        "report",
        errors,
    )
    validate_contract(
        system,
        policy["workload_contract"]["system"],
        {
            "journal_count": "JournalCount",
            "journal_line_count": "JournalLineCount",
            "baseline_party_count": "BaselinePartyCount",
            "lookup_entity_count": "LookupEntityCount",
            "measurement_iterations": "MeasurementIterations",
            "concurrent_read_client_count": "ConcurrentReadClientCount",
            "concurrent_financial_write_count": "ConcurrentFinancialWriteCount",
        },
        "system",
        errors,
    )

    multiplier = float(policy["regression_multiplier"])
    report_summary = validate_measurements(
        report.get("Measurements", []),
        policy["report_median_microseconds"],
        multiplier,
        "report",
        errors,
    )
    system_summary = validate_measurements(
        system.get("Measurements", []),
        policy["system_median_microseconds"],
        multiplier,
        "system",
        errors,
    )

    concurrent = system.get("ConcurrentActivity", {})
    wall_policy = policy["concurrent_wall_microseconds"]
    wall = int(concurrent.get("WallMicroseconds", -1))
    wall_limit = int(round(int(wall_policy["baseline"]) * float(wall_policy["multiplier"])))
    if wall < 0 or wall > wall_limit:
        errors.append(
            f"concurrent wall regression: {wall}us > {wall_limit}us "
            f"(baseline={wall_policy['baseline']}us)"
        )

    hard = policy["hard_failures"]
    for policy_key, evidence_key in (
        ("deadlock_victim_count", "DeadlockVictimCount"),
        ("timeout_failure_count", "TimeoutFailureCount"),
    ):
        actual = int(concurrent.get(evidence_key, -1))
        expected = int(hard[policy_key])
        if actual != expected:
            errors.append(f"{evidence_key}={actual}; required {expected}")

    summary = {
        "schema_version": 1,
        "policy_baseline_source": policy["baseline_source"],
        "regression_multiplier": multiplier,
        "report": report_summary,
        "system": system_summary,
        "concurrent_wall": {
            "actual_microseconds": wall,
            "baseline_microseconds": int(wall_policy["baseline"]),
            "limit_microseconds": wall_limit,
            "passed": 0 <= wall <= wall_limit,
        },
        "deadlock_victim_count": concurrent.get("DeadlockVictimCount"),
        "timeout_failure_count": concurrent.get("TimeoutFailureCount"),
        "passed": not errors,
    }
    output = Path(sys.argv[4])
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")

    if errors:
        fail(errors)

    print(
        "performance-regression: PASS "
        f"(report={len(report_summary)}; system={len(system_summary)}; "
        f"concurrent_wall={wall}us/{wall_limit}us)"
    )


if __name__ == "__main__":
    main()
