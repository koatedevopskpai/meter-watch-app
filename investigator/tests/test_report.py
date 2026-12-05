from __future__ import annotations

import json
from datetime import UTC, datetime
from pathlib import Path

from jsonschema import Draft202012Validator

from mw_investigator.contracts.report import CaseResult, CheckResult, RunReport
from mw_investigator.eval.report import write_report


def result(case_id: str, *, passed: bool, expected_failure: bool) -> CaseResult:
    return CaseResult(
        caseId=case_id,
        passed=passed,
        checks=[CheckResult(name="check", passed=passed)],
        numbersChecked=0,
        numbersGrounded=0,
        expectedFailure=expected_failure,
    )


def report(mode: str, results: list[CaseResult]) -> RunReport:
    return RunReport(
        mode=mode,  # type: ignore[arg-type]
        generatedAt=datetime.now(UTC),
        commit="abc1234",
        model="gpt-test",
        results=results,
        pricingHash="hash",
        costBasis="live" if mode == "live" else "replay",
        totalCostUsd=0.01,
    )


def test_live_controls_are_informational(tmp_path: Path) -> None:
    _, markdown = write_report(
        tmp_path,
        report(
            "live",
            [
                result("normal", passed=True, expected_failure=False),
                result("control-pass", passed=True, expected_failure=True),
                result("control-fail", passed=False, expected_failure=True),
            ],
        ),
    )

    text = markdown.read_text(encoding="utf-8")
    assert "- Should pass: 1/1 passed" in text
    assert "- Controls: 1 passed, 1 reproduced the failure" in text
    assert "| control-pass | CONTROL PASS |" in text
    assert "| control-fail | CONTROL FAIL |" in text
    assert "UNEXPECTED PASS" not in text


def test_replay_keeps_the_expected_failure_labels(tmp_path: Path) -> None:
    _, markdown = write_report(
        tmp_path,
        report(
            "replay",
            [
                result("normal", passed=True, expected_failure=False),
                result("control-fail", passed=False, expected_failure=True),
                result("control-pass", passed=True, expected_failure=True),
            ],
        ),
    )

    text = markdown.read_text(encoding="utf-8")
    assert "- Expected failures: 1/2 failed as intended" in text
    assert "| control-fail | EXPECTED FAIL |" in text
    assert "| control-pass | UNEXPECTED PASS |" in text


def test_the_committed_live_report_validates() -> None:
    repo = Path(__file__).resolve().parents[2]
    schema = json.loads(
        (repo / "evals" / "contracts" / "report.schema.json").read_text(encoding="utf-8")
    )
    payload = json.loads(
        (repo / "docs" / "evidence" / "investigator" / "live" / "run-1" / "report.json")
        .read_text(encoding="utf-8")
    )

    Draft202012Validator(schema).validate(payload)
    assert payload["mode"] == "live"
    assert payload["model"] == "gpt-4o-mini"
    assert payload["totalCostUsd"] > 0
