from __future__ import annotations

from typing import Any

from pydantic import BaseModel, ConfigDict, Field


class GatewayModel(BaseModel):
    model_config = ConfigDict(extra="ignore", populate_by_name=True)


class ToolSummary(GatewayModel):
    name: str
    description: str = ""
    read_only: bool = Field(default=True, alias="readOnly")
    input_schema: dict[str, Any] | None = Field(default=None, alias="inputSchema")


class Catalogue(GatewayModel):
    server: dict[str, Any] = Field(default_factory=dict)
    tools: list[ToolSummary] = Field(default_factory=list)
    writes_enabled: bool = Field(default=False, alias="writesEnabled")
    chat_enabled: bool = Field(default=False, alias="chatEnabled")


class ToolResult(GatewayModel):
    tool: str
    is_error: bool = Field(alias="isError")
    duration_ms: int = Field(alias="durationMs")
    result: Any = Field(default_factory=dict)
