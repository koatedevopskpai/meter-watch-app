"""Re-score an old live run's transcripts under the current contract.

The old run had no ``outcome``/``subject`` fields. This tool maps the old ``abstain`` flag to
``cannot_answer``/``answered`` and leaves ``subject`` empty, so the result measures the new checks
against old output. It is not a clean run and must be labelled "re-scored".
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import Any

from mw_investigator.agent.models import ToolObservation
from mw_investigator.agent.replay import load_fixture
from mw_investigator.contracts.case import EvalCase
from mw_investigator.contracts.report import CaseResult
from mw_investigator.eval.report import false_rates
from mw_investigator.eval.scoring import score_case


def load_json(path: Path) -> Any:
    return json.loads(path.read_text(encoding="utf-8"))


def observations(transcript: dict[str, Any]) -> list[ToolObservation]:
    calls: list[dict[str, Any]] = []
    for message in transcript.get("messages", []):
        if message.get("role") != "assistant":
            continue
        try:
            payload = json.loads(message.get("content") or "")
        except (TypeError, json.JSONDecodeError):
            continue
        call = payload.get("tool_call") if isinstance(payload, dict) else None
        if isinstance(call, dict):
            calls.append(call)

    results = transcript.get("toolResults", [])
    observations_out: list[ToolObservation] = []
    for call, result in zip(calls, results, strict=False):
        if not isinstance(result, dict):
            continue
        observations_out.append(
            ToolObservation(
                name=str(result.get("tool", call.get("name", ""))),
                arguments=call.get("arguments") or {},
                is_error=bool(result.get("isError", False)),
                result=result.get("result"),
            )
        )
    return observations_out


def rescore(
    cases_dir: Path,
    fixtures_dir: Path,
    transcripts_dir: Path,
    original: dict[str, Any],
) -> list[CaseResult]:
    original_by_id = {
        result["caseId"]: result for result in original.get("results", [])
    }
    results: list[CaseResult] = []

    for transcript_path in sorted(transcripts_dir.glob("*.json")):
        transcript = load_json(transcript_path)
        case_id = transcript["caseId"]
        case = EvalCase.model_validate(load_json(cases_dir / f"{case_id}.json"))
        fixture = load_fixture(fixtures_dir / f"{case_id}.json")
        answer = transcript.get("answer", {})
        abstain = bool(answer.get("abstain", False))
        result = score_case(
            case,
            answer=answer.get("text", ""),
            abstain=abstain,
            outcome="cannot_answer" if abstain else "answered",
            subject=answer.get("subject"),
            reason=answer.get("reason"),
            stop_reason=str(transcript.get("stopReason", "error")),
            tool_names=[item.get("tool", "") for item in transcript.get("toolResults", [])],
            tool_results=[
                item.get("result") for item in transcript.get("toolResults", [])
            ],
            tool_observations=observations(transcript),
            oracle=fixture.oracle,
            duration_ms=int(
                original_by_id.get(case_id, {}).get("durationMs", 0)
            ),
            steps=int(original_by_id.get(case_id, {}).get("steps", 0)),
            prompt_tokens=int(
                original_by_id.get(case_id, {}).get("promptTokens", 0)
            ),
            completion_tokens=int(
                original_by_id.get(case_id, {}).get("completionTokens", 0)
            ),
        )
        expected_failure = bool(
            case.investigator and case.investigator.expected_failure
        )
        results.append(
            result.model_copy(update={"expected_failure": expected_failure})
        )
    return results


def markdown(
    results: list[CaseResult],
    original: dict[str, Any],
    original_commit: str,
) -> str:
    original_by_id = {
        result["caseId"]: result for result in original.get("results", [])
    }
    should_pass = [result for result in results if not result.expected_failure]
    passed = sum(1 for result in should_pass if result.passed)
    controls = [result for result in results if result.expected_failure]
    controls_passed = sum(1 for result in controls if result.passed)
    false_abstentions, answered_expected, false_answers, non_answer_expected = false_rates(
        results
    )

    lines = [
        "# Run 1 re-scored under ADR 0006",
        "",
        f"- Original run commit: `{original_commit}`",
        "- **Re-scored, not a clean run.** The old answers had no `outcome` or `subject`; old",
        "  `abstain: true` maps to `cannot_answer`, `abstain: false` to `answered`.",
        "- The original report is unchanged: [report.md](report.md).",
        "",
        f"- Should pass: {passed}/{len(should_pass)}",
        f"- Controls: {controls_passed} passed, {len(controls) - controls_passed} failed",
        f"- False abstentions: {false_abstentions}/{answered_expected}",
        f"- False answers: {false_answers}/{non_answer_expected}",
        "",
        "| Case | Original | Re-scored | Expected | Actual | Failed checks |",
        "|---|---|---|---|---|---|",
    ]

    for result in results:
        original_result = original_by_id.get(result.case_id, {})
        original_label = "PASS" if original_result.get("passed") else "FAIL"
        rescored_label = "PASS" if result.passed else "FAIL"
        failed = "; ".join(
            f"{check.name} ({check.detail or ''})".strip()
            for check in result.checks
            if not check.passed
        )
        lines.append(
            f"| {result.case_id} | {original_label} | {rescored_label} | "
            f"{result.expected_outcome} | {result.actual_outcome} | {failed or '-'} |"
        )

    return "\n".join(lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--cases", default="cases")
    parser.add_argument("--fixtures", default="fixtures")
    parser.add_argument(
        "--run",
        required=True,
        help="directory containing run report and transcripts",
    )
    parser.add_argument("--out", required=True)
    args = parser.parse_args()

    run_dir = Path(args.run)
    original = load_json(run_dir / "report.json")
    results = rescore(
        Path(args.cases),
        Path(args.fixtures),
        run_dir / "transcripts",
        original,
    )
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    (out / "rescored.json").write_text(
        json.dumps(
            {
                "mode": "replay",
                "rescoredFrom": original.get("commit"),
                "note": "Re-scored from run-1 transcripts; not a clean run.",
                "results": [result.model_dump(by_alias=True) for result in results],
            },
            indent=2,
        )
        + "\n",
        encoding="utf-8",
    )
    (out / "rescored.md").write_text(
        markdown(results, original, str(original.get("commit"))),
        encoding="utf-8",
    )
    print(out / "rescored.md")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
