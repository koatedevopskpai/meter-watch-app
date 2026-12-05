from __future__ import annotations

import time
from collections.abc import Callable

from ..agent.budget import Budget, BudgetLimits
from ..agent.errors import FixtureDrift
from ..agent.loop import CaseRun, run_case
from ..agent.models import ModelClient, ToolInvoker
from ..agent.pricing import Pricing
from ..agent.replay import ReplayFixture, ReplayToolInvoker, ScriptedModelClient
from ..contracts.case import EvalCase
from ..contracts.oracle import OracleSnapshot
from ..contracts.report import CaseResult, CheckResult
from ..gateway.client import GatewayClient


def limits_for(
    case: EvalCase,
    *,
    max_cost_usd: float | None = None,
) -> BudgetLimits:
    options = case.investigator
    return BudgetLimits(
        max_steps=options.max_steps if options else 12,
        max_tool_calls=case.expect.max_tool_calls,
        max_tokens=options.max_tokens if options else None,
        max_wall_seconds=options.max_wall_seconds if options else 90.0,
        max_cost_usd=(
            max_cost_usd
            if max_cost_usd is not None
            else (options.max_cost_usd if options else None)
        ),
    )


async def run_replay(
    case: EvalCase,
    fixture: ReplayFixture,
    clock: Callable[[], float] = time.monotonic,
) -> CaseRun:
    model = ScriptedModelClient.from_fixture(fixture)
    tools = ReplayToolInvoker(fixture.tool_results)
    budget = Budget(limits_for(case), clock=clock)

    try:
        run = await run_case(case, model, tools, budget, fixture.oracle, clock=clock)
    except FixtureDrift as exc:
        return _failed_run(case, str(exc))

    expected_failure = bool(case.investigator and case.investigator.expected_failure)
    run.result = run.result.model_copy(update={"expected_failure": expected_failure})
    return run


def _failed_run(case: EvalCase, reason: str) -> CaseRun:
    result = CaseResult(
        caseId=case.id,
        passed=False,
        checks=[CheckResult(name="execution", passed=False, detail=reason)],
        numbersChecked=0,
        numbersGrounded=0,
    )
    return CaseRun(
        case_id=case.id,
        result=result,
        messages=[],
        requests=[],
        tool_results=[],
        stop_reason="error",
        steps=0,
        duration_ms=0,
    )


class GatewayToolInvoker:
    """Adapt the gateway client to the loop's turn/call-index tool protocol."""

    def __init__(self, client: GatewayClient) -> None:
        self._client = client

    async def invoke(
        self,
        name: str,
        arguments: dict[str, object],
        *,
        turn: int,
        call_index: int,
    ) -> object:
        del turn, call_index
        return await self._client.invoke(name, arguments)


async def run_live(
    case: EvalCase,
    model: ModelClient,
    tools: ToolInvoker,
    oracle: OracleSnapshot,
    *,
    model_name: str,
    pricing: Pricing,
    max_cost_usd: float | None = None,
    clock: Callable[[], float] = time.monotonic,
) -> CaseRun:
    budget = Budget(limits_for(case, max_cost_usd=max_cost_usd), clock=clock)
    run = await run_case(
        case,
        model,
        tools,
        budget,
        oracle,
        clock=clock,
        pricing=pricing,
        model_name=model_name,
    )

    expected_failure = bool(case.investigator and case.investigator.expected_failure)
    cost = pricing.cost_usd(
        model_name,
        run.result.prompt_tokens,
        run.result.completion_tokens,
    )
    run.result = run.result.model_copy(
        update={
            "expected_failure": expected_failure,
            "cost_usd": cost,
        }
    )
    return run
