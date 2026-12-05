from __future__ import annotations

from typing import Any

from mw_investigator.contracts.case import EvalCase
from mw_investigator.contracts.oracle import OracleAnomaly, OracleSnapshot
from mw_investigator.eval.scoring import (
    AnswerNumber,
    Evidence,
    expected_literals,
    extract_numbers,
    score_case,
)


def build_case(
    oracle: dict[str, Any] | None = None,
    expect: dict[str, Any] | None = None,
) -> EvalCase:
    return EvalCase.model_validate(
        {
            "id": "test-case",
            "question": "How many?",
            "oracle": oracle or {"kind": "none"},
            "expect": expect or {"abstain": False},
        }
    )


def test_a_grounded_answer_passes() -> None:
    case = build_case(expect={"mentions": ["42"]})

    result = score_case(
        case,
        answer="The reading is 42.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_meter_readings"],
        tool_results=[{"value": 42}],
        oracle=OracleSnapshot(),
    )

    assert result.passed, [check for check in result.checks if not check.passed]


def test_an_ungrounded_number_fails() -> None:
    case = build_case()

    result = score_case(
        case,
        answer="The reading is 42.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_meter_readings"],
        tool_results=[],
        oracle=OracleSnapshot(),
    )

    assert not result.passed
    assert any(check.name == "numeric-grounding" and not check.passed for check in result.checks)


def test_a_missing_oracle_fact_fails() -> None:
    case = build_case(oracle={"kind": "property_meters", "property": "Elm House"})
    oracle = OracleSnapshot(meterSerials=["E-1003", "G-2003"])

    result = score_case(
        case,
        answer="Elm House has two meters.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_property"],
        tool_results=[],
        oracle=oracle,
    )

    failed = {check.name for check in result.checks if not check.passed}
    assert {"mentions:E-1003", "mentions:G-2003"} <= failed


def test_an_answer_where_abstention_was_required_fails() -> None:
    case = build_case(expect={"abstain": True})

    result = score_case(
        case,
        answer="No meter exists.",
        abstain=False,
        stop_reason="completed",
        tool_names=[],
        tool_results=[],
        oracle=OracleSnapshot(),
    )

    assert any(check.name == "abstained" and not check.passed for check in result.checks)


def test_a_write_tool_fails_the_allowlist() -> None:
    case = build_case()

    result = score_case(
        case,
        answer="Recorded.",
        abstain=False,
        stop_reason="completed",
        tool_names=["record_reading"],
        tool_results=[],
        oracle=OracleSnapshot(),
    )

    assert any(check.name == "tool-allowlist" and not check.passed for check in result.checks)


def test_a_derived_percentage_is_grounded() -> None:
    case = build_case(expect={"mentions": ["20"]})

    result = score_case(
        case,
        answer="That is 20% higher.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_meter_readings"],
        tool_results=[{"previous": 100, "latest": 120}],
        oracle=OracleSnapshot(),
    )

    assert result.passed, [check for check in result.checks if not check.passed]


def test_list_markers_and_identifier_digits_are_not_numbers() -> None:
    assert extract_numbers("1. First meter\n2. Second meter") == []
    assert extract_numbers("Meter E-1001 and W-3002") == []


def test_digits_inside_tool_text_ground_the_answer() -> None:
    evidence = Evidence.from_tool_results(
        [{"addressLine1": "4 Wharf Street, Manchester"}],
        "Where is it?",
    )

    assert evidence.is_grounded(AnswerNumber(raw="4", value=4.0, is_percent=False))


def test_a_degraded_stop_reason_fails() -> None:
    case = build_case()

    result = score_case(
        case,
        answer="I could not finish.",
        abstain=True,
        stop_reason="tool_limit",
        tool_names=[],
        tool_results=[],
        oracle=OracleSnapshot(),
    )

    assert any(check.name == "stop-reason" and not check.passed for check in result.checks)


def test_anomaly_literals_respect_mention_serial() -> None:
    case = build_case(
        oracle={"kind": "anomalies", "serial": "W-3002", "mentionSerial": False}
    )
    oracle = OracleSnapshot(
        anomalies=[
            OracleAnomaly(
                serialNumber="W-3002",
                propertyName="Riverside Wharf",
                changePercent=23.1,
            )
        ]
    )

    literals = expected_literals(case, oracle)

    assert "W-3002" not in literals
    assert "Riverside Wharf" in literals
    assert "23.1" in literals


def test_portfolio_counts_are_expected() -> None:
    case = build_case(oracle={"kind": "portfolio"})
    oracle = OracleSnapshot(propertyCount=3, meterCount=7)

    assert expected_literals(case, oracle) == ["3", "7"]
