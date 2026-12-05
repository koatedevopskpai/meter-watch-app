from __future__ import annotations

import json
import os
import uuid

import asyncpg
import pytest

from mw_investigator.agent.budget import Budget, BudgetLimits
from mw_investigator.agent.loop import run_case
from mw_investigator.agent.models import ModelAnswer, ModelTurn, ToolCallRequest
from mw_investigator.agent.replay import ScriptedModelClient
from mw_investigator.contracts.case import EvalCase
from mw_investigator.contracts.oracle import OracleSnapshot
from mw_investigator.db.repository import PostgresCaseRecorder, PostgresCaseRepository
from mw_investigator.gateway.models import ToolResult

pytestmark = pytest.mark.db

APP_URL = os.getenv("INVESTIGATOR_TEST_APP_URL")


class Tools:
    async def invoke(
        self,
        name: str,
        arguments: dict,
        *,
        turn: int,
        call_index: int,
    ) -> ToolResult:
        return ToolResult(
            tool=name,
            is_error=False,
            duration_ms=1,
            result={"properties": 3, "meters": 7},
        )


@pytest.mark.skipif(not APP_URL, reason="INVESTIGATOR_TEST_APP_URL is not set")
async def test_the_case_store_projection_matches_its_events() -> None:
    connection = await asyncpg.connect(APP_URL)

    try:
        case = EvalCase.model_validate(
            {
                "id": f"store-{uuid.uuid4().hex[:8]}",
                "question": "How many properties and meters?",
                "oracle": {"kind": "portfolio"},
                "expect": {"abstain": False},
                "investigator": {"maxSteps": 5},
            }
        )
        repository = PostgresCaseRepository(connection)
        case_id = await repository.create_case(case)
        recorder = PostgresCaseRecorder(repository, case_id)
        turns = [
            ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={})),
            ModelTurn(answer=ModelAnswer(text="3 properties and 7 meters.")),
        ]

        run = await run_case(
            case,
            ScriptedModelClient(turns),
            Tools(),
            Budget(BudgetLimits(max_steps=5)),
            OracleSnapshot(propertyCount=3, meterCount=7),
            recorder=recorder,
        )

        steps = await repository.steps(case_id)
        events = await repository.events(case_id)
        case_row = await connection.fetchrow(
            "select status, version from cases where id = $1",
            case_id,
        )
    finally:
        await connection.close()

    assert run.result.passed
    assert [row["seq"] for row in steps] == [2, 3, 4]
    assert [row["kind"] for row in steps] == ["model", "tool", "model"]
    assert [row["type"] for row in events] == [
        "case.started",
        "step.completed",
        "step.completed",
        "step.completed",
        "case.finished",
    ]

    projected = [
        json.loads(row["payload"])
        for row in events
        if row["type"] == "step.completed"
    ]
    assert [
        (payload["seq"], payload["kind"], payload["agent"], payload["status"])
        for payload in projected
    ] == [
        (row["seq"], row["kind"], row["agent"], row["status"])
        for row in steps
    ]
    assert [json.loads(row["output"]) for row in steps] == [
        payload["output"] for payload in projected
    ]

    assert case_row is not None
    assert case_row["status"] == "completed"
    assert case_row["version"] == 1
