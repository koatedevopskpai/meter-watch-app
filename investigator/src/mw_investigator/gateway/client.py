from __future__ import annotations

import asyncio
from typing import Any

import httpx

from .models import Catalogue, ToolResult

READ_TOOLS = frozenset(
    {
        "list_properties",
        "get_property",
        "get_meter_readings",
        "find_abnormal_use",
        "get_portfolio_summary",
    }
)


class GatewayError(Exception):
    def __init__(
        self,
        message: str,
        *,
        status: int | None = None,
        detail: str | None = None,
    ) -> None:
        super().__init__(message)
        self.status = status
        self.detail = detail


class ServiceKeyRejected(GatewayError):
    """The gateway rejected the service identity. Fatal; never retry."""


class ToolNotAllowed(GatewayError):
    """The tool is outside the read-only allowlist, or the gateway denied it."""


class GatewayUnavailable(GatewayError):
    """The gateway is unreachable or returned a server error after retries."""


class RateLimited(GatewayError):
    def __init__(self, message: str, *, retry_after: float | None = None) -> None:
        super().__init__(message)
        self.retry_after = retry_after


class GatewayClient:
    """Read-only REST client for the Meter Watch MCP gateway."""

    def __init__(
        self,
        base_url: str,
        service_key: str = "",
        timeout: float = 30.0,
        max_retries: int = 1,
        transport: httpx.AsyncBaseTransport | None = None,
    ) -> None:
        self._service_key = service_key
        self._max_retries = max(0, max_retries)
        self._client = httpx.AsyncClient(
            base_url=base_url.rstrip("/"),
            timeout=httpx.Timeout(timeout),
            transport=transport,
        )

    async def list_tools(self) -> Catalogue:
        try:
            response = await self._client.get("/api/mcp/tools")
        except httpx.RequestError as exc:
            raise GatewayUnavailable("The gateway is unreachable.") from exc

        if response.status_code != httpx.codes.OK:
            raise GatewayUnavailable(
                f"GET /api/mcp/tools returned {response.status_code}.",
                status=response.status_code,
                detail=_detail(response),
            )

        return Catalogue.model_validate(_json(response))

    async def invoke(self, name: str, arguments: dict[str, Any]) -> ToolResult:
        if name not in READ_TOOLS:
            raise ToolNotAllowed(f"{name} is not in the read-only allowlist.")

        headers: dict[str, str] = {}
        if self._service_key:
            headers["Authorization"] = f"Bearer {self._service_key}"

        attempt = 0
        while True:
            attempt += 1
            try:
                response = await self._client.post(
                    f"/api/mcp/tools/{name}/invoke",
                    json={"arguments": arguments},
                    headers=headers,
                )
            except httpx.RequestError as exc:
                if attempt <= self._max_retries:
                    await asyncio.sleep(_backoff(attempt))
                    continue
                raise GatewayUnavailable("The gateway is unreachable.") from exc

            if response.status_code == httpx.codes.OK:
                return _tool_result(_json(response), name)

            if response.status_code == httpx.codes.UNAUTHORIZED:
                raise ServiceKeyRejected(
                    "The gateway rejected the service key.",
                    status=response.status_code,
                    detail=self._safe_detail(response),
                )

            if response.status_code == httpx.codes.FORBIDDEN:
                forbidden_detail = self._safe_detail(response)
                raise ToolNotAllowed(
                    forbidden_detail or "The gateway denied the tool.",
                    status=response.status_code,
                    detail=forbidden_detail,
                )

            if response.status_code == httpx.codes.TOO_MANY_REQUESTS:
                retry_after = _retry_after(response)
                if attempt <= self._max_retries:
                    await asyncio.sleep(retry_after)
                    continue
                raise RateLimited(
                    "The gateway rate limit was exhausted.",
                    retry_after=retry_after,
                )

            if response.status_code >= httpx.codes.INTERNAL_SERVER_ERROR:
                if attempt <= self._max_retries:
                    await asyncio.sleep(_backoff(attempt))
                    continue
                raise GatewayUnavailable(
                    f"The gateway returned {response.status_code}.",
                    status=response.status_code,
                    detail=self._safe_detail(response),
                )

            if response.status_code in {
                httpx.codes.BAD_REQUEST,
                httpx.codes.NOT_FOUND,
                httpx.codes.CONFLICT,
                httpx.codes.UNPROCESSABLE_ENTITY,
            }:
                return ToolResult(
                    tool=name,
                    is_error=True,
                    duration_ms=0,
                    result={
                        "error": self._safe_detail(response)
                        or f"the gateway returned {response.status_code}"
                    },
                )

            raise GatewayError(
                f"The gateway returned {response.status_code}.",
                status=response.status_code,
                detail=self._safe_detail(response),
            )

    async def aclose(self) -> None:
        await self._client.aclose()

    def _safe_detail(self, response: httpx.Response) -> str:
        detail = _detail(response)
        if self._service_key:
            detail = detail.replace(self._service_key, "[redacted]")
        return detail

    async def __aenter__(self) -> GatewayClient:
        return self

    async def __aexit__(self, *exc_info: object) -> None:
        await self.aclose()


def _json(response: httpx.Response) -> Any:
    try:
        return response.json()
    except ValueError as exc:
        raise GatewayError("The gateway returned invalid JSON.") from exc


def _tool_result(payload: Any, name: str) -> ToolResult:
    """Unwrap the MCP envelope to the structured payload the outputSchema describes.

    The gateway returns ``{tool, isError, durationMs, result: {content, structuredContent}}``.
    Live runs and replay must carry the same shape, so the client exposes structuredContent (or the
    error text when the tool failed), never the transport envelope.
    """
    if not isinstance(payload, dict):
        raise GatewayError("The gateway returned an unexpected tool payload.")

    tool = payload.get("tool")
    is_error = bool(payload.get("isError", False))
    duration_ms = payload.get("durationMs")
    result = payload.get("result")

    if isinstance(result, dict):
        structured = result.get("structuredContent")
        if structured is None:
            content = result.get("content")
            if isinstance(content, list):
                texts = [
                    part["text"]
                    for part in content
                    if isinstance(part, dict)
                    and part.get("type") == "text"
                    and isinstance(part.get("text"), str)
                ]
                structured = "\n".join(texts) if texts else result
            else:
                structured = result
    else:
        structured = result if result is not None else payload

    return ToolResult(
        tool=tool if isinstance(tool, str) and tool else name,
        is_error=is_error,
        duration_ms=int(duration_ms) if isinstance(duration_ms, int) else 0,
        result=structured,
    )


def _detail(response: httpx.Response) -> str:
    try:
        body = response.json()
    except ValueError:
        return response.text.strip()

    if isinstance(body, dict):
        for key in ("detail", "error"):
            value = body.get(key)
            if isinstance(value, str) and value:
                return value
    return response.text.strip()


def _retry_after(response: httpx.Response) -> float:
    header = response.headers.get("Retry-After")
    try:
        value = float(header) if header is not None else 1.0
    except ValueError:
        value = 1.0
    return min(max(value, 0.0), 10.0)


def _backoff(attempt: int) -> float:
    return min(0.25 * attempt, 2.0)
