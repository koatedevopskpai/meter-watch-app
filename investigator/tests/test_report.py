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


def test_live_evidence_counts_match_the_report() -> None:
    repo = Path(__file__).resolve().parents[2]
    payload = json.loads(
        (repo / "docs" / "evidence" / "investigator" / "live" / "run-1" / "report.json")
        .read_text(encoding="utf-8")
    )
    text = (
        repo / "docs" / "evidence" / "investigator" / "live" / "run-1" / "README.md"
    ).read_text(encoding="utf-8")

    results = payload["results"]
    should_pass = [result for result in results if not result["expectedFailure"]]
    controls = [result for result in results if result["expectedFailure"]]
    passed = sum(1 for result in should_pass if result["passed"])
    controls_passed = sum(1 for result in controls if result["passed"])
    checked = sum(result["numbersChecked"] for result in should_pass)
    grounded = sum(result["numbersGrounded"] for result in should_pass)

    assert f"{passed}/{len(should_pass)}" in text
    assert f"{controls_passed}/{len(controls)}" in text
    assert f"{grounded}/{checked}" in text
    assert f"${payload['totalCostUsd']:.6f}" in text


def test_baseline_evidence_counts_match_the_three_reports() -> None:
    repo = Path(__file__).resolve().parents[2]
    for name in ("baseline", "baseline-after", "baseline-post-scorer"):
        base = repo / "docs" / "evidence" / "investigator" / "live" / name
        text = (base / "README.md").read_text(encoding="utf-8")
        reports = [
            json.loads((base / f"run-{index}" / "report.json").read_text(encoding="utf-8"))
            for index in (1, 2, 3)
        ]

        for report in reports:
            results = report["results"]
            should_pass = [result for result in results if not result["expectedFailure"]]
            controls = [result for result in results if result["expectedFailure"]]
            passed = sum(1 for result in should_pass if result["passed"])
            controls_passed = sum(1 for result in controls if result["passed"])
            checked = sum(result["numbersChecked"] for result in should_pass)
            grounded = sum(result["numbersGrounded"] for result in should_pass)

            assert f"{passed}/27" in text
            assert f"{controls_passed}/8" in text
            assert f"{grounded}/{checked}" in text
            assert f"${report['totalCostUsd']:.6f}" in text

        assert f"${sum(report['totalCostUsd'] for report in reports):.6f}" in text


def test_the_report_lists_served_models_and_says_when_none_were_reported(tmp_path: Path) -> None:
    served = result("normal", passed=True, expected_failure=False).model_copy(
        update={
            "served_models": ["gpt-4o-mini-2024-07-18"],
            "system_fingerprints": ["fp_abc"],
        }
    )
    _, with_models = write_report(tmp_path / "a", report("live", [served]))
    _, without = write_report(
        tmp_path / "b",
        report("live", [result("normal", passed=True, expected_failure=False)]),
    )

    text = with_models.read_text(encoding="utf-8")
    assert "- Served models: gpt-4o-mini-2024-07-18" in text
    assert "- System fingerprints: fp_abc" in text
    assert "- Served models: not reported" in without.read_text(encoding="utf-8")
