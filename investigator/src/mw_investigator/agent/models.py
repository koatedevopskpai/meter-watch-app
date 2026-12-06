from __future__ import annotations

import hashlib
import json
from dataclasses import dataclass, field
from typing import Any, Literal, Protocol

from ..contracts.case import Outcome
from ..gateway.client import READ_TOOLS

Role = Literal["system", "user", "assistant", "tool"]
READ_TOOL_NAMES: tuple[str, ...] = tuple(sorted(READ_TOOLS))


@dataclass(frozen=True)
class Message:
    role: Role
    content: str

    def to_dict(self) -> dict[str, str]:
        return {"role": self.role, "content": self.content}


@dataclass(frozen=True)
class ModelUsage:
    prompt_tokens: int = 0
    completion_tokens: int = 0


@dataclass(frozen=True)
class ToolCallRequest:
    name: str
    arguments: dict[str, Any] = field(default_factory=dict)


@dataclass(frozen=True)
class ModelAnswer:
    text: str
    abstain: bool = False
    reason: str | None = None
    outcome: Outcome | None = None
    subject: str | None = None

    def __post_init__(self) -> None:
        if self.outcome is None:
            object.__setattr__(
                self,
                "outcome",
                "cannot_answer" if self.abstain else "answered",
            )
        else:
            object.__setattr__(
                self,
                "abstain",
                self.outcome in {"cannot_answer", "clarify"},
            )


@dataclass(frozen=True)
class ToolObservation:
    name: str
    arguments: dict[str, Any]
    is_error: bool
    result: Any


@dataclass(frozen=True)
class ModelTurn:
    tool_call: ToolCallRequest | None = None
    answer: ModelAnswer | None = None
    usage: ModelUsage = field(default_factory=ModelUsage)
    # What the provider says it served: the dated model snapshot and, where given, the backend
    # fingerprint. An alias such as gpt-4o-mini can move, so these are recorded, not assumed.
    served_model: str | None = None
    system_fingerprint: str | None = None


@dataclass(frozen=True)
class ModelRequest:
    messages: list[Message]
    tools: list[str]


class ModelClient(Protocol):
    """One model turn.

    A turn carries at most one tool call. Parallel tool calls are disabled by contract; a live
    provider must set ``parallel_tool_calls=false`` rather than silently dropping extra calls.
    """

    async def next_turn(self, request: ModelRequest) -> ModelTurn: ...


class ToolInvoker(Protocol):
    async def invoke(
        self,
        name: str,
        arguments: dict[str, Any],
        *,
        turn: int,
        call_index: int,
    ) -> Any: ...


def canonical_json(value: Any) -> str:
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=False)


def request_hash(request: ModelRequest) -> str:
    payload = {
        "messages": [message.to_dict() for message in request.messages],
        "tools": request.tools,
    }
    return hashlib.sha256(canonical_json(payload).encode("utf-8")).hexdigest()


def arguments_hash(arguments: dict[str, Any]) -> str:
    return hashlib.sha256(canonical_json(arguments).encode("utf-8")).hexdigest()
