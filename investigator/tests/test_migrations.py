from __future__ import annotations

import os
import shutil

import asyncpg
import pytest

from mw_investigator.db.migrate import MIGRATIONS_DIR, MigrationDrift, apply_migrations

pytestmark = pytest.mark.db

ADMIN_URL = os.getenv("INVESTIGATOR_TEST_ADMIN_URL")


@pytest.mark.skipif(not ADMIN_URL, reason="INVESTIGATOR_TEST_ADMIN_URL is not set")
async def test_migrations_are_idempotent_and_tracked() -> None:
    connection = await asyncpg.connect(ADMIN_URL)

    try:
        applied = await apply_migrations(connection)
        rows = await connection.fetch(
            "select version from schema_migrations order by version"
        )
    finally:
        await connection.close()

    assert applied == []
    assert [row["version"] for row in rows] == ["0001_cases", "0002_grants"]


@pytest.mark.skipif(not ADMIN_URL, reason="INVESTIGATOR_TEST_ADMIN_URL is not set")
async def test_a_changed_migration_is_detected(tmp_path) -> None:
    for path in MIGRATIONS_DIR.glob("*.sql"):
        shutil.copy(path, tmp_path / path.name)

    changed = tmp_path / "0001_cases.sql"
    changed.write_text(changed.read_text(encoding="utf-8") + "\n-- changed\n", encoding="utf-8")

    connection = await asyncpg.connect(ADMIN_URL)
    try:
        with pytest.raises(MigrationDrift):
            await apply_migrations(connection, tmp_path)
    finally:
        await connection.close()
