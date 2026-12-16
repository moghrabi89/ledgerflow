from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def replace_occurrence(text: str, search: str, replacement: str, occurrence: int) -> str:
    if occurrence < 1:
        raise ValueError("occurrence must be >= 1")
    starts = [match.start() for match in re.finditer(re.escape(search), text)]
    if len(starts) < occurrence:
        raise ValueError(
            f"mutation anchor occurrence {occurrence} missing; found {len(starts)} occurrence(s)"
        )
    start = starts[occurrence - 1]
    return text[:start] + replacement + text[start + len(search):]


def run_test(project: str, test_filter: str) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [
            "dotnet",
            "test",
            project,
            "--configuration",
            "Release",
            "--no-restore",
            "--filter",
            test_filter,
        ],
        cwd=ROOT,
        text=True,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        check=False,
    )


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--policy", required=True)
    parser.add_argument("--output", required=True)
    args = parser.parse_args()

    policy_path = ROOT / args.policy
    policy = json.loads(policy_path.read_text(encoding="utf-8"))
    mutations = policy.get("mutations", [])
    if not mutations:
        raise SystemExit("mutation-testing: policy contains no mutations")

    results: list[dict] = []
    invalid: list[str] = []
    survived: list[str] = []

    for mutation in mutations:
        mutation_id = mutation["id"]
        path = ROOT / mutation["path"]
        original = path.read_text(encoding="utf-8")
        try:
            mutated = replace_occurrence(
                original,
                mutation["search"],
                mutation["replace"],
                int(mutation.get("occurrence", 1)),
            )
            path.write_text(mutated, encoding="utf-8")

            completed = run_test(
                mutation["test_project"],
                mutation["test_filter"],
            )
            output = completed.stdout or ""
            compile_failed = (
                "Build FAILED." in output
                or re.search(r": error (?:CS|NETSDK|MSB)\d+", output) is not None
            )
            test_failed = (
                "Test run summary: Failed!" in output
                or re.search(r"\bFailed:\s*[1-9][0-9]*", output) is not None
            )

            if compile_failed:
                status = "invalid_compile_failure"
                invalid.append(mutation_id)
            elif completed.returncode == 0:
                status = "survived"
                survived.append(mutation_id)
            elif test_failed:
                status = "killed"
            else:
                status = "invalid_unclassified_failure"
                invalid.append(mutation_id)

            results.append(
                {
                    "id": mutation_id,
                    "status": status,
                    "return_code": completed.returncode,
                    "test_project": mutation["test_project"],
                    "test_filter": mutation["test_filter"],
                }
            )
            print(f"mutation-testing: {mutation_id} -> {status}")
        finally:
            path.write_text(original, encoding="utf-8")

    # Rebuild the restored production source so downstream steps cannot consume mutant binaries.
    rebuild = subprocess.run(
        ["dotnet", "build", "LedgerFlow.sln", "--configuration", "Release", "--no-restore"],
        cwd=ROOT,
        text=True,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        check=False,
    )
    if rebuild.returncode != 0:
        print(rebuild.stdout)
        raise SystemExit("mutation-testing: restored-source rebuild failed")

    total = len(results)
    killed = sum(item["status"] == "killed" for item in results)
    score = round(killed * 100.0 / total, 4)
    summary = {
        "schema_version": 1,
        "total_mutants": total,
        "killed_mutants": killed,
        "mutation_score_percent": score,
        "minimum_required_percent": float(policy["minimum_mutation_score_percent"]),
        "invalid_mutants": invalid,
        "survived_mutants": survived,
        "results": results,
    }

    output_path = ROOT / args.output
    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")

    if invalid or survived or score + 1e-9 < float(policy["minimum_mutation_score_percent"]):
        print(json.dumps(summary, indent=2))
        raise SystemExit("mutation-testing: FAILED")

    print(f"mutation-testing: PASS ({killed}/{total} killed; score={score:.4f}%)")


if __name__ == "__main__":
    main()
