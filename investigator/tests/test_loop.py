from __future__ import annotations

from typing import Any

import pytest

from mw_investigator.agent.budget import Budget, BudgetExceeded, BudgetLimits
from mw_investigator.agent.loop import run_case
from mw_investigator.agent.models import ModelAnswer, ModelTurn, ToolCallRequest
from mw_investigator.agent.replay import ScriptedModelClient
from mw_investigator.contracts.case import EvalCase
from mw_investigator.contracts.oracle import OracleSnapshot
from mw_investigator.gateway.models import ToolResult


class FakeTools:
    def __init__(self, result: Any, is_error: bool = False) -> None:
        self.result = result
        self.is_error = is_error
        self.calls: list[tuple[str, dict[str, Any], int, int]] = []

    async def invoke(
        self,
        name: str,
        arguments: dict[str, Any],
        *,
        turn: int,
        call_index: int,
    ) -> ToolResult:
        self.calls.append((name, arguments, turn, call_index))
        return ToolResult(
            tool=name,
            is_error=self.is_error,
            duration_ms=0,
            result=self.result,
        )


def build_case(
    oracle: dict[str, Any] | None = None,
    expect: dict[str, Any] | None = None,
    investigator: dict[str, Any] | None = None,
) -> EvalCase:
    return EvalCase.model_validate(
        {
            "id": "test-case",
            "question": "How many?",
            "oracle": oracle or {"kind": "none"},
            "expect": expect or {"abstain": False},
            "investigator": investigator or {"maxSteps": 5},
        }
    )


async def test_a_tool_then_an_answer_completes() -> None:
    case = build_case(oracle={"kind": "portfolio"})
    tools = FakeTools({"properties": 3, "meters": 7})
    turns = [
        ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={})),
        ModelTurn(answer=ModelAnswer(text="The portfolio has 3 properties and 7 meters.")),
    ]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        tools,
        Budget(BudgetLimits(max_steps=5, max_tool_calls=3)),
        OracleSnapshot(propertyCount=3, meterCount=7),
    )

    assert run.result.passed, [check for check in run.result.checks if not check.passed]
    assert run.stop_reason == "completed"
    assert run.steps == 2
    assert len(tools.calls) == 1
    assert run.requests[0].tools == [
        "find_abnormal_use",
        "get_meter_readings",
        "get_portfolio_summary",
        "get_property",
        "list_properties",
    ]


async def test_an_answer_without_a_tool_is_forced_to_abstain() -> None:
    case = build_case(expect={"mentions": ["42"]})
    turns = [ModelTurn(answer=ModelAnswer(text="The answer is 42."))]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        FakeTools({}),
        Budget(BudgetLimits(max_steps=3)),
        OracleSnapshot(),
    )

    assert run.stop_reason == "abstained"
    assert not run.result.passed
    assert any(check.name == "not-abstained" and not check.passed for check in run.result.checks)


async def test_a_failed_tool_also_forces_abstention() -> None:
    case = build_case()
    turns = [
        ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={})),
        ModelTurn(answer=ModelAnswer(text="Three properties.")),
    ]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        FakeTools({"error": "unavailable"}, is_error=True),
        Budget(BudgetLimits(max_steps=4)),
        OracleSnapshot(propertyCount=3, meterCount=7),
    )

    assert run.stop_reason == "abstained"


async def test_the_tool_budget_is_checked_before_the_call() -> None:
    case = build_case()
    turns = [
        ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={})),
        ModelTurn(tool_call=ToolCallRequest(name="find_abnormal_use", arguments={})),
    ]

    with pytest.raises(BudgetExceeded) as raised:
        await run_case(
            case,
            ScriptedModelClient(turns),
            FakeTools({}),
            Budget(BudgetLimits(max_steps=5, max_tool_calls=1)),
            OracleSnapshot(),
        )

    assert raised.value.reason == "tool_calls"


async def test_an_empty_turn_is_an_invalid_response() -> None:
    case = build_case()
    turns = [ModelTurn()]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        FakeTools({}),
        Budget(BudgetLimits(max_steps=3)),
        OracleSnapshot(),
    )

    assert run.stop_reason == "invalid_response"
    assert any(check.name == "stop-reason" and not check.passed for check in run.result.checks)
