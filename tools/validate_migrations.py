from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MIGRATIONS_DIR = ROOT / "src" / "LedgerFlow.Infrastructure" / "Persistence" / "Migrations"
MIGRATION_ID_RE = re.compile(r"^\d{14}_[A-Za-z0-9_]+$")
OUTPUT_FILE_RE = re.compile(r"^[A-Za-z0-9._-]+\.sql$")
TABLE_QUALIFIED_RE = re.compile(r"^[A-Za-z0-9_]+\.[A-Za-z0-9_]+$")


def fail(message: str) -> None:
    print(f"migration-validation: FAILED - {message}", file=sys.stderr)
    raise SystemExit(1)


def discover_migrations(migrations_dir: Path = MIGRATIONS_DIR) -> list[str]:
    if not migrations_dir.is_dir():
        fail(f"migrations directory not found: {migrations_dir}")
    discovered = sorted(
        path.stem
        for path in migrations_dir.glob("*_*.cs")
        if not path.name.endswith(".Designer.cs")
        and not path.name.endswith("ModelSnapshot.cs")
    )
    if not discovered:
        fail(f"no EF Core migrations discovered in {migrations_dir}")
    invalid = [m for m in discovered if not MIGRATION_ID_RE.fullmatch(m)]
    if invalid:
        fail(f"unexpected migration filename format: {invalid}")
    return discovered


def resolve_path(raw: str) -> Path:
    path = Path(raw)
    return path if path.is_absolute() else (ROOT / path)


def load_guardrails(path: Path) -> dict:
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (FileNotFoundError, json.JSONDecodeError) as exc:
        fail(f"unable to read guardrails manifest {path}: {exc}")
    if not isinstance(data, dict):
        fail(f"guardrails manifest {path} must contain a JSON object")
    return data


def _require_str_list(obj: dict, key: str, context: str) -> list[str]:
    value = obj.get(key)
    if not isinstance(value, list) or not all(isinstance(item, str) and item for item in value):
        fail(f"{context}.{key} must be a list of non-empty strings")
    return value


def validate_guardrails_schema(guardrails: dict, discovered: list[str]) -> None:
    if guardrails.get("schemaVersion") != 1:
        fail("guardrails schemaVersion must be 1")

    require_latest = guardrails.get("requireLatestMigrationRollbackGuard")
    if not isinstance(require_latest, bool):
        fail("guardrails requireLatestMigrationRollbackGuard must be a boolean")

    _require_str_list(guardrails, "mustContainInSchemaSql", "guardrails")
    _require_str_list(guardrails, "forbidInSchemaSql", "guardrails")

    rollbacks = guardrails.get("rollbacks")
    if not isinstance(rollbacks, list) or not rollbacks:
        fail("guardrails.rollbacks must be a non-empty list")

    discovered_set = set(discovered)
    seen_ids: set[str] = set()
    seen_outputs: set[str] = set()

    for index, entry in enumerate(rollbacks):
        ctx = f"guardrails.rollbacks[{index}]"
        if not isinstance(entry, dict):
            fail(f"{ctx} must be an object")

        migration_id = entry.get("id")
        rollback_to = entry.get("rollbackTo")
        output_file = entry.get("outputFile")

        if not isinstance(migration_id, str) or not MIGRATION_ID_RE.fullmatch(migration_id):
            fail(f"{ctx}.id is missing or invalid: {migration_id!r}")
        if not isinstance(rollback_to, str) or not MIGRATION_ID_RE.fullmatch(rollback_to):
            fail(f"{ctx}.rollbackTo is missing or invalid: {rollback_to!r}")
        if not isinstance(output_file, str) or not OUTPUT_FILE_RE.fullmatch(output_file):
            fail(f"{ctx}.outputFile must be a plain .sql filename: {output_file!r}")

        if migration_id in seen_ids:
            fail(f"duplicate rollback guardrail entry for migration {migration_id}")
        seen_ids.add(migration_id)

        if output_file in seen_outputs:
            fail(f"duplicate rollback outputFile {output_file}")
        seen_outputs.add(output_file)

        if migration_id not in discovered_set:
            fail(f"{ctx}.id references unknown migration {migration_id}")
        if rollback_to not in discovered_set:
            fail(f"{ctx}.rollbackTo references unknown migration {rollback_to}")
        if migration_id == rollback_to:
            fail(f"{ctx} cannot roll back migration {migration_id} to itself")

        _require_str_list(entry, "mustContain", ctx)
        must_drop = _require_str_list(entry, "mustDropTables", ctx)
        for qualified_table in must_drop:
            if not TABLE_QUALIFIED_RE.fullmatch(qualified_table):
                fail(f"{ctx}.mustDropTables entry must be schema.Table: {qualified_table!r}")

        must_not_touch = _require_str_list(entry, "mustNotTouchMigrations", ctx)
        for untouched in must_not_touch:
            if untouched not in discovered_set:
                fail(f"{ctx}.mustNotTouchMigrations references unknown migration {untouched}")

        _require_str_list(entry, "forbidPatterns", ctx)

        if "forbidUnexpectedDropTables" in entry and not isinstance(
            entry["forbidUnexpectedDropTables"], bool
        ):
            fail(f"{ctx}.forbidUnexpectedDropTables must be a boolean")

    latest_migration = discovered[-1]
    if require_latest and latest_migration not in seen_ids:
        fail(
            f"latest committed migration '{latest_migration}' has no rollback guardrail entry "
            "in docs/database/migration-guardrails.json. Add a rollback entry (id, rollbackTo, "
            "outputFile, mustContain, mustDropTables, mustNotTouchMigrations, forbidPatterns) "
            "and any forward schema assertions before merging."
        )


def validate_migrations_list(migrations_list_path: Path, discovered: list[str]) -> None:
    try:
        content = migrations_list_path.read_text(encoding="utf-8", errors="replace")
    except FileNotFoundError as exc:
        fail(f"migrations list file not found: {exc}")

    missing = [m for m in discovered if m not in content]
    if missing:
        fail(
            f"dotnet ef migrations list output ({migrations_list_path}) is missing "
            f"discovered migrations: {missing}"
        )


def pattern_to_regex(pattern: str) -> re.Pattern[str]:
    parts = [re.escape(part) for part in pattern.split()]
    return re.compile(r"\b" + r"\s+".join(parts) + r"\b", re.IGNORECASE)


def validate_schema_sql(schema_sql_path: Path, discovered: list[str], guardrails: dict) -> None:
    try:
        content = schema_sql_path.read_text(encoding="utf-8", errors="replace")
    except FileNotFoundError as exc:
        fail(f"schema SQL file not found: {exc}")

    if not content.strip():
        fail(f"schema SQL file is empty: {schema_sql_path}")

    missing_migrations = [m for m in discovered if m not in content]
    if missing_migrations:
        fail(
            f"forward idempotent schema SQL ({schema_sql_path}) is missing "
            f"migrations: {missing_migrations}"
        )

    missing_tokens = [
        token for token in guardrails["mustContainInSchemaSql"] if token not in content
    ]
    if missing_tokens:
        fail(
            f"forward idempotent schema SQL ({schema_sql_path}) is missing required "
            f"guardrail tokens: {missing_tokens}"
        )

    for forbidden in guardrails["forbidInSchemaSql"]:
        if pattern_to_regex(forbidden).search(content):
            fail(
                f"destructive operation '{forbidden}' detected in forward migration "
                f"script ({schema_sql_path})"
            )


def write_evidence(evidence_path: Path, discovered: list[str]) -> None:
    evidence_path.parent.mkdir(parents=True, exist_ok=True)
    lines = [
        f"migration_count={len(discovered)}",
        f"latest_migration={discovered[-1]}",
    ]
    evidence_path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Validate EF Core migration discovery, guardrails manifest, and forward schema SQL."
    )
    parser.add_argument(
        "--guardrails",
        default="docs/database/migration-guardrails.json",
        help="Path to the data-driven migration guardrails JSON manifest.",
    )
    parser.add_argument(
        "--migrations-list",
        help="Optional path to `dotnet ef migrations list` output to validate.",
    )
    parser.add_argument(
        "--schema-sql",
        help="Optional path to idempotent forward migration SQL to validate.",
    )
    parser.add_argument(
        "--write-evidence",
        help="Optional path to write migration_count and latest_migration evidence.",
    )
    args = parser.parse_args()

    discovered = discover_migrations()
    guardrails = load_guardrails(resolve_path(args.guardrails))
    validate_guardrails_schema(guardrails, discovered)

    checks = [
        f"discovered={len(discovered)}",
        f"latest={discovered[-1]}",
        f"rollback_guards={len(guardrails['rollbacks'])}",
    ]

    if args.migrations_list:
        validate_migrations_list(resolve_path(args.migrations_list), discovered)
        checks.append("migrations_list=OK")

    if args.schema_sql:
        validate_schema_sql(resolve_path(args.schema_sql), discovered, guardrails)
        checks.append(f"schema_tokens={len(guardrails['mustContainInSchemaSql'])}")

    if args.write_evidence:
        write_evidence(resolve_path(args.write_evidence), discovered)
        checks.append(f"evidence={args.write_evidence}")

    print("migration-validation: PASS (" + "; ".join(checks) + ")")


if __name__ == "__main__":
    main()
