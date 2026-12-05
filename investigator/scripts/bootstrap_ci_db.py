"""Create the CI role and apply the case-store migration to a fresh database."""

from __future__ import annotations

import asyncio
import os
from pathlib import Path

import asyncpg

MIGRATIONS = Path(__file__).resolve().parents[1] / "src" / "mw_investigator" / "db" / "migrations"


async def main() -> None:
    admin_url = os.environ["INVESTIGATOR_TEST_ADMIN_URL"]
    connection = await asyncpg.connect(admin_url)

    try:
        exists = await connection.fetchval(
            "select 1 from pg_roles where rolname = 'investigator_app'"
        )
        if not exists:
            await connection.execute(
                "create role investigator_app login password 'localdev'"
            )

        for name in ("0001_cases.sql", "0001_grants.sql"):
            sql = (MIGRATIONS / name).read_text(encoding="utf-8")
            for statement in sql.split(";"):
                if statement.strip():
                    await connection.execute(statement)
    finally:
        await connection.close()

    print("Investigator test database ready.")


if __name__ == "__main__":
    asyncio.run(main())
