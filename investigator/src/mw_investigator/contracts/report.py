from __future__ import annotations

from datetime import datetime
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field

from .case import Outcome


class ReportModel(BaseModel):
    model_config = ConfigDict(extra="forbid", populate_by_name=True)


class CheckResult(ReportModel):
    name: str
    passed: bool
    detail: str | None = None


class CaseResult(ReportModel):
    case_id: str = Field(alias="caseId")
    passed: bool
    checks: list[CheckResult]
    numbers_checked: int = Field(alias="numbersChecked", ge=0)
    numbers_grounded: int = Field(alias="numbersGrounded", ge=0)
    citations_checked: int = Field(default=0, alias="citationsChecked", ge=0)
    citations_valid: int = Field(default=0, alias="citationsValid", ge=0)
    tool_calls: int = Field(default=0, alias="toolCalls", ge=0)
    duplicate_calls: int = Field(default=0, alias="duplicateCalls", ge=0)
    served_models: list[str] = Field(default_factory=list, alias="servedModels")
    system_fingerprints: list[str] = Field(default_factory=list, alias="systemFingerprints")
    steps: int = Field(default=0, ge=0)
    prompt_tokens: int = Field(default=0, alias="promptTokens", ge=0)
    completion_tokens: int = Field(default=0, alias="completionTokens", ge=0)
    duration_ms: int = Field(default=0, alias="durationMs", ge=0)
    cost_usd: float = Field(default=0.0, alias="costUsd", ge=0)
    expected_outcome: Outcome = Field(default="answered", alias="expectedOutcome")
    actual_outcome: Outcome = Field(default="answered", alias="actualOutcome")
    expected_failure: bool = Field(default=False, alias="expectedFailure")


class RunReport(ReportModel):
    mode: Literal["replay", "live"]
    generated_at: datetime = Field(alias="generatedAt")
    commit: str
    model: str
    results: list[CaseResult]
    pricing_hash: str | None = Field(default=None, alias="pricingHash")
    cost_basis: Literal["replay", "live"] = Field(default="live", alias="costBasis")
    total_cost_usd: float = Field(default=0.0, alias="totalCostUsd", ge=0)
    false_abstentions: int = Field(default=0, alias="falseAbstentions", ge=0)
    false_answers: int = Field(default=0, alias="falseAnswers", ge=0)

    def to_json(self) -> str:
        return self.model_dump_json(by_alias=True, exclude_none=True)
