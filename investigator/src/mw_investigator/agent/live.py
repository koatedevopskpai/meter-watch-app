from __future__ import annotations

import asyncio
import json
from collections.abc import Mapping
from dataclasses import dataclass
from typing import Any

import httpx

from .models import (
    Message,
    ModelAnswer,
    ModelRequest,
    ModelTurn,
    ModelUsage,
    ToolCallRequest,
)

_ANSWER_KEYS = frozenset({"answer", "abstain", "reason", "outcome", "subject"})

OUTCOMES = ["answered", "checked_none", "not_found", "cannot_answer", "clarify"]

ANSWER_SCHEMA: dict[str, Any] = {
    "type": "object",
    "properties": {
        "outcome": {"type": "string", "enum": OUTCOMES},
        "answer": {"type": "string"},
        "reason": {"type": ["string", "null"]},
        "subject": {"type": ["string", "null"]},
    },
    "required": ["outcome", "answer", "reason", "subject"],
    "additionalProperties": False,
}


class ModelClientError(Exception):
    """The provider returned an unusable response or could not be reached."""


@dataclass(frozen=True)
class ToolSpec:
    description: str
    parameters: dict[str, Any]


class OpenAIModelClient:
    """OpenAI-compatible chat-completions client with one tool call per turn.

    The loop keeps a provider-neutral transcript (plain assistant JSON and tool rows). This client
    translates that transcript to native ``tool_calls``/``tool_call_id`` messages on every request,
    so the provider sees a valid tool conversation without changing the replay contract.
    """

    def __init__(
        self,
        *,
        base_url: str,
        api_key: str,
        model: str,
        tools: Mapping[str, ToolSpec],
        temperature: float = 0.2,
        timeout: float = 60.0,
        max_retries: int = 1,
        structured_output: bool = True,
        transport: httpx.AsyncBaseTransport | None = None,
    ) -> None:
        if not api_key:
            raise ValueError("an API key is required for a live model client")
        if not tools:
            raise ValueError("at least one tool schema is required")

        self._api_key = api_key
        self._model = model
        self._tools = dict(tools)
        self._temperature = temperature
        self._max_retries = max(0, max_retries)
        self._structured_output = structured_output
        self._client = httpx.AsyncClient(
            base_url=base_url.rstrip("/"),
            timeout=httpx.Timeout(timeout),
            transport=transport,
        )

    async def next_turn(self, request: ModelRequest) -> ModelTurn:
        payload = self._payload(request)
        headers = {"Authorization": f"Bearer {self._api_key}"}

        attempt = 0
        while True:
            attempt += 1
            try:
                response = await self._client.post(
                    "/chat/completions",
                    json=payload,
                    headers=headers,
                )
            except httpx.RequestError as exc:
                if attempt <= self._max_retries:
                    await asyncio.sleep(min(0.25 * attempt, 2.0))
                    continue
                raise ModelClientError("The model endpoint is unreachable.") from exc

            if response.status_code == httpx.codes.TOO_MANY_REQUESTS:
                if attempt <= self._max_retries:
                    await asyncio.sleep(_retry_after(response))
                    continue
                raise ModelClientError("The model provider rate-limited the request.")

            if response.status_code >= httpx.codes.INTERNAL_SERVER_ERROR:
                if attempt <= self._max_retries:
                    await asyncio.sleep(min(0.25 * attempt, 2.0))
                    continue
                raise ModelClientError(
                    f"The model provider returned {response.status_code}."
                )

            if response.status_code != httpx.codes.OK:
                detail = self._safe_detail(response)
                raise ModelClientError(
                    f"The model provider returned {response.status_code}: {detail}"
                )

            return self._parse(response.json())

    def _payload(self, request: ModelRequest) -> dict[str, Any]:
        tools = []
        for name in request.tools:
            spec = self._tools.get(name)
            if spec is None:
                raise ModelClientError(f"No schema configured for tool {name!r}.")
            tools.append(
                {
                    "type": "function",
                    "function": {
                        "name": name,
                        "description": spec.description,
                        "parameters": spec.parameters,
                    },
                }
            )

        return {
            "model": self._model,
            "messages": _openai_messages(request.messages),
            "tools": tools,
            "tool_choice": "auto",
            "parallel_tool_calls": False,
            "temperature": self._temperature,
            **(
                {
                    "response_format": {
                        "type": "json_schema",
                        "json_schema": {
                            "name": "investigator_answer",
                            "strict": True,
                            "schema": ANSWER_SCHEMA,
                        },
                    }
                }
                if self._structured_output
                else {}
            ),
        }

    def _parse(self, payload: Any) -> ModelTurn:
        if not isinstance(payload, dict):
            raise ModelClientError("The model response is not a JSON object.")

        choices = payload.get("choices")
        if not isinstance(choices, list) or not choices:
            raise ModelClientError("The model response has no choices.")
        message = choices[0].get("message") if isinstance(choices[0], dict) else None
        if not isinstance(message, dict):
            raise ModelClientError("The model response has no message.")

        usage = _usage(payload)
        calls = message.get("tool_calls")
        if calls:
            if not isinstance(calls, list) or len(calls) != 1:
                raise ModelClientError("The model returned more than one tool call.")
            call = calls[0]
            function = call.get("function") if isinstance(call, dict) else None
            if not isinstance(function, dict):
                raise ModelClientError("The tool call has no function.")
            name = function.get("name")
            if not isinstance(name, str) or not name:
                raise ModelClientError("The tool call has no name.")
            raw_arguments = function.get("arguments") or "{}"
            try:
                arguments = json.loads(raw_arguments)
            except (TypeError, json.JSONDecodeError) as exc:
                raise ModelClientError("The tool arguments are not valid JSON.") from exc
            if not isinstance(arguments, dict):
                raise ModelClientError("The tool arguments must be a JSON object.")
            return ModelTurn(
                tool_call=ToolCallRequest(name=name, arguments=arguments),
                usage=usage,
                served_model=_text(payload.get("model")),
                system_fingerprint=_text(payload.get("system_fingerprint")),
            )

        content = message.get("content")
        if not isinstance(content, str) or not content.strip():
            raise ModelClientError("The model returned no answer text.")
        try:
            answer = _parse_answer(content)
        except ModelClientError as exc:
            snippet = " ".join(content.split())[:300]
            raise ModelClientError(f"{exc} Raw content: {snippet!r}") from exc
        return ModelTurn(
            answer=answer,
            usage=usage,
            served_model=_text(payload.get("model")),
            system_fingerprint=_text(payload.get("system_fingerprint")),
        )

    def _safe_detail(self, response: httpx.Response) -> str:
        text = response.text.strip()
        if self._api_key:
            text = text.replace(self._api_key, "[redacted]")
        return text[:500]

    async def aclose(self) -> None:
        await self._client.aclose()

    async def __aenter__(self) -> OpenAIModelClient:
        return self

    async def __aexit__(self, *exc_info: object) -> None:
        await self.aclose()


def _openai_messages(messages: list[Message]) -> list[dict[str, Any]]:
    translated: list[dict[str, Any]] = []
    last_call_id: str | None = None
    call_number = 0

    for message in messages:
        if message.role == "assistant":
            tool_call = _tool_call_from_content(message.content)
            if tool_call is None:
                translated.append({"role": "assistant", "content": message.content})
                continue

            call_number += 1
            last_call_id = f"call_{call_number}"
            translated.append(
                {
                    "role": "assistant",
                    "content": None,
                    "tool_calls": [
                        {
                            "id": last_call_id,
                            "type": "function",
                            "function": {
                                "name": tool_call["name"],
                                "arguments": json.dumps(
                                    tool_call["arguments"],
                                    sort_keys=True,
                                    separators=(",", ":"),
                                ),
                            },
                        }
                    ],
                }
            )
            continue

        if message.role == "tool":
            if last_call_id is None:
                raise ModelClientError("A tool result has no preceding tool call.")
            translated.append(
                {
                    "role": "tool",
                    "tool_call_id": last_call_id,
                    "content": message.content,
                }
            )
            continue

        translated.append(message.to_dict())

    return translated


def _tool_call_from_content(content: str) -> dict[str, Any] | None:
    try:
        parsed = json.loads(content)
    except json.JSONDecodeError:
        return None

    if not isinstance(parsed, dict):
        return None
    call = parsed.get("tool_call")
    if not isinstance(call, dict):
        return None
    name = call.get("name")
    arguments = call.get("arguments") or {}
    if not isinstance(name, str) or not isinstance(arguments, dict):
        return None
    return {"name": name, "arguments": arguments}


def _parse_answer(content: str) -> ModelAnswer:
    text = content.strip()
    if text.startswith("```"):
        lines = text.splitlines()
        if lines and lines[0].startswith("```"):
            lines = lines[1:]
        if lines and lines[-1].strip() == "```":
            lines = lines[:-1]
        text = "\n".join(lines).strip()

    payload = _json_object(text)
    if payload is None:
        raise ModelClientError("The model answer is not a JSON object.")

    if not set(payload) <= _ANSWER_KEYS | {"citations"}:
        raise ModelClientError("The model answer has unexpected fields.")

    outcome = payload.get("outcome")
    answer = payload.get("answer")
    reason = payload.get("reason")
    subject = payload.get("subject")
    if outcome not in OUTCOMES:
        raise ModelClientError("The model answer has an invalid 'outcome'.")
    if answer is None and outcome == "cannot_answer":
        answer = ""
    if not isinstance(answer, str):
        raise ModelClientError("The model answer is missing a string 'answer'.")
    if reason is not None and not isinstance(reason, str):
        raise ModelClientError("The model answer has a non-string 'reason'.")
    if subject is not None and not isinstance(subject, str):
        raise ModelClientError("The model answer has a non-string 'subject'.")

    return ModelAnswer(
        text=answer,
        abstain=outcome in {"cannot_answer", "clarify"},
        reason=reason,
        outcome=outcome,
        subject=subject,
    )


def _json_object(text: str) -> dict[str, Any] | None:
    try:
        parsed = json.loads(text)
    except json.JSONDecodeError:
        parsed = None
    if isinstance(parsed, dict):
        return parsed

    decoder = json.JSONDecoder()
    for index, character in enumerate(text):
        if character != "{":
            continue
        try:
            value, _ = decoder.raw_decode(text[index:])
        except json.JSONDecodeError:
            continue
        if isinstance(value, dict):
            return value
    return None


def _usage(payload: dict[str, Any]) -> ModelUsage:
    usage = payload.get("usage")
    if not isinstance(usage, dict):
        return ModelUsage()
    prompt = usage.get("prompt_tokens", usage.get("input_tokens", 0))
    completion = usage.get("completion_tokens", usage.get("output_tokens", 0))
    return ModelUsage(
        prompt_tokens=_int(prompt),
        completion_tokens=_int(completion),
    )


def _text(value: Any) -> str | None:
    return value if isinstance(value, str) and value.strip() else None


def _int(value: Any) -> int:
    return value if isinstance(value, int) and value >= 0 else 0


def _retry_after(response: httpx.Response) -> float:
    header = response.headers.get("Retry-After")
    try:
        value = float(header) if header is not None else 1.0
    except ValueError:
        value = 1.0
    return min(max(value, 0.0), 10.0)
