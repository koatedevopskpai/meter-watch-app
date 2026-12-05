from __future__ import annotations

import pytest

from mw_investigator.agent.budget import Budget, BudgetExceeded, BudgetLimits, Usage


def test_step_cap_is_checked_before_the_next_call() -> None:
    budget = Budget(BudgetLimits(max_steps=2), clock=lambda: 0.0)

    with pytest.raises(BudgetExceeded) as raised:
        budget.check_before_step(Usage(steps=2))

    assert raised.value.reason == "steps"


def test_tool_call_cap_is_checked_before_the_next_call() -> None:
    budget = Budget(BudgetLimits(max_tool_calls=1), clock=lambda: 0.0)

    with pytest.raises(BudgetExceeded) as raised:
        budget.check_before_tool_call(Usage(tool_calls=1))

    assert raised.value.reason == "tool_calls"


def test_token_cap_counts_prompt_and_completion() -> None:
    budget = Budget(BudgetLimits(max_tokens=100), clock=lambda: 0.0)

    with pytest.raises(BudgetExceeded) as raised:
        budget.check_tokens(Usage(prompt_tokens=90, completion_tokens=11))

    assert raised.value.reason == "tokens"


def test_wall_time_cap_uses_the_injected_clock() -> None:
    now = [0.0]
    budget = Budget(BudgetLimits(max_wall_seconds=10), clock=lambda: now[0])
    now[0] = 10.5

    with pytest.raises(BudgetExceeded) as raised:
        budget.check_wall_time()

    assert raised.value.reason == "wall_time"


def test_cost_cap() -> None:
    budget = Budget(BudgetLimits(max_cost_usd=0.10), clock=lambda: 0.0)

    with pytest.raises(BudgetExceeded) as raised:
        budget.check_cost(Usage(cost_usd=0.11))

    assert raised.value.reason == "cost"
