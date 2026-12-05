from __future__ import annotations

import os
import uuid

import asyncpg
import pytest

pytestmark = pytest.mark.db

APP_URL = os.getenv("INVESTIGATOR_TEST_APP_URL")


@pytest.mark.skipif(not APP_URL, reason="INVESTIGATOR_TEST_APP_URL is not set")
async def test_the_app_role_is_least_privilege() -> None:
    connection = await asyncpg.connect(APP_URL)
    case_id = uuid.uuid4()
    step_id = uuid.uuid4()

    try:
        await connection.execute(
            "insert into cases (id, external_ref, status) values ($1, $2, 'created')",
            case_id,
            f"test-{case_id}",
        )
        await connection.execute(
            """
            insert into case_steps (id, case_id, seq, kind, agent, status)
            values ($1, $2, 1, 'model', 'analyst', 'ok')
            """,
            step_id,
            case_id,
        )
        await connection.execute(
            """
            insert into case_events (case_id, seq, type, payload)
            values ($1, 1, 'case.created', '{}'::jsonb)
            """,
            case_id,
        )
        await connection.execute(
            """
            insert into case_steps (id, case_id, seq, kind, agent, status, attempt)
            values ($1, $2, 1, 'tool', 'analyst', 'ok', 2)
            """,
            uuid.uuid4(),
            case_id,
        )

        assert await connection.execute(
            "update cases set status = 'running' where id = $1",
            case_id,
        ) == "UPDATE 1"

        with pytest.raises(asyncpg.exceptions.InsufficientPrivilegeError):
            await connection.execute(
                "update case_steps set status = 'error' where id = $1",
                step_id,
            )

        with pytest.raises(asyncpg.exceptions.InsufficientPrivilegeError):
            await connection.execute(
                "delete from case_events where case_id = $1",
                case_id,
            )

        with pytest.raises(asyncpg.exceptions.InsufficientPrivilegeError):
            await connection.execute("delete from cases where id = $1", case_id)
    finally:
        await connection.close()
