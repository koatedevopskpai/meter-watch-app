from __future__ import annotations

from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, model_validator

OracleKind = Literal["none", "portfolio", "anomalies", "meter_reading", "property_meters"]
Tier = Literal["single_tool", "multi_tool", "retrieval", "durable"]
Outcome = Literal["answered", "checked_none", "not_found", "cannot_answer", "clarify"]


class ContractModel(BaseModel):
    model_config = ConfigDict(extra="forbid", populate_by_name=True, str_strip_whitespace=True)


class Oracle(ContractModel):
    kind: OracleKind
    serial: str | None = None
    property: str | None = None
    mention_serial: bool = Field(default=True, alias="mentionSerial")

    @model_validator(mode="after")
    def _require_lookup_key(self) -> Oracle:
        if self.kind == "meter_reading" and not self.serial:
            raise ValueError("oracle.kind=meter_reading requires serial")
        if self.kind == "property_meters" and not self.property:
            raise ValueError("oracle.kind=property_meters requires property")
        return self


class Expect(ContractModel):
    abstain: bool = False
    outcome: Outcome | None = None
    accept: list[Outcome] = Field(default_factory=list)
    subject: str | None = None
    absence_evidence: list[str] = Field(default_factory=list, alias="absenceEvidence")
    answered_mentions: list[str] = Field(default_factory=list, alias="answeredMentions")
    mentions: list[str] = Field(default_factory=list)
    excludes: list[str] = Field(default_factory=list)
    max_tool_calls: int = Field(default=6, alias="maxToolCalls", ge=0)

    @model_validator(mode="after")
    def _derive_outcome(self) -> Expect:
        if self.outcome is None:
            self.outcome = "cannot_answer" if self.abstain else "answered"
        return self


class InvestigatorOptions(ContractModel):
    tier: Tier | None = None
    max_steps: int = Field(default=12, alias="maxSteps", ge=1)
    max_wall_seconds: int = Field(default=90, alias="maxWallSeconds", ge=1)
    max_tokens: int | None = Field(default=None, ge=1)
    max_cost_usd: float | None = Field(default=None, alias="maxCostUsd", ge=0)
    expected_failure: bool = Field(default=False, alias="expectedFailure")
    replay_only: bool = Field(default=False, alias="replayOnly")


class EvalCase(ContractModel):
    id: str = Field(pattern=r"^[a-z0-9][a-z0-9-]{2,63}$")
    question: str = Field(min_length=1)
    oracle: Oracle
    expect: Expect
    investigator: InvestigatorOptions | None = None
