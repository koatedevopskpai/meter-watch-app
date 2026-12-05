from __future__ import annotations

from dataclasses import dataclass
from typing import Any, Protocol


@dataclass(frozen=True)
class StepPayload:
    kind: str
    agent: str
    status: str
    output: Any
    prompt_tokens: int = 0
    completion_tokens: int = 0
    cost_usd: float = 0.0
    duration_ms: int = 0


class CaseRecorder(Protocol):
    async def case_started(self) -> None: ...

    async def step(self, step: StepPayload) -> None: ...

    async def case_finished(self, status: str, reason: str | None) -> None: ...


class NullRecorder:
    """Used by replay and tests that do not persist a case."""

    async def case_started(self) -> None:
        return None

    async def step(self, step: StepPayload) -> None:
        return None

    async def case_finished(self, status: str, reason: str | None) -> None:
        return None
