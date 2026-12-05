from __future__ import annotations

import argparse
import asyncio
import hashlib
import os
from collections.abc import Sequence
from pathlib import Path

import asyncpg

MIGRATIONS_DIR = Path(__file__).resolve().parent / "migrations"


class MigrationDrift(Exception):
    """An already-applied migration file changed."""


async def apply_migrations(
    connection: asyncpg.Connection,
    directory: Path = MIGRATIONS_DIR,
) -> list[str]:
    await _ensure_table(connection)
    rows = await connection.fetch("select version, checksum from schema_migrations")
    applied = {row["version"]: row["checksum"] for row in rows}
    newly_applied: list[str] = []

    for path in sorted(directory.glob("*.sql")):
        version = path.stem
        sql = path.read_text(encoding="utf-8")
        checksum = hashlib.sha256(sql.encode("utf-8")).hexdigest()

        if version in applied:
            if applied[version] != checksum:
                raise MigrationDrift(f"{path.name} changed after it was applied.")
            continue

        async with connection.transaction():
            await connection.execute(sql)
            await connection.execute(
                "insert into schema_migrations (version, name, checksum) values ($1, $2, $3)",
                version,
                path.name,
                checksum,
            )
        newly_applied.append(path.name)

    return newly_applied


async def _ensure_table(connection: asyncpg.Connection) -> None:
    await connection.execute(
        """
        create table if not exists schema_migrations (
            version text primary key,
            name text not null,
            checksum text not null,
            applied_at timestamptz not null default now()
        )
        """
    )


async def _run(database_url: str, directory: Path, status: bool) -> int:
    connection = await asyncpg.connect(database_url)
    try:
        if status:
            await _ensure_table(connection)
            rows = await connection.fetch(
                "select version, name, applied_at from schema_migrations order by version"
            )
            for row in rows:
                print(f"{row['version']}\t{row['name']}\t{row['applied_at'].isoformat()}")
            if not rows:
                print("no migrations applied")
            return 0

        applied = await apply_migrations(connection, directory)
        print("applied: " + (", ".join(applied) if applied else "none"))
        return 0
    finally:
        await connection.close()


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="mw-investigator-migrate")
    parser.add_argument(
        "--database-url",
        default=os.environ.get("INVESTIGATOR_DATABASE_URL", ""),
        help="PostgreSQL URL for the investigator database (default: INVESTIGATOR_DATABASE_URL)",
    )
    parser.add_argument(
        "--migrations",
        default=str(MIGRATIONS_DIR),
        help="migration directory (default: packaged migrations)",
    )
    parser.add_argument("--status", action="store_true", help="list applied migrations")
    args = parser.parse_args(argv)

    if not args.database_url:
        parser.error("--database-url or INVESTIGATOR_DATABASE_URL is required")

    return asyncio.run(_run(args.database_url, Path(args.migrations), args.status))


if __name__ == "__main__":
    raise SystemExit(main())
