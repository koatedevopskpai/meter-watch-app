from __future__ import annotations

import asyncio
from typing import Any

import pytest

from mw_investigator.agent.budget import Budget, BudgetLimits
from mw_investigator.agent.loop import run_case
from mw_investigator.agent.models import ModelAnswer, ModelTurn, ModelUsage, ToolCallRequest
from mw_investigator.agent.pricing import ModelPrice, Pricing, PricingError
from mw_investigator.agent.recorder import StepPayload
from mw_investigator.agent.replay import ScriptedModelClient
from mw_investigator.contracts.case import EvalCase
from mw_investigator.contracts.oracle import OracleSnapshot
from mw_investigator.eval.runner import run_live
from mw_investigator.gateway.client import GatewayUnavailable, ServiceKeyRejected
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


class RaisingTools:
    def __init__(self, exception: Exception) -> None:
        self.exception = exception

    async def invoke(
        self,
        name: str,
        arguments: dict[str, Any],
        *,
        turn: int,
        call_index: int,
    ) -> ToolResult:
        raise self.exception


class RecordingRecorder:
    def __init__(self) -> None:
        self.started = False
        self.steps: list[StepPayload] = []
        self.finished: tuple[str, str | None] | None = None

    async def case_started(self) -> None:
        self.started = True

    async def step(self, step: StepPayload) -> None:
        self.steps.append(step)

    async def case_finished(self, status: str, reason: str | None) -> None:
        self.finished = (status, reason)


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
    assert any(check.name == "outcome" and not check.passed for check in run.result.checks)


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


async def test_the_tool_budget_returns_a_partial_run() -> None:
    case = build_case()
    turns = [
        ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={})),
        ModelTurn(tool_call=ToolCallRequest(name="find_abnormal_use", arguments={})),
    ]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        FakeTools({}),
        Budget(BudgetLimits(max_steps=5, max_tool_calls=1)),
        OracleSnapshot(),
    )

    assert run.stop_reason == "budget"
    assert run.failure_reason == "tool_calls"
    assert run.steps == 2
    assert run.result.tool_calls == 1
    assert len(run.tool_results) == 1
    assert any(check.name == "failure" and not check.passed for check in run.result.checks)


async def test_a_hung_model_call_hits_the_wall_clock_cap() -> None:
    class SlowModel:
        async def next_turn(self, request: Any) -> ModelTurn:
            await asyncio.sleep(0.2)
            return ModelTurn(answer=ModelAnswer(text="done"))

    case = build_case()

    run = await run_case(
        case,
        SlowModel(),
        FakeTools({}),
        Budget(BudgetLimits(max_steps=3, max_wall_seconds=0.05)),
        OracleSnapshot(),
    )

    assert run.stop_reason == "budget"
    assert run.failure_reason == "wall_time"
    assert run.steps == 0
    assert run.messages


async def test_the_cost_cap_fires() -> None:
    case = build_case()
    turns = [
        ModelTurn(
            answer=ModelAnswer(text="done"),
            usage=ModelUsage(prompt_tokens=1_000_000, completion_tokens=1_000_000),
        )
    ]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        FakeTools({}),
        Budget(BudgetLimits(max_steps=3, max_cost_usd=0.5)),
        OracleSnapshot(),
        pricing=Pricing({"test-model": ModelPrice(input_per_mtok=1.0, output_per_mtok=1.0)}),
        model_name="test-model",
    )

    assert run.stop_reason == "budget"
    assert run.failure_reason == "cost"
    assert run.steps == 1


async def test_a_gateway_error_returns_a_partial_run() -> None:
    case = build_case()
    turns = [ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={}))]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        RaisingTools(GatewayUnavailable("gateway down")),
        Budget(BudgetLimits(max_steps=3)),
        OracleSnapshot(),
    )

    assert run.stop_reason == "gateway_error"
    assert "GatewayUnavailable" in (run.failure_reason or "")
    assert any(check.name == "failure" and not check.passed for check in run.result.checks)


async def test_a_rejected_service_key_is_fatal_and_partial() -> None:
    case = build_case()
    turns = [ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={}))]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        RaisingTools(ServiceKeyRejected("bad key")),
        Budget(BudgetLimits(max_steps=3)),
        OracleSnapshot(),
    )

    assert run.stop_reason == "service_key_rejected"
    assert run.messages


async def test_a_provider_tool_timeout_is_not_a_budget_breach() -> None:
    case = build_case()
    turns = [ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={}))]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        RaisingTools(TimeoutError("provider timeout")),
        Budget(BudgetLimits(max_steps=3, max_wall_seconds=30)),
        OracleSnapshot(),
    )

    assert run.stop_reason == "tool_timeout"
    assert run.failure_reason == "the tool call timed out"


async def test_a_provider_model_timeout_is_not_a_budget_breach() -> None:
    class TimingOutModel:
        async def next_turn(self, request: Any) -> ModelTurn:
            raise TimeoutError("provider timeout")

    run = await run_case(
        build_case(),
        TimingOutModel(),
        FakeTools({}),
        Budget(BudgetLimits(max_steps=3, max_wall_seconds=30)),
        OracleSnapshot(),
    )

    assert run.stop_reason == "model_timeout"
    assert run.failure_reason == "the model call timed out"


async def test_an_unknown_model_fails_before_the_first_turn() -> None:
    class CountingModel:
        calls = 0

        async def next_turn(self, request: Any) -> ModelTurn:
            CountingModel.calls += 1
            return ModelTurn(answer=ModelAnswer(text="done"))

    with pytest.raises(PricingError):
        await run_case(
            build_case(),
            CountingModel(),
            FakeTools({}),
            Budget(BudgetLimits(max_steps=3)),
            OracleSnapshot(),
            pricing=Pricing({}),
            model_name="missing-model",
        )

    assert CountingModel.calls == 0


async def test_the_loop_records_model_and_tool_steps() -> None:
    case = build_case(oracle={"kind": "portfolio"})
    recorder = RecordingRecorder()
    turns = [
        ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={})),
        ModelTurn(answer=ModelAnswer(text="The portfolio has 3 properties and 7 meters.")),
    ]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        FakeTools({"properties": 3, "meters": 7}),
        Budget(BudgetLimits(max_steps=5)),
        OracleSnapshot(propertyCount=3, meterCount=7),
        recorder=recorder,
    )

    assert run.result.passed
    assert recorder.started
    assert [step.kind for step in recorder.steps] == ["model", "tool", "model"]
    assert recorder.finished == ("completed", "completed")


async def test_a_model_exception_returns_a_partial_run() -> None:
    class FailingModel:
        async def next_turn(self, request: Any) -> ModelTurn:
            raise RuntimeError("provider blew up")

    recorder = RecordingRecorder()

    run = await run_case(
        build_case(),
        FailingModel(),
        FakeTools({}),
        Budget(BudgetLimits(max_steps=3)),
        OracleSnapshot(),
        recorder=recorder,
    )

    assert run.stop_reason == "model_error"
    assert "RuntimeError" in (run.failure_reason or "")
    assert recorder.finished == ("failed", run.failure_reason)
    assert recorder.steps == []


async def test_a_tool_exception_returns_a_partial_run() -> None:
    turns = [ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={}))]
    recorder = RecordingRecorder()

    run = await run_case(
        build_case(),
        ScriptedModelClient(turns),
        RaisingTools(RuntimeError("tool blew up")),
        Budget(BudgetLimits(max_steps=3)),
        OracleSnapshot(),
        recorder=recorder,
    )

    assert run.stop_reason == "tool_error"
    assert [step.kind for step in recorder.steps] == ["model"]
    assert recorder.finished == ("failed", run.failure_reason)


async def test_a_duplicate_tool_call_is_answered_without_reinvoking() -> None:
    case = build_case(oracle={"kind": "portfolio"})
    tools = FakeTools({"properties": 3, "meters": 7})
    turns = [
        ModelTurn(tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={})),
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
    assert len(tools.calls) == 1
    assert run.result.tool_calls == 2
    assert run.result.duplicate_calls == 1


async def test_served_models_are_collected_across_turns() -> None:
    case = build_case(oracle={"kind": "portfolio"})
    turns = [
        ModelTurn(
            tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={}),
            served_model="gpt-test-2026-01-01",
            system_fingerprint="fp_one",
        ),
        ModelTurn(
            answer=ModelAnswer(text="The portfolio has 3 properties and 7 meters."),
            served_model="gpt-test-2026-01-01",
            system_fingerprint="fp_two",
        ),
    ]

    run = await run_case(
        case,
        ScriptedModelClient(turns),
        FakeTools({"properties": 3, "meters": 7}),
        Budget(BudgetLimits(max_steps=4)),
        OracleSnapshot(propertyCount=3, meterCount=7),
    )

    assert run.result.served_models == ["gpt-test-2026-01-01"]
    assert run.result.system_fingerprints == ["fp_one", "fp_two"]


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


async def test_run_live_attaches_the_cost_from_token_usage() -> None:
    case = build_case(oracle={"kind": "portfolio"})
    tools = FakeTools({"properties": 3, "meters": 7})
    turns = [
        ModelTurn(
            tool_call=ToolCallRequest(name="get_portfolio_summary", arguments={}),
            usage=ModelUsage(prompt_tokens=1000, completion_tokens=50),
        ),
        ModelTurn(
            answer=ModelAnswer(text="The portfolio has 3 properties and 7 meters."),
            usage=ModelUsage(prompt_tokens=1500, completion_tokens=50),
        ),
    ]
    pricing = Pricing({"gpt-4o-mini": ModelPrice(0.15, 0.60)})

    run = await run_live(
        case,
        ScriptedModelClient(turns),
        tools,
        OracleSnapshot(propertyCount=3, meterCount=7),
        model_name="gpt-4o-mini",
        pricing=pricing,
    )

    assert run.result.passed
    assert run.result.cost_usd == pytest.approx(0.000435)
    assert run.result.expected_failure is False

