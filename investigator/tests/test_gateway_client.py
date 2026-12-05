from __future__ import annotations

import json
from typing import Any

import httpx
import pytest

from mw_investigator.gateway.client import (
    GatewayClient,
    GatewayError,
    GatewayUnavailable,
    RateLimited,
    ServiceKeyRejected,
    ToolNotAllowed,
)


def catalogue() -> dict[str, Any]:
    return {
        "server": {"name": "meter-watch", "version": "0.1.0"},
        "tools": [
            {"name": "find_abnormal_use", "description": "anomalies", "readOnly": True},
            {"name": "preview_reading", "description": "write", "readOnly": False},
        ],
        "writesEnabled": False,
        "chatEnabled": False,
    }


def result_payload() -> dict[str, Any]:
    return {
        "tool": "find_abnormal_use",
        "isError": False,
        "durationMs": 7,
        "result": {
            "content": [{"type": "text", "text": "find_abnormal_use: 1 anomaly."}],
            "structuredContent": {"items": [{"serialNumber": "E-1001"}], "count": 1},
            "isError": False,
        },
        "transcript": {"request": {}, "response": {}},
    }


async def test_list_tools_parses_the_catalogue() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        assert request.method == "GET"
        assert request.url.path == "/api/mcp/tools"
        return httpx.Response(200, json=catalogue())

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        parsed = await client.list_tools()

    assert [tool.name for tool in parsed.tools] == ["find_abnormal_use", "preview_reading"]
    assert parsed.tools[1].read_only is False
    assert parsed.chat_enabled is False


async def test_invoke_sends_the_bearer_key_and_body() -> None:
    seen: dict[str, Any] = {}

    def handler(request: httpx.Request) -> httpx.Response:
        seen["authorization"] = request.headers.get("Authorization")
        seen["body"] = json.loads(request.content)
        return httpx.Response(200, json=result_payload())

    async with GatewayClient(
        "http://test",
        service_key="service-key-32-characters-minimum-value",
        transport=httpx.MockTransport(handler),
    ) as client:
        result = await client.invoke("find_abnormal_use", {"utility": "Water"})

    assert seen["authorization"] == "Bearer service-key-32-characters-minimum-value"
    assert seen["body"] == {"arguments": {"utility": "Water"}}
    assert result.is_error is False
    assert result.duration_ms == 7
    assert result.result == {"items": [{"serialNumber": "E-1001"}], "count": 1}


async def test_no_key_omits_the_authorization_header() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        assert request.headers.get("Authorization") is None
        return httpx.Response(200, json=result_payload())

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        await client.invoke("find_abnormal_use", {})


async def test_an_error_envelope_falls_back_to_the_text_content() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(
            200,
            json={
                "tool": "find_abnormal_use",
                "isError": True,
                "durationMs": 2,
                "result": {
                    "content": [{"type": "text", "text": "upstream unavailable"}],
                    "isError": True,
                },
            },
        )

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        result = await client.invoke("find_abnormal_use", {})

    assert result.is_error is True
    assert result.result == "upstream unavailable"


async def test_a_bad_tool_request_is_returned_as_an_error_result() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(400, json={"detail": "meterId must be a uuid"})

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        result = await client.invoke("get_meter_readings", {"meterId": "E-1003"})

    assert result.is_error is True
    assert result.result == {"error": "meterId must be a uuid"}


async def test_a_non_object_payload_is_a_gateway_error() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(200, json=["not", "an", "envelope"])

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        with pytest.raises(GatewayError):
            await client.invoke("find_abnormal_use", {})


async def test_401_is_fatal_without_a_retry() -> None:
    calls = 0

    def handler(request: httpx.Request) -> httpx.Response:
        nonlocal calls
        calls += 1
        return httpx.Response(401, json={"error": "unauthorized"})

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        with pytest.raises(ServiceKeyRejected):
            await client.invoke("find_abnormal_use", {})

    assert calls == 1


async def test_429_retries_after_the_header() -> None:
    calls = 0

    def handler(request: httpx.Request) -> httpx.Response:
        nonlocal calls
        calls += 1
        if calls == 1:
            return httpx.Response(429, headers={"Retry-After": "0"})
        return httpx.Response(200, json=result_payload())

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        result = await client.invoke("find_abnormal_use", {})

    assert calls == 2
    assert result.tool == "find_abnormal_use"


async def test_exhausted_429_is_rate_limited() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(429, headers={"Retry-After": "0"})

    async with GatewayClient(
        "http://test",
        max_retries=0,
        transport=httpx.MockTransport(handler),
    ) as client:
        with pytest.raises(RateLimited):
            await client.invoke("find_abnormal_use", {})


async def test_5xx_retries_once() -> None:
    calls = 0

    def handler(request: httpx.Request) -> httpx.Response:
        nonlocal calls
        calls += 1
        if calls == 1:
            return httpx.Response(500)
        return httpx.Response(200, json=result_payload())

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        await client.invoke("find_abnormal_use", {})

    assert calls == 2


async def test_exhausted_5xx_is_unavailable() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(503)

    async with GatewayClient(
        "http://test",
        max_retries=0,
        transport=httpx.MockTransport(handler),
    ) as client:
        with pytest.raises(GatewayUnavailable):
            await client.invoke("find_abnormal_use", {})


async def test_a_write_tool_is_rejected_before_any_request() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        raise AssertionError("no request should be sent for a write tool")

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        with pytest.raises(ToolNotAllowed):
            await client.invoke("preview_reading", {})


async def test_a_network_error_retries() -> None:
    calls = 0

    def handler(request: httpx.Request) -> httpx.Response:
        nonlocal calls
        calls += 1
        if calls == 1:
            raise httpx.ConnectError("boom", request=request)
        return httpx.Response(200, json=result_payload())

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        await client.invoke("find_abnormal_use", {})

    assert calls == 2


async def test_invalid_json_is_a_gateway_error() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(200, text="not json")

    async with GatewayClient("http://test", transport=httpx.MockTransport(handler)) as client:
        with pytest.raises(GatewayError):
            await client.invoke("find_abnormal_use", {})


async def test_the_service_key_is_redacted_from_exception_details() -> None:
    key = "service-key-32-characters-minimum-value"

    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(403, json={"detail": f"denied for {key}"})

    async with GatewayClient(
        "http://test",
        service_key=key,
        transport=httpx.MockTransport(handler),
    ) as client:
        with pytest.raises(ToolNotAllowed) as raised:
            await client.invoke("find_abnormal_use", {})

    assert key not in str(raised.value)
    assert key not in (raised.value.detail or "")
