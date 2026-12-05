from __future__ import annotations

from pathlib import Path

from ..contracts.report import RunReport


def write_report(out: Path, report: RunReport) -> tuple[Path, Path]:
    out.mkdir(parents=True, exist_ok=True)

    json_path = out / "report.json"
    json_path.write_text(report.to_json(), encoding="utf-8")

    passed = sum(1 for result in report.results if result.passed)
    expected_failures = sum(1 for result in report.results if result.expected_failure)
    as_expected = sum(
        1 for result in report.results if result.passed != result.expected_failure
    )
    checked = sum(result.numbers_checked for result in report.results)
    grounded = sum(result.numbers_grounded for result in report.results)

    lines = [
        "# Meter Watch Investigator report",
        "",
        f"- Mode: {report.mode}",
        f"- Generated: {report.generated_at.isoformat()}",
        f"- Commit: {report.commit}",
        f"- Model: {report.model}",
        f"- Cost basis: {report.cost_basis}",
        f"- Cases: {passed}/{len(report.results)} passed ({expected_failures} expected failures)",
        f"- As expected: {as_expected}/{len(report.results)}",
        f"- Grounded numbers: {grounded}/{checked}",
        "",
        "| Case | Result | Failed checks | Grounded | Tools | Steps | ms |",
        "|---|---|---|---|---|---|---|",
    ]

    for result in report.results:
        if result.expected_failure:
            outcome = "EXPECTED FAIL" if not result.passed else "UNEXPECTED PASS"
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
            f"| {result.case_id} | {outcome} | {failures} | "
            f"{result.numbers_grounded}/{result.numbers_checked} | {result.tool_calls} | "
            f"{result.steps} | {result.duration_ms} |"
        )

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
