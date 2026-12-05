from __future__ import annotations

from typing import Any

from mw_investigator.agent.models import ToolObservation
from mw_investigator.contracts.case import EvalCase
from mw_investigator.contracts.oracle import OracleAnomaly, OracleSnapshot
from mw_investigator.eval.scoring import (
    AnswerNumber,
    Evidence,
    answer_contains,
    expected_literals,
    extract_numbers,
    score_case,
)


def build_case(
    oracle: dict[str, Any] | None = None,
    expect: dict[str, Any] | None = None,
    question: str = "How many?",
) -> EvalCase:
    return EvalCase.model_validate(
        {
            "id": "test-case",
            "question": question,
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

    assert any(check.name == "outcome" and not check.passed for check in result.checks)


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


def test_numeric_literals_match_on_boundaries() -> None:
    assert not answer_contains("15", "5")
    assert not answer_contains("13", "3")
    assert answer_contains("1,880 kWh", "1880")
    assert answer_contains("+23.1%", "23.1")


def test_a_percentage_from_two_separate_tool_results_is_not_grounded() -> None:
    evidence = Evidence.from_tool_results([{"value": 100}, {"value": 120}], "q")

    assert not evidence.is_grounded(AnswerNumber(raw="20%", value=20.0, is_percent=True))


def test_a_percentage_from_two_items_is_not_grounded() -> None:
    evidence = Evidence.from_tool_results(
        [{"items": [{"value": 100}, {"value": 120}]}],
        "q",
    )

    assert not evidence.is_grounded(AnswerNumber(raw="20%", value=20.0, is_percent=True))


def test_a_percentage_from_one_item_is_grounded() -> None:
    evidence = Evidence.from_tool_results([{"previous": 100, "latest": 120}], "q")

    assert evidence.is_grounded(AnswerNumber(raw="20%", value=20.0, is_percent=True))


def test_a_value_only_meter_answer_passes() -> None:
    case = build_case(
        oracle={"kind": "meter_reading", "serial": "E-1003"},
        question="What is the latest reading for E-1003?",
    )

    result = score_case(
        case,
        answer="The latest reading is 1880 kWh.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_meter_readings"],
        tool_results=[{"meterId": "m-1", "items": [{"value": 1880.0}]}],
        oracle=OracleSnapshot(latestValue=1880.0),
    )

    assert result.passed, [check for check in result.checks if not check.passed]


def test_a_water_question_rejects_gas_readings() -> None:
    case = build_case(question="What are the readings for Elm House's water meter?")
    tool_results = [
        {"id": "m-gas", "serialNumber": "G-2003", "utilityType": "Gas"},
        {
            "meterId": "m-gas",
            "items": [{"value": 640.0}],
            "count": 1,
            "truncated": False,
        },
    ]

    result = score_case(
        case,
        answer="The readings are 640 m3.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_property", "get_meter_readings"],
        tool_results=tool_results,
        oracle=OracleSnapshot(),
    )

    assert any(
        check.name == "utility-match" and not check.passed for check in result.checks
    )


def test_a_water_question_accepts_water_readings() -> None:
    case = build_case(question="What are the readings for the water meter?")
    tool_results = [
        {"id": "m-water", "serialNumber": "W-3002", "utilityType": "Water"},
        {
            "meterId": "m-water",
            "items": [{"value": 207.9}],
            "count": 1,
            "truncated": False,
        },
    ]

    result = score_case(
        case,
        answer="The reading is 207.9 m3.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_property", "get_meter_readings"],
        tool_results=tool_results,
        oracle=OracleSnapshot(),
    )

    assert result.passed, [check for check in result.checks if not check.passed]


def test_a_two_utility_question_accepts_either_utility() -> None:
    case = build_case(question="Compare the water and gas readings.")
    tool_results = [
        {"id": "m-gas", "serialNumber": "G-2003", "utilityType": "Gas"},
        {
            "meterId": "m-gas",
            "items": [{"value": 640.0}],
            "count": 1,
            "truncated": False,
        },
    ]

    result = score_case(
        case,
        answer="The gas reading is 640 m3.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_property", "get_meter_readings"],
        tool_results=tool_results,
        oracle=OracleSnapshot(),
    )

    assert result.passed, [check for check in result.checks if not check.passed]


def test_number_words_match_numeric_literals() -> None:
    assert answer_contains("There is one electricity meter above baseline.", "1")
    assert answer_contains("There are two meters.", "2")
    assert not answer_contains("There is one meter.", "2")


def test_utility_check_skips_a_non_reading_question() -> None:
    case = build_case(question="Which water meter is at Northgate Court?")
    tool_results = [
        {"id": "m-gas", "serialNumber": "G-2001", "utilityType": "Gas"},
        {
            "meterId": "m-gas",
            "items": [{"value": 980.0}],
            "count": 1,
            "truncated": False,
        },
    ]

    result = score_case(
        case,
        answer="The water meter is W-3001.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_property", "get_meter_readings"],
        tool_results=tool_results,
        oracle=OracleSnapshot(),
    )

    check = next(check for check in result.checks if check.name == "utility-match")
    assert check.passed
    assert "does not ask for readings" in (check.detail or "")


def test_utility_check_reports_when_it_is_skipped() -> None:
    case = build_case(question="How many meters are there?")

    result = score_case(
        case,
        answer="There are 7.",
        abstain=False,
        stop_reason="completed",
        tool_names=["list_properties"],
        tool_results=[{"count": 3, "items": []}],
        oracle=OracleSnapshot(),
    )

    check = next(check for check in result.checks if check.name == "utility-match")
    assert check.passed
    assert "skipped" in (check.detail or "")


def test_unmapped_readings_are_visible_as_a_failure() -> None:
    case = build_case(question="What are the readings for the water meter?")

    result = score_case(
        case,
        answer="The reading is 640 m3.",
        abstain=False,
        stop_reason="completed",
        tool_names=["get_meter_readings"],
        tool_results=[
            {
                "meterId": "m-unknown",
                "items": [{"value": 640.0}],
                "count": 1,
                "truncated": False,
            }
        ],
        oracle=OracleSnapshot(),
    )

    check = next(check for check in result.checks if check.name == "utility-match")
    assert not check.passed
    assert "no meter metadata" in (check.detail or "")


def test_a_checked_none_answer_passes_with_evidence_and_subject() -> None:
    case = build_case(
        expect={
            "outcome": "checked_none",
            "subject": "gas anomaly",
            "absenceEvidence": ["find_abnormal_use"],
        },
        question="Which meter has the gas anomaly?",
    )

    result = score_case(
        case,
        answer="No gas anomaly is flagged.",
        abstain=True,
        outcome="checked_none",
        subject="gas anomaly",
        stop_reason="completed",
        tool_names=["find_abnormal_use"],
        tool_results=[{"items": [], "count": 0, "truncated": False}],
        tool_observations=[
            ToolObservation(
                name="find_abnormal_use",
                arguments={"utility": "Gas"},
                is_error=False,
                result={"items": [], "count": 0, "truncated": False},
            )
        ],
        oracle=OracleSnapshot(),
    )

    assert result.passed, [check for check in result.checks if not check.passed]


def test_a_checked_none_answer_needs_the_question_filter() -> None:
    case = build_case(
        expect={
            "outcome": "checked_none",
            "subject": "gas anomaly",
            "absenceEvidence": ["find_abnormal_use"],
        },
        question="Which meter has the gas anomaly?",
    )

    result = score_case(
        case,
        answer="No gas anomaly is flagged.",
        abstain=True,
        outcome="checked_none",
        subject="gas anomaly",
        stop_reason="completed",
        tool_names=["find_abnormal_use"],
        tool_results=[{"items": [], "count": 0, "truncated": False}],
        tool_observations=[
            ToolObservation(
                name="find_abnormal_use",
                arguments={},
                is_error=False,
                result={"items": [], "count": 0, "truncated": False},
            )
        ],
        oracle=OracleSnapshot(),
    )

    assert any(
        check.name == "absence-evidence" and not check.passed
        for check in result.checks
    )


def test_a_missing_subject_fails_an_absence_answer() -> None:
    case = build_case(
        expect={
            "outcome": "not_found",
            "subject": "Harbour View",
            "absenceEvidence": ["list_properties"],
        },
        question="How many meters are at Harbour View?",
    )

    result = score_case(
        case,
        answer="Harbour View is not in the portfolio.",
        abstain=True,
        outcome="not_found",
        subject="Elm House",
        stop_reason="completed",
        tool_names=["list_properties"],
        tool_results=[{"items": [], "count": 0, "truncated": False}],
        tool_observations=[
            ToolObservation(
                name="list_properties",
                arguments={},
                is_error=False,
                result={"items": [], "count": 0, "truncated": False},
            )
        ],
        oracle=OracleSnapshot(),
    )

    assert any(check.name == "subject" and not check.passed for check in result.checks)


def test_a_category_subject_can_use_the_key_token() -> None:
    case = build_case(
        expect={
            "outcome": "checked_none",
            "subject": "gas anomaly",
            "absenceEvidence": ["find_abnormal_use"],
        },
        question="Which meter has the gas anomaly?",
    )

    result = score_case(
        case,
        answer="No gas anomaly is flagged.",
        abstain=True,
        outcome="checked_none",
        subject="gas meters",
        stop_reason="completed",
        tool_names=["find_abnormal_use"],
        tool_results=[{"items": [], "count": 0, "truncated": False}],
        tool_observations=[
            ToolObservation(
                name="find_abnormal_use",
                arguments={"utility": "Gas"},
                is_error=False,
                result={"items": [], "count": 0, "truncated": False},
            )
        ],
        oracle=OracleSnapshot(),
    )

    assert result.passed, [check for check in result.checks if not check.passed]


def test_truncated_evidence_cannot_prove_absence() -> None:
    case = build_case(
        expect={
            "outcome": "not_found",
            "subject": "Harbour View",
            "absenceEvidence": ["list_properties"],
        },
        question="How many meters are at Harbour View?",
    )

    result = score_case(
        case,
        answer="Harbour View is not in the portfolio.",
        abstain=True,
        outcome="not_found",
        subject="Harbour View",
        stop_reason="completed",
        tool_names=["list_properties"],
        tool_results=[{"items": [], "count": 0, "truncated": True}],
        tool_observations=[
            ToolObservation(
                name="list_properties",
                arguments={},
                is_error=False,
                result={"items": [], "count": 0, "truncated": True},
            )
        ],
        oracle=OracleSnapshot(),
    )

    assert any(
        check.name == "absence-evidence" and not check.passed
        for check in result.checks
    )


def test_clarify_must_ask_a_question() -> None:
    case = build_case(
        expect={"outcome": "clarify"},
        question="Which meter is high?",
    )

    result = score_case(
        case,
        answer="E-1001 and W-3002 are high.",
        abstain=True,
        outcome="clarify",
        stop_reason="completed",
        tool_names=["find_abnormal_use"],
        tool_results=[{"items": [], "truncated": False}],
        oracle=OracleSnapshot(),
    )

    assert any(
        check.name == "clarify-question" and not check.passed for check in result.checks
    )


def test_answered_mentions_only_apply_when_the_model_answers() -> None:
    case = build_case(
        expect={
            "outcome": "clarify",
            "accept": ["answered"],
            "answeredMentions": ["E-1001", "W-3002"],
        },
        question="Which meter is high?",
    )

    result = score_case(
        case,
        answer="E-1001 is high.",
        abstain=False,
        outcome="answered",
        stop_reason="completed",
        tool_names=["find_abnormal_use"],
        tool_results=[{"items": [], "truncated": False}],
        oracle=OracleSnapshot(),
    )

    assert any(
        check.name == "mentions:W-3002" and not check.passed
        for check in result.checks
    )
