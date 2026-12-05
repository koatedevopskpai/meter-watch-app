from __future__ import annotations

import time
from collections.abc import Callable
from dataclasses import dataclass


@dataclass(frozen=True)
class BudgetLimits:
    max_steps: int = 12
    max_tool_calls: int = 6
    max_tokens: int | None = None
    max_wall_seconds: float = 90.0
    max_cost_usd: float | None = None


@dataclass
class Usage:
    steps: int = 0
    tool_calls: int = 0
    prompt_tokens: int = 0
    completion_tokens: int = 0
    cost_usd: float = 0.0

    @property
    def tokens(self) -> int:
        return self.prompt_tokens + self.completion_tokens


class BudgetExceeded(Exception):
    def __init__(self, reason: str) -> None:
        super().__init__(reason)
        self.reason = reason


class Budget:
    """Checks every cap before the next call; the clock is injectable for tests."""

    def __init__(
        self,
        limits: BudgetLimits,
        clock: Callable[[], float] = time.monotonic,
    ) -> None:
        self.limits = limits
        self._clock = clock
        self._started = clock()

    @property
    def elapsed_seconds(self) -> float:
        return self._clock() - self._started

    @property
    def remaining_seconds(self) -> float:
        return max(0.0, self.limits.max_wall_seconds - self.elapsed_seconds)

    def check_before_step(self, usage: Usage) -> None:
        if usage.steps >= self.limits.max_steps:
            raise BudgetExceeded("steps")
        self.check_wall_time()

    def check_before_tool_call(self, usage: Usage) -> None:
        if usage.tool_calls >= self.limits.max_tool_calls:
            raise BudgetExceeded("tool_calls")

    def check_tokens(self, usage: Usage) -> None:
        if self.limits.max_tokens is not None and usage.tokens > self.limits.max_tokens:
            raise BudgetExceeded("tokens")

    def check_wall_time(self) -> None:
        if self.elapsed_seconds > self.limits.max_wall_seconds:
            raise BudgetExceeded("wall_time")

    def check_cost(self, usage: Usage) -> None:
        if self.limits.max_cost_usd is not None and usage.cost_usd > self.limits.max_cost_usd:
            raise BudgetExceeded("cost")
