from __future__ import annotations

import json
from datetime import UTC, datetime
from pathlib import Path

import jsonschema
import pytest
from pydantic import ValidationError

from mw_investigator.cli import live_cases
from mw_investigator.contracts.case import EvalCase
from mw_investigator.contracts.report import CaseResult, CheckResult, RunReport

REPO = Path(__file__).resolve().parents[2]
CASE_SCHEMA = json.loads((REPO / "evals" / "contracts" / "case.schema.json").read_text())
REPORT_SCHEMA = json.loads((REPO / "evals" / "contracts" / "report.schema.json").read_text())
CASE_VALIDATOR = jsonschema.Draft202012Validator(CASE_SCHEMA)
REPORT_VALIDATOR = jsonschema.Draft202012Validator(REPORT_SCHEMA)
CASES = sorted((REPO / "investigator" / "cases").glob("*.json"))


def test_schemas_are_valid() -> None:
    jsonschema.Draft202012Validator.check_schema(CASE_SCHEMA)
    jsonschema.Draft202012Validator.check_schema(REPORT_SCHEMA)


@pytest.mark.parametrize("path", CASES, ids=lambda path: path.stem)
def test_sample_cases_match_the_schema_and_model(path: Path) -> None:
    payload = json.loads(path.read_text())

    CASE_VALIDATOR.validate(payload)

    case = EvalCase.model_validate(payload)
    dumped = case.model_dump(by_alias=True, exclude_none=True)
    CASE_VALIDATOR.validate(dumped)


def test_aliases_are_preserved_for_the_model() -> None:
    payload = json.loads((REPO / "investigator" / "cases" / "anomaly-water.json").read_text())

    case = EvalCase.model_validate(payload)

    assert case.oracle.mention_serial is False
    assert case.expect.max_tool_calls == 6
    assert case.investigator is not None
    assert case.investigator.max_steps == 12


def test_an_extra_field_is_rejected() -> None:
    payload = json.loads((REPO / "investigator" / "cases" / "portfolio-count.json").read_text())
    payload["unexpected"] = True

    assert list(CASE_VALIDATOR.iter_errors(payload))
    with pytest.raises(ValidationError):
        EvalCase.model_validate(payload)


@pytest.mark.parametrize(
    ("kind", "missing"),
    [("meter_reading", "serial"), ("property_meters", "property")],
)
def test_oracle_requires_its_lookup_key(kind: str, missing: str) -> None:
    payload = {
        "id": "missing-key",
        "question": "q",
        "oracle": {"kind": kind},
        "expect": {"abstain": False},
    }

    errors = list(CASE_VALIDATOR.iter_errors(payload))
    assert any(missing in error.message for error in errors)
    with pytest.raises(ValidationError):
        EvalCase.model_validate(payload)


def test_report_round_trips_through_the_schema() -> None:
    report = RunReport(
        mode="replay",
        generated_at=datetime(2026, 12, 5, tzinfo=UTC),
        commit="abc1234",
        model="recorded",
        cost_basis="replay",
        results=[
            CaseResult(
                case_id="portfolio-count",
                passed=True,
                checks=[CheckResult(name="numeric-grounding", passed=True, detail="2/2")],
                numbers_checked=2,
                numbers_grounded=2,
                steps=2,
                duration_ms=10,
            )
        ],
    )

    payload = json.loads(report.to_json())

    REPORT_VALIDATOR.validate(payload)
    assert payload["results"][0]["caseId"] == "portfolio-count"
    assert payload["results"][0]["numbersGrounded"] == 2
    assert payload["costBasis"] == "replay"


def test_replay_only_controls_are_excluded_from_live_all_case_runs() -> None:
    normal = EvalCase.model_validate(
        {
            "id": "normal-case",
            "question": "How many?",
            "oracle": {"kind": "none"},
            "expect": {},
        }
    )
    replay_only = EvalCase.model_validate(
        {
            "id": "replay-only-case",
            "question": "How many?",
            "oracle": {"kind": "none"},
            "expect": {},
            "investigator": {"replayOnly": True},
        }
    )

    assert live_cases([normal, replay_only], explicitly_selected=False) == [normal]
    assert live_cases([normal, replay_only], explicitly_selected=True) == [
        normal,
        replay_only,
    ]


def test_the_tool_error_control_is_marked_replay_only() -> None:
    payload = json.loads(
        (REPO / "investigator" / "cases" / "expected-fail-tool-error.json").read_text()
    )
    case = EvalCase.model_validate(payload)

    assert case.investigator is not None
    assert case.investigator.replay_only is True
