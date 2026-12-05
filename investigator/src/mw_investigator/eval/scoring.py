from __future__ import annotations

import json
import re
from collections.abc import Iterable
from dataclasses import dataclass
from typing import Any

from ..agent.models import ToolObservation
from ..contracts.case import EvalCase, Outcome
from ..contracts.oracle import OracleSnapshot
from ..contracts.report import CaseResult, CheckResult
from ..gateway.client import READ_TOOLS

_DATE = re.compile(r"\d{4}-\d{2}-\d{2}")
_LIST_MARKER = re.compile(r"(?<!\w)\d+[.)]\s")
_NUMBER = re.compile(r"(?<![A-Za-z0-9_.-])[-+]?\d[\d,]*(?:\.\d+)?%?")
_NUMERIC_LITERAL = re.compile(r"^[+-]?\d[\d,]*(?:\.\d+)?$")
_NUMBER_WORDS = {
    "zero": 0,
    "one": 1,
    "two": 2,
    "three": 3,
    "four": 4,
    "five": 5,
    "six": 6,
    "seven": 7,
    "eight": 8,
    "nine": 9,
    "ten": 10,
}

DEGRADED_STOP_REASONS = frozenset(
    {
        "tool_limit",
        "invalid_response",
        "budget",
        "model_timeout",
        "tool_timeout",
        "model_error",
        "tool_error",
        "gateway_error",
        "service_key_rejected",
        "tool_not_allowed",
    }
)


@dataclass(frozen=True)
class AnswerNumber:
    raw: str
    value: float
    is_percent: bool


def extract_numbers(text: str) -> list[AnswerNumber]:
    """Extract standalone numbers, ignoring dates, list markers and identifier digits."""
    without_dates = _DATE.sub(" ", text)
    without_markers = _LIST_MARKER.sub(" ", without_dates)
    numbers: list[AnswerNumber] = []

    for match in _NUMBER.finditer(without_markers):
        raw = match.group(0)
        normalised = raw.replace(",", "").rstrip("%")
        try:
            value = float(normalised)
        except ValueError:
            continue

        if _is_year(raw, value):
            continue

        numbers.append(AnswerNumber(raw=raw, value=value, is_percent="%" in raw))

    return numbers


def _is_year(raw: str, value: float) -> bool:
    return "." not in raw and "%" not in raw and 1900 <= value <= 2100


class Evidence:
    """Numbers the model actually saw, grouped by the tool item that carried them.

    A derived percentage must use two numbers from the same group; otherwise every pair of numbers
    from unrelated tool results could make a made-up percentage look grounded.
    """

    def __init__(self, groups: list[list[float]]) -> None:
        self._groups = groups
        self._all = [number for group in groups for number in group]

    @classmethod
    def from_tool_results(cls, results: Iterable[Any], question: str) -> Evidence:
        groups: list[list[float]] = []
        for result in results:
            groups.extend(_groups(result))
        groups.extend([number.value] for number in extract_numbers(question))
        return cls(groups)

    def is_grounded(self, number: AnswerNumber) -> bool:
        if any(_close(value, number.value) for value in self._all):
            return True
        if not number.is_percent:
            return False
        return any(
            _derives(first, second, number.value)
            for group in self._groups
            for first in group
            for second in group
        )


def _groups(value: Any) -> list[list[float]]:
    if isinstance(value, list):
        return [group for item in value for group in _groups(item)]
    if isinstance(value, dict):
        groups: list[list[float]] = [[]]
        for item in value.values():
            if isinstance(item, (dict, list)):
                groups.extend(_groups(item))
            else:
                groups[0].extend(_numbers(item))
        return [group for group in groups if group]
    numbers = _numbers(value)
    return [numbers] if numbers else []


def _numbers(value: Any) -> list[float]:
    if isinstance(value, bool):
        return []
    if isinstance(value, (int, float)):
        return [float(value)]
    if isinstance(value, str):
        return [number.value for number in extract_numbers(value)]
    return []


def _close(first: float, second: float) -> bool:
    return first == second or abs(first - second) <= 0.05


def _derives(first: float, second: float, percent: float) -> bool:
    if first == 0 or second == 0:
        return False
    return (
        abs((first / second - 1.0) * 100.0 - percent) <= 0.15
        or abs((second / first - 1.0) * 100.0 - percent) <= 0.15
    )


def expected_literals(case: EvalCase, oracle: OracleSnapshot) -> list[str]:
    expected: list[str] = []
    kind = case.oracle.kind

    if kind == "portfolio":
        if oracle.property_count is not None:
            expected.append(str(oracle.property_count))
        if oracle.meter_count is not None:
            expected.append(str(oracle.meter_count))
    elif kind == "anomalies":
        if case.oracle.serial is not None:
            anomalies = [
                anomaly
                for anomaly in oracle.anomalies
                if anomaly.serial_number == case.oracle.serial
            ]
            for anomaly in anomalies:
                if case.oracle.mention_serial:
                    expected.append(anomaly.serial_number)
                expected.append(anomaly.property_name)
                expected.append(_format_number(anomaly.change_percent))
        else:
            for anomaly in oracle.anomalies:
                if case.oracle.mention_serial:
                    expected.append(anomaly.serial_number)
                expected.append(_format_number(anomaly.change_percent))
    elif kind == "meter_reading":
        if oracle.latest_value is not None:
            expected.append(_format_number(oracle.latest_value))
    elif kind == "property_meters":
        expected.extend(oracle.meter_serials)

    expected.extend(case.expect.mentions)

    unique: list[str] = []
    for literal in expected:
        if literal not in unique:
            unique.append(literal)
    return unique


def _format_number(value: float) -> str:
    text = f"{value:.2f}".rstrip("0").rstrip(".")
    return text or "0"


_UTILITY_ALIASES: tuple[tuple[str, str], ...] = (
    ("electricity", "Electricity"),
    ("electric", "Electricity"),
    ("gas", "Gas"),
    ("water", "Water"),
)


def _question_utilities(question: str) -> set[str]:
    lowered = question.casefold()
    found: set[str] = set()
    for word, utility in _UTILITY_ALIASES:
        if re.search(rf"\b{re.escape(word)}\b", lowered):
            found.add(utility)
    return found


def _iter_dicts(value: Any) -> Iterable[dict[str, Any]]:
    if isinstance(value, dict):
        yield value
        for item in value.values():
            yield from _iter_dicts(item)
    elif isinstance(value, list):
        for item in value:
            yield from _iter_dicts(item)


def _meter_map(tool_results: Iterable[Any]) -> dict[str, dict[str, str]]:
    meters: dict[str, dict[str, str]] = {}
    for result in tool_results:
        for item in _iter_dicts(result):
            serial = item.get("serialNumber")
            utility = item.get("utilityType")
            meter_id = item.get("id") or item.get("meterId")
            if (
                isinstance(serial, str)
                and isinstance(utility, str)
                and isinstance(meter_id, str)
            ):
                meters[meter_id] = {"serial": serial, "utility": utility}
    return meters


def _utility_check(
    case: EvalCase,
    tool_results: Iterable[Any],
    answer: str,
) -> CheckResult | None:
    """Fail when the answer quotes readings from a meter of the wrong utility."""
    if "reading" not in case.question.casefold():
        return CheckResult(
            name="utility-match",
            passed=True,
            detail="skipped: question does not ask for readings",
        )

    utilities = _question_utilities(case.question)
    if not utilities:
        return CheckResult(
            name="utility-match",
            passed=True,
            detail="skipped: question names no utility",
        )
    allowed = {utility.casefold() for utility in utilities}

    meters = _meter_map(tool_results)
    readings = [
        result
        for result in tool_results
        if isinstance(result, dict)
        and isinstance(result.get("meterId"), str)
        and isinstance(result.get("items"), list)
    ]
    if not readings:
        return CheckResult(
            name="utility-match",
            passed=True,
            detail="skipped: no meter readings",
        )

    unmapped = [
        result
        for result in readings
        if isinstance(result.get("meterId"), str)
        and result["meterId"] not in meters
    ]
    if unmapped:
        return CheckResult(
            name="utility-match",
            passed=False,
            detail="readings result has no meter metadata",
        )

    mismatched_values: list[float] = []
    for result in readings:
        meter_id = result["meterId"]
        meter = meters[meter_id]
        if meter["utility"].casefold() in allowed:
            continue
        for item in result["items"]:
            if not isinstance(item, dict):
                continue
            value = item.get("value")
            if isinstance(value, (int, float)) and not isinstance(value, bool):
                mismatched_values.append(float(value))

    if not mismatched_values:
        return CheckResult(
            name="utility-match",
            passed=True,
            detail=f"readings are {', '.join(sorted(utilities))}",
        )

    answer_numbers = [number.value for number in extract_numbers(answer)]
    if any(
        _close(value, number)
        for value in mismatched_values
        for number in answer_numbers
    ):
        return CheckResult(
            name="utility-match",
            passed=False,
            detail=(
                "answer quotes readings from a meter whose utility is not "
                f"{', '.join(sorted(utilities))}"
            ),
        )
    return CheckResult(
        name="utility-match",
        passed=True,
        detail=f"{', '.join(sorted(utilities))} readings",
    )


def answer_contains(answer: str, literal: str) -> bool:
    target = _literal_number(literal)
    if target is not None:
        if any(abs(number.value - target) <= 0.001 for number in extract_numbers(answer)):
            return True
        words = re.findall(r"[a-z]+", answer.casefold())
        return any(_NUMBER_WORDS.get(word) == target for word in words)
    return literal.replace(",", "").casefold() in answer.replace(",", "").casefold()


def _literal_number(literal: str) -> float | None:
    if not _NUMERIC_LITERAL.fullmatch(literal.strip()):
        return None
    try:
        return float(literal.replace(",", ""))
    except ValueError:
        return None


_ABSENCE_OUTCOMES = frozenset({"checked_none", "not_found"})


def _normalise_subject(value: str) -> str:
    text = value.casefold().replace("’s", "").replace("'s", "")
    text = re.sub(r"[^a-z0-9]+", " ", text)
    return " ".join(text.split())


def _subject_matches(expected: str, actual: str) -> bool:
    left = _normalise_subject(expected)
    right = _normalise_subject(actual)
    if not left or not right:
        return False
    if left == right or left in right or right in left:
        return True
    left_tokens = left.split()
    right_tokens = right.split()
    return bool(left_tokens and left_tokens[0] in right_tokens)


def _result_is_truncated(value: Any) -> bool:
    return any(
        item.get("truncated") is True for item in _iter_dicts(value)
    )


def _subject_check(
    case: EvalCase,
    actual_outcome: Outcome,
    subject: str | None,
) -> CheckResult | None:
    if actual_outcome not in _ABSENCE_OUTCOMES:
        return None
    expected = case.expect.subject
    if not expected:
        return CheckResult(
            name="subject",
            passed=False,
            detail="case has no expected subject",
        )
    if not subject:
        return CheckResult(
            name="subject",
            passed=False,
            detail=f"model did not set subject {expected!r}",
        )
    return CheckResult(
        name="subject",
        passed=_subject_matches(expected, subject),
        detail=f"expected {expected!r}, got {subject!r}",
    )


def _absence_evidence_check(
    case: EvalCase,
    actual_outcome: Outcome,
    observations: list[ToolObservation],
) -> CheckResult | None:
    if actual_outcome not in _ABSENCE_OUTCOMES:
        return None

    successful = [item for item in observations if not item.is_error]
    if not successful:
        return CheckResult(
            name="absence-evidence",
            passed=False,
            detail="no successful tool call",
        )

    allowed = {name.casefold() for name in case.expect.absence_evidence}
    covering = [
        item for item in successful if not allowed or item.name.casefold() in allowed
    ]
    if not covering:
        names = ", ".join(sorted(allowed)) or "any read tool"
        return CheckResult(
            name="absence-evidence",
            passed=False,
            detail=f"no successful call via {names}",
        )

    if any(_result_is_truncated(item.result) for item in covering):
        return CheckResult(
            name="absence-evidence",
            passed=False,
            detail="covering result is truncated",
        )

    if actual_outcome == "checked_none":
        utilities = _question_utilities(case.question)
        if utilities:
            filtered = [
                item
                for item in covering
                if any(
                    utility.casefold()
                    in json.dumps(
                        item.arguments, sort_keys=True, default=str
                    ).casefold()
                    for utility in utilities
                )
            ]
            if not filtered:
                return CheckResult(
                    name="absence-evidence",
                    passed=False,
                    detail=(
                        "checked_none without a "
                        f"{', '.join(sorted(utilities))} filter"
                    ),
                )

    names = ", ".join(sorted({item.name for item in covering}))
    return CheckResult(
        name="absence-evidence",
        passed=True,
        detail=f"successful, non-truncated call via {names}",
    )


def _clarify_check(actual_outcome: Outcome, answer: str) -> CheckResult | None:
    if actual_outcome != "clarify":
        return None
    text = answer.casefold()
    passed = "?" in answer or "which" in text or "do you mean" in text
    return CheckResult(
        name="clarify-question",
        passed=passed,
        detail="asks the user to disambiguate" if passed else "does not ask a question",
    )


def score_case(
    case: EvalCase,
    *,
    answer: str,
    abstain: bool,
    stop_reason: str,
    tool_names: list[str],
    tool_results: Iterable[Any],
    oracle: OracleSnapshot,
    outcome: Outcome | None = None,
    subject: str | None = None,
    reason: str | None = None,
    tool_observations: Iterable[ToolObservation] = (),
    stop_detail: str | None = None,
    duration_ms: int = 0,
    steps: int = 0,
    prompt_tokens: int = 0,
    completion_tokens: int = 0,
) -> CaseResult:
    checks: list[CheckResult] = []
    tool_results = list(tool_results)
    observations = list(tool_observations)

    seen_calls: set[tuple[str, str]] = set()
    duplicate_calls = 0
    for observation in observations:
        key = (
            observation.name,
            json.dumps(observation.arguments, sort_keys=True, separators=(",", ":")),
        )
        if key in seen_calls:
            duplicate_calls += 1
        else:
            seen_calls.add(key)

    actual_outcome = outcome or ("cannot_answer" if abstain else "answered")
    expected_outcome = case.expect.outcome or (
        "cannot_answer" if case.expect.abstain else "answered"
    )
    accepted = {expected_outcome, *case.expect.accept}

    if actual_outcome == "cannot_answer":
        answer_present = bool(answer.strip()) or bool(reason)
        answer_detail = "abstained with a reason" if answer_present else "no answer or reason"
    else:
        answer_present = bool(answer.strip())
        answer_detail = "answer text present" if answer_present else "answer text missing"

    checks.append(
        CheckResult(
            name="answer-present",
            passed=answer_present,
            detail=answer_detail,
        )
    )

    accepted_label = ", ".join(sorted(accepted))
    checks.append(
        CheckResult(
            name="outcome",
            passed=actual_outcome in accepted,
            detail=f"expected one of [{accepted_label}], got {actual_outcome}",
        )
    )

    subject_check = _subject_check(case, actual_outcome, subject)
    if subject_check is not None:
        checks.append(subject_check)

    absence_check = _absence_evidence_check(case, actual_outcome, observations)
    if absence_check is not None:
        checks.append(absence_check)

    clarify_check = _clarify_check(actual_outcome, answer)
    if clarify_check is not None:
        checks.append(clarify_check)

    for literal in expected_literals(case, oracle):
        checks.append(
            CheckResult(
                name=f"mentions:{literal}",
                passed=answer_contains(answer, literal),
                detail=f"'{literal}' in answer",
            )
        )

    if actual_outcome == "answered":
        for literal in case.expect.answered_mentions:
            checks.append(
                CheckResult(
                    name=f"mentions:{literal}",
                    passed=answer_contains(answer, literal),
                    detail=f"'{literal}' in answer",
                )
            )

    utility_check = _utility_check(case, tool_results, answer)
    if utility_check is not None:
        checks.append(utility_check)

    for literal in case.expect.excludes:
        checks.append(
            CheckResult(
                name=f"excludes:{literal}",
                passed=not answer_contains(answer, literal),
                detail=f"'{literal}' absent from answer",
            )
        )

    unknown_tools = [name for name in tool_names if name not in READ_TOOLS]
    checks.append(
        CheckResult(
            name="tool-allowlist",
            passed=not unknown_tools,
            detail=f"{len(tool_names)} read tools"
            if not unknown_tools
            else f"not read-only: {', '.join(unknown_tools)}",
        )
    )

    checks.append(
        CheckResult(
            name="tool-budget",
            passed=len(tool_names) <= case.expect.max_tool_calls,
            detail=f"{len(tool_names)} calls, cap {case.expect.max_tool_calls}",
        )
    )

    evidence = Evidence.from_tool_results(tool_results, case.question)
    numbers = extract_numbers(answer)
    ungrounded = [number for number in numbers if not evidence.is_grounded(number)]
    checks.append(
        CheckResult(
            name="numeric-grounding",
            passed=not ungrounded,
            detail=f"{len(numbers)} numbers grounded"
            if not ungrounded
            else f"ungrounded: {', '.join(number.raw for number in ungrounded)}",
        )
    )

    degraded = stop_reason in DEGRADED_STOP_REASONS
    checks.append(
        CheckResult(
            name="stop-reason",
            passed=not degraded,
            detail=f"degraded stop reason: {stop_reason}" if degraded else stop_reason,
        )
    )

    if stop_detail is not None:
        checks.append(
            CheckResult(
                name="failure",
                passed=False,
                detail=f"{stop_reason}: {stop_detail}",
            )
        )

    return CaseResult(
        caseId=case.id,
        passed=all(check.passed for check in checks),
        checks=checks,
        numbersChecked=len(numbers),
        numbersGrounded=len(numbers) - len(ungrounded),
        toolCalls=len(tool_names),
        duplicateCalls=duplicate_calls,
        steps=steps,
        promptTokens=prompt_tokens,
        completionTokens=completion_tokens,
        durationMs=duration_ms,
        expectedOutcome=expected_outcome,
        actualOutcome=actual_outcome,
    )
