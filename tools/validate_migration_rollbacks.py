from __future__ import annotations

import argparse
import re
import subprocess
import sys
from pathlib import Path

from validate_migrations import (
    ROOT,
    discover_migrations,
    load_guardrails,
    pattern_to_regex,
    resolve_path,
    validate_guardrails_schema,
)

INFRA_PROJECT = "src/LedgerFlow.Infrastructure/LedgerFlow.Infrastructure.csproj"
DB_CONTEXT = "LedgerFlowDbContext"
ALLOWED_CONFIGURATIONS = {"Debug", "Release"}
DROP_TABLE_LINE_RE = re.compile(r"\bDROP\s+TABLE\b", re.IGNORECASE)


def fail(message: str) -> None:
    print(f"migration-rollbacks: FAILED - {message}", file=sys.stderr)
    raise SystemExit(1)


def generate_rollback_sql(
    migration_id: str,
    rollback_to: str,
    output_path: Path,
    configuration: str,
    no_build: bool,
) -> None:
    if configuration not in ALLOWED_CONFIGURATIONS:
        fail(f"unsupported build configuration: {configuration!r}")

    output_path.parent.mkdir(parents=True, exist_ok=True)
    command = [
        "dotnet",
        "ef",
        "migrations",
        "script",
        migration_id,
        rollback_to,
        "--project",
        INFRA_PROJECT,
        "--startup-project",
        INFRA_PROJECT,
        "--context",
        DB_CONTEXT,
        "--configuration",
        configuration,
    ]
    if no_build:
        command.append("--no-build")
    command.extend(["--output", str(output_path)])

    result = subprocess.run(
        command,
        cwd=ROOT,
        capture_output=True,
        text=True,
        check=False,
    )
    if result.returncode != 0:
        details = (result.stderr or result.stdout or "").strip()
        fail(
            f"dotnet ef migrations script failed for {migration_id} -> {rollback_to} "
            f"(exit {result.returncode}): {details}"
        )


def format_drop_table(qualified_table: str) -> str:
    schema, table = qualified_table.split(".", 1)
    return f"DROP TABLE [{schema}].[{table}]"


def validate_rollback_entry(entry: dict, sql_path: Path) -> list[str]:
    errors: list[str] = []
    migration_id = entry["id"]

    if not sql_path.is_file():
        return [f"rollback SQL file not found: {sql_path}"]

    content = sql_path.read_text(encoding="utf-8", errors="replace")
    if not content.strip():
        return [f"rollback SQL file is empty: {sql_path}"]

    history_delete_re = re.compile(
        r"DELETE\s+FROM\s+\[__EFMigrationsHistory\]\s+WHERE\s+\[MigrationId\]\s*=\s*N'"
        + re.escape(migration_id)
        + r"'",
        re.IGNORECASE,
    )
    if not history_delete_re.search(content):
        errors.append(
            f"missing __EFMigrationsHistory deletion for target migration '{migration_id}'"
        )

    for token in entry["mustContain"]:
        if token not in content:
            errors.append(f"missing required token: {token}")

    expected_drop_markers = [format_drop_table(table) for table in entry["mustDropTables"]]
    for drop_stmt in expected_drop_markers:
        if drop_stmt not in content:
            errors.append(f"missing required table drop: {drop_stmt}")

    if entry.get("forbidUnexpectedDropTables", False):
        allowed_targets = {
            f"[{schema}].[{table}]".lower()
            for qualified in entry["mustDropTables"]
            for schema, table in [qualified.split(".", 1)]
        }
        for line_no, line in enumerate(content.splitlines(), start=1):
            if DROP_TABLE_LINE_RE.search(line):
                lowered = line.lower()
                if not any(target in lowered for target in allowed_targets):
                    errors.append(
                        f"unexpected DROP TABLE outside rollback boundary at line {line_no}: "
                        f"{line.strip()}"
                    )

    for untouched in entry["mustNotTouchMigrations"]:
        if untouched in content:
            errors.append(
                f"rollback script must not reference or delete retained migration '{untouched}'"
            )

    for forbidden in entry["forbidPatterns"]:
        if pattern_to_regex(forbidden).search(content):
            errors.append(f"forbidden pattern '{forbidden}' detected in rollback script")

    return errors


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Generate and validate EF Core rollback migration SQL scripts from guardrails."
    )
    parser.add_argument(
        "--guardrails",
        default="docs/database/migration-guardrails.json",
        help="Path to the data-driven migration guardrails JSON manifest.",
    )
    parser.add_argument(
        "--output-dir",
        default="artifacts",
        help="Directory where rollback SQL scripts are generated and validated.",
    )
    parser.add_argument(
        "--generate",
        action="store_true",
        help="Run `dotnet ef migrations script` for each rollback entry before validating.",
    )
    parser.add_argument(
        "--configuration",
        default="Release",
        choices=sorted(ALLOWED_CONFIGURATIONS),
        help="Build configuration passed to `dotnet ef` when --generate is set.",
    )
    parser.add_argument(
        "--allow-build",
        action="store_true",
        help="Omit --no-build when invoking `dotnet ef` with --generate.",
    )
    args = parser.parse_args()

    discovered = discover_migrations()
    guardrails = load_guardrails(resolve_path(args.guardrails))
    validate_guardrails_schema(guardrails, discovered)

    output_dir = resolve_path(args.output_dir)
    failures: list[tuple[str, list[str]]] = []

    for entry in guardrails["rollbacks"]:
        migration_id = entry["id"]
        rollback_to = entry["rollbackTo"]
        sql_path = output_dir / entry["outputFile"]

        if args.generate:
            generate_rollback_sql(
                migration_id=migration_id,
                rollback_to=rollback_to,
                output_path=sql_path,
                configuration=args.configuration,
                no_build=not args.allow_build,
            )

        entry_errors = validate_rollback_entry(entry, sql_path)
        if entry_errors:
            failures.append((migration_id, entry_errors))
            print(f"FAIL  {migration_id} -> {rollback_to} ({entry['outputFile']})")
            for err in entry_errors:
                print(f"      - {err}")
        else:
            print(
                f"PASS  {migration_id} -> {rollback_to} "
                f"({entry['outputFile']}; drops={len(entry['mustDropTables'])}; "
                f"tokens={len(entry['mustContain'])})"
            )

    if failures:
        fail(f"{len(failures)} of {len(guardrails['rollbacks'])} rollback guardrails failed")

    print(
        f"migration-rollbacks: PASS ({len(guardrails['rollbacks'])} rollback scripts validated)"
    )


if __name__ == "__main__":
    main()
