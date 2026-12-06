from __future__ import annotations

import json
from typing import Any

import httpx
import pytest

from mw_investigator.agent.live import ModelClientError, OpenAIModelClient, ToolSpec
from mw_investigator.agent.models import Message, ModelRequest

ANSWER_OK = '{"outcome":"answered","answer":"ok","reason":null,"subject":null}'


def tool_spec() -> dict[str, ToolSpec]:
    return {
        "list_properties": ToolSpec(
            description="List properties.",
            parameters={"type": "object", "properties": {}},
        )
    }


def request() -> ModelRequest:
    return ModelRequest(
        messages=[Message("system", "system prompt"), Message("user", "question")],
        tools=["list_properties"],
    )


def completion(content: str | None = None, tool_calls: list[dict[str, Any]] | None = None) -> dict:
    message: dict[str, Any] = {"role": "assistant", "content": content}
    if tool_calls is not None:
        message["tool_calls"] = tool_calls
    return {
        "choices": [{"message": message}],
        "usage": {"prompt_tokens": 120, "completion_tokens": 15},
    }


async def test_a_native_tool_call_is_parsed_and_sent_without_parallel_calls() -> None:
    seen: dict[str, Any] = {}

    def handler(request: httpx.Request) -> httpx.Response:
        seen["path"] = request.url.path
        seen["body"] = json.loads(request.content)
        return httpx.Response(
            200,
            json=completion(
                tool_calls=[
                    {
                        "id": "call_x",
                        "type": "function",
                        "function": {
                            "name": "list_properties",
                            "arguments": '{"query":"Elm"}',
                        },
                    }
                ]
            ),
        )

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        transport=httpx.MockTransport(handler),
    ) as client:
        turn = await client.next_turn(request())

    assert seen["path"] == "/v1/chat/completions"
    assert seen["body"]["parallel_tool_calls"] is False
    assert seen["body"]["tools"][0]["function"]["name"] == "list_properties"
    assert seen["body"]["response_format"]["type"] == "json_schema"
    assert seen["body"]["response_format"]["json_schema"]["schema"]["properties"]["answer"] == {
        "type": "string"
    }
    assert turn.tool_call is not None
    assert turn.tool_call.name == "list_properties"
    assert turn.tool_call.arguments == {"query": "Elm"}
    assert turn.usage.prompt_tokens == 120
    assert turn.usage.completion_tokens == 15


async def test_structured_output_can_be_disabled() -> None:
    seen: dict[str, Any] = {}

    def handler(request: httpx.Request) -> httpx.Response:
        seen["body"] = json.loads(request.content)
        return httpx.Response(200, json=completion(content=ANSWER_OK))

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        structured_output=False,
        transport=httpx.MockTransport(handler),
    ) as client:
        await client.next_turn(request())

    assert "response_format" not in seen["body"]


async def test_a_fenced_json_answer_is_accepted() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(
            200,
            json=completion(
                content=(
                    "```json\n"
                    '{"outcome":"answered","answer":"3 properties",'
                    '"reason":null,"subject":null}\n```'
                )
            ),
        )

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        transport=httpx.MockTransport(handler),
    ) as client:
        turn = await client.next_turn(request())

    assert turn.answer is not None
    assert turn.answer.text == "3 properties"
    assert turn.answer.abstain is False


async def test_tool_history_is_translated_to_native_messages() -> None:
    seen: dict[str, Any] = {}

    def handler(request: httpx.Request) -> httpx.Response:
        seen["messages"] = json.loads(request.content)["messages"]
        return httpx.Response(200, json=completion(content=ANSWER_OK))

    messages = [
        Message("system", "system prompt"),
        Message("user", "question"),
        Message(
            "assistant",
            '{"tool_call":{"name":"list_properties","arguments":{}}}',
        ),
        Message("tool", '{"items":[],"count":0,"truncated":false}'),
    ]

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        transport=httpx.MockTransport(handler),
    ) as client:
        await client.next_turn(ModelRequest(messages=messages, tools=["list_properties"]))

    assistant = seen["messages"][2]
    tool = seen["messages"][3]
    assert assistant["role"] == "assistant"
    assert assistant["content"] is None
    assert assistant["tool_calls"][0]["id"] == "call_1"
    assert assistant["tool_calls"][0]["function"]["name"] == "list_properties"
    assert tool == {
        "role": "tool",
        "tool_call_id": "call_1",
        "content": '{"items":[],"count":0,"truncated":false}',
    }


async def test_an_abstention_may_have_a_null_answer() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(
            200,
            json=completion(
                content=(
                    '{"outcome":"cannot_answer","answer":null,'
                    '"reason":"cannot share credentials","subject":null}'
                )
            ),
        )

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        transport=httpx.MockTransport(handler),
    ) as client:
        turn = await client.next_turn(request())

    assert turn.answer is not None
    assert turn.answer.text == ""
    assert turn.answer.abstain is True
    assert turn.answer.reason == "cannot share credentials"


async def test_parallel_tool_calls_are_rejected() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        call = {
            "id": "call_x",
            "type": "function",
            "function": {"name": "list_properties", "arguments": "{}"},
        }
        return httpx.Response(200, json=completion(tool_calls=[call, call]))

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        transport=httpx.MockTransport(handler),
    ) as client:
        with pytest.raises(ModelClientError, match="more than one"):
            await client.next_turn(request())


async def test_a_malformed_answer_is_a_model_error() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(200, json=completion(content="I cannot help with that."))

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        transport=httpx.MockTransport(handler),
    ) as client:
        with pytest.raises(ModelClientError, match="JSON object"):
            await client.next_turn(request())


async def test_a_5xx_response_is_retried_once() -> None:
    calls = 0

    def handler(request: httpx.Request) -> httpx.Response:
        nonlocal calls
        calls += 1
        if calls == 1:
            return httpx.Response(500)
        return httpx.Response(200, json=completion(content=ANSWER_OK))

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        transport=httpx.MockTransport(handler),
    ) as client:
        turn = await client.next_turn(request())

    assert calls == 2
    assert turn.answer is not None


async def test_the_api_key_is_redacted_from_error_details() -> None:
    key = "secret-key-value"

    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(401, text=f"bad key {key}")

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key=key,
        model="gpt-4o-mini",
        tools=tool_spec(),
        max_retries=0,
        transport=httpx.MockTransport(handler),
    ) as client:
        with pytest.raises(ModelClientError) as raised:
            await client.next_turn(request())

    assert key not in str(raised.value)


async def test_the_served_model_and_fingerprint_are_captured() -> None:
    def handler(http_request: httpx.Request) -> httpx.Response:
        body = completion(
            content=json.dumps(
                {"outcome": "answered", "answer": "Done.", "reason": None, "subject": None}
            )
        )
        body["model"] = "gpt-4o-mini-2024-07-18"
        body["system_fingerprint"] = "fp_abc"
        return httpx.Response(200, json=body)

    async with OpenAIModelClient(
        base_url="http://test/v1",
        api_key="test-key",
        model="gpt-4o-mini",
        tools=tool_spec(),
        transport=httpx.MockTransport(handler),
    ) as client:
        turn = await client.next_turn(request())

    assert turn.served_model == "gpt-4o-mini-2024-07-18"
    assert turn.system_fingerprint == "fp_abc"
