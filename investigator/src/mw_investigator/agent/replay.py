from __future__ import annotations

import json
from pathlib import Path
from typing import Any

from pydantic import BaseModel, ConfigDict, Field

from ..contracts.oracle import OracleSnapshot
from ..gateway.models import ToolResult
from .errors import FixtureDrift
from .models import (
    ModelAnswer,
    ModelRequest,
    ModelTurn,
    ToolCallRequest,
    arguments_hash,
    request_hash,
)


class RecordedTurn(BaseModel):
    model_config = ConfigDict(extra="ignore", populate_by_name=True)

    turn: int
    request_hash: str | None = Field(default=None, alias="requestHash")
    response: dict[str, Any]


class RecordedToolResult(BaseModel):
    model_config = ConfigDict(extra="ignore", populate_by_name=True)

    turn: int
    call_index: int = Field(alias="callIndex")
    tool: str
    arguments_hash: str = Field(alias="argumentsHash")
    is_error: bool = Field(default=False, alias="isError")
    result: Any = Field(default_factory=dict)


class ReplayFixture(BaseModel):
    model_config = ConfigDict(extra="ignore", populate_by_name=True)

    case_id: str = Field(alias="caseId")
    model: str
    oracle: OracleSnapshot
    turns: list[RecordedTurn]
    tool_results: list[RecordedToolResult] = Field(alias="toolResults")


class ScriptedModelClient:
    def __init__(
        self,
        turns: list[ModelTurn],
        hashes: list[str | None] | None = None,
    ) -> None:
        self._turns = turns
        self._hashes = hashes or [None] * len(turns)
        self.requests: list[ModelRequest] = []

    @classmethod
    def from_fixture(cls, fixture: ReplayFixture) -> ScriptedModelClient:
        turns = [_recorded_turn(turn) for turn in fixture.turns]
        return cls(turns, [turn.request_hash for turn in fixture.turns])

    async def next_turn(self, request: ModelRequest) -> ModelTurn:
        index = len(self.requests)
        self.requests.append(request)

        if index >= len(self._turns):
            raise FixtureDrift(f"fixture has no turn {index + 1}")

        expected = self._hashes[index]
        if expected is not None and request_hash(request) != expected:
            raise FixtureDrift(f"request hash mismatch on turn {index + 1}")

        return self._turns[index]


class ReplayToolInvoker:
    def __init__(self, results: list[RecordedToolResult]) -> None:
        self._results = {(result.turn, result.call_index): result for result in results}

    async def invoke(
        self,
        name: str,
        arguments: dict[str, Any],
        *,
        turn: int,
        call_index: int,
    ) -> ToolResult:
        record = self._results.get((turn, call_index))
        if record is None:
            raise FixtureDrift(f"no tool result for turn {turn}, call {call_index}")
        if record.tool != name:
            raise FixtureDrift(f"tool mismatch: fixture has {record.tool}, replay called {name}")
        if record.arguments_hash != arguments_hash(arguments):
            raise FixtureDrift(f"arguments hash mismatch for {name} on turn {turn}")

        return ToolResult(
            tool=name,
            is_error=record.is_error,
            duration_ms=0,
            result=record.result,
        )


def load_fixture(path: Path) -> ReplayFixture:
    return ReplayFixture.model_validate(json.loads(path.read_text(encoding="utf-8")))


def _recorded_turn(record: RecordedTurn) -> ModelTurn:
    response = record.response

    if "toolCall" in response:
        call = response["toolCall"]
        return ModelTurn(
            tool_call=ToolCallRequest(
                name=call["name"],
                arguments=call.get("arguments") or {},
            )
        )

    if "answer" in response:
        answer = response["answer"]
        return ModelTurn(
            answer=ModelAnswer(
                text=answer.get("answer", ""),
                abstain=bool(answer.get("abstain", False)),
                reason=answer.get("reason"),
                outcome=answer.get("outcome"),
                subject=answer.get("subject"),
            )
        )

    raise FixtureDrift("turn response must contain toolCall or answer")
