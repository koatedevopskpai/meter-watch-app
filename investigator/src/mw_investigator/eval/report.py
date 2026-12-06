from __future__ import annotations

from pathlib import Path

from ..contracts.report import CaseResult, RunReport

_OUTCOMES = ["answered", "checked_none", "not_found", "cannot_answer", "clarify"]


def false_rates(results: list[CaseResult]) -> tuple[int, int, int, int]:
    """Return false abstentions/denominator and false answers/denominator."""
    should_pass = [result for result in results if not result.expected_failure]
    false_abstentions = sum(
        1
        for result in should_pass
        if result.expected_outcome == "answered"
        and result.actual_outcome in {"cannot_answer", "clarify"}
    )
    answered_expected = sum(
        1 for result in should_pass if result.expected_outcome == "answered"
    )
    false_answers = sum(
        1
        for result in should_pass
        if result.expected_outcome in {"not_found", "cannot_answer", "clarify"}
        and result.actual_outcome == "answered"
    )
    non_answer_expected = sum(
        1
        for result in should_pass
        if result.expected_outcome in {"not_found", "cannot_answer", "clarify"}
    )
    return false_abstentions, answered_expected, false_answers, non_answer_expected


def write_report(out: Path, report: RunReport) -> tuple[Path, Path]:
    out.mkdir(parents=True, exist_ok=True)

    json_path = out / "report.json"
    json_path.write_text(report.to_json(), encoding="utf-8")

    expected_failures = sum(1 for result in report.results if result.expected_failure)
    controls_failed = sum(
        1 for result in report.results if result.expected_failure and not result.passed
    )
    controls_passed = expected_failures - controls_failed
    as_expected = sum(
        1 for result in report.results if result.passed != result.expected_failure
    )
    should_pass = [result for result in report.results if not result.expected_failure]
    should_pass_passed = sum(1 for result in should_pass if result.passed)
    checked = sum(result.numbers_checked for result in should_pass)
    grounded = sum(result.numbers_grounded for result in should_pass)
    false_abstentions, answered_expected, false_answers, non_answer_expected = false_rates(
        report.results
    )

    summary = [
        f"- Should pass: {should_pass_passed}/{len(should_pass)} passed",
    ]
    if report.mode == "replay":
        summary.extend(
            [
                f"- Expected failures: {controls_failed}/{expected_failures} failed as intended",
                f"- As expected (all cases): {as_expected}/{len(report.results)}",
            ]
        )
    else:
        summary.append(
            f"- Controls: {controls_passed} passed, {controls_failed} reproduced the failure"
        )

    lines = [
        "# Meter Watch Investigator report",
        "",
        f"- Mode: {report.mode}",
        f"- Generated: {report.generated_at.isoformat()}",
        f"- Commit: {report.commit}",
        f"- Model: {report.model}",
        f"- Cost basis: {report.cost_basis}",
        *summary,
        f"- Grounded numbers (should-pass cases): {grounded}/{checked}",
        f"- False abstentions: {false_abstentions}/{answered_expected}",
        f"- False answers: {false_answers}/{non_answer_expected}",
        f"- Served models: {_joined(report, 'served_models')}",
        f"- System fingerprints: {_joined(report, 'system_fingerprints')}",
        f"- Pricing hash: {report.pricing_hash or 'n/a'}",
        f"- Total cost: ${report.total_cost_usd:.6f}",
        "",
        "| Case | Result | Outcome | Failed checks | Grounded | Tools | Dup | Steps | ms | "
        "Cost (USD) |",
        "|---|---|---|---|---|---|---|---|---|---|",
    ]

    for result in report.results:
        if result.expected_failure:
            if report.mode == "replay":
                outcome = "EXPECTED FAIL" if not result.passed else "UNEXPECTED PASS"
            else:
                outcome = "CONTROL PASS" if result.passed else "CONTROL FAIL"
        else:
            outcome = "PASS" if result.passed else "FAIL"

        failures = (
            "-"
            if not result.checks
            else "; ".join(
                f"{check.name} ({check.detail or ''})".strip()
                for check in result.checks
                if not check.passed
            )
            or "-"
        )
        lines.append(
            f"| {result.case_id} | {outcome} | {result.expected_outcome} -> "
            f"{result.actual_outcome} | {failures} | "
            f"{result.numbers_grounded}/{result.numbers_checked} | {result.tool_calls} | "
            f"{result.duplicate_calls} | {result.steps} | {result.duration_ms} | "
            f"{result.cost_usd:.6f} |"
        )

    lines.extend(["", "## Outcomes", ""])
    lines.append("| Expected \\ Actual | " + " | ".join(_OUTCOMES) + " |")
    lines.append("|---" * (len(_OUTCOMES) + 1) + "|")
    for expected in _OUTCOMES:
        counts = [
            sum(
                1
                for result in should_pass
                if result.expected_outcome == expected
                and result.actual_outcome == actual
            )
            for actual in _OUTCOMES
        ]
        lines.append(f"| {expected} | " + " | ".join(str(count) for count in counts) + " |")
    lines.append("")

    lines.extend(["", "## Skipped checks", ""])
    skipped_written = False
    for result in report.results:
        skipped = [
            check
            for check in result.checks
            if check.passed and (check.detail or "").startswith("skipped:")
        ]
        if not skipped:
            continue
        skipped_written = True
        lines.append(f"- {result.case_id}: " + "; ".join(
            f"`{check.name}` ({check.detail})" for check in skipped
        ))
    if not skipped_written:
        lines.append("None.")
    lines.append("")

    lines.extend(["", "## Failures", ""])
    failures_written = False
    for result in report.results:
        failed = [check for check in result.checks if not check.passed]
        if not failed:
            continue
        failures_written = True
        lines.append(f"### {result.case_id}")
        lines.append("")
        lines.extend(f"- `{check.name}`: {check.detail or ''}" for check in failed)
        lines.append("")

    if not failures_written:
        lines.extend(["None.", ""])

    md_path = out / "report.md"
    md_path.write_text("\n".join(lines), encoding="utf-8")
    return json_path, md_path


def _joined(report: RunReport, field_name: str) -> str:
    """Distinct provider-reported values across the run, or a plain 'not reported'."""
    values = sorted({value for result in report.results for value in getattr(result, field_name)})
    return ", ".join(values) if values else "not reported"
