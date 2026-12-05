"""Create the CI role and apply the case-store migrations to a fresh database."""

from __future__ import annotations

import asyncio
import os

import asyncpg

from mw_investigator.db.migrate import MIGRATIONS_DIR, apply_migrations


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

        applied = await apply_migrations(connection, MIGRATIONS_DIR)
        print("applied: " + (", ".join(applied) if applied else "none"))
    finally:
        await connection.close()

    print("Investigator test database ready.")


if __name__ == "__main__":
    asyncio.run(main())
