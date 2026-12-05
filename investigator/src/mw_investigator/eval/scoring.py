from __future__ import annotations

import re
from collections.abc import Iterable
from dataclasses import dataclass
from typing import Any

from ..contracts.case import EvalCase
from ..contracts.oracle import OracleSnapshot
from ..contracts.report import CaseResult, CheckResult
from ..gateway.client import READ_TOOLS

_DATE = re.compile(r"\d{4}-\d{2}-\d{2}")
_LIST_MARKER = re.compile(r"(?<!\w)\d+[.)]\s")
_NUMBER = re.compile(r"(?<![A-Za-z0-9_.-])[-+]?\d[\d,]*(?:\.\d+)?%?")
_NUMERIC_LITERAL = re.compile(r"^[+-]?\d[\d,]*(?:\.\d+)?$")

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


def answer_contains(answer: str, literal: str) -> bool:
    target = _literal_number(literal)
    if target is not None:
        return any(abs(number.value - target) <= 0.001 for number in extract_numbers(answer))
    return literal.replace(",", "").casefold() in answer.replace(",", "").casefold()


def _literal_number(literal: str) -> float | None:
    if not _NUMERIC_LITERAL.fullmatch(literal.strip()):
        return None
    try:
        return float(literal.replace(",", ""))
    except ValueError:
        return None


def score_case(
    case: EvalCase,
    *,
    answer: str,
    abstain: bool,
    stop_reason: str,
    tool_names: list[str],
    tool_results: Iterable[Any],
    oracle: OracleSnapshot,
    stop_detail: str | None = None,
    duration_ms: int = 0,
    steps: int = 0,
    prompt_tokens: int = 0,
    completion_tokens: int = 0,
) -> CaseResult:
    checks: list[CheckResult] = []

    checks.append(
        CheckResult(
            name="answer-present",
            passed=abstain or bool(answer.strip()),
            detail="abstained" if abstain else "answer text present",
        )
    )

    expected_abstain = case.expect.abstain
    checks.append(
        CheckResult(
            name="abstained" if expected_abstain else "not-abstained",
            passed=abstain == expected_abstain,
            detail=f"expected abstain={expected_abstain}, got {abstain}",
        )
    )

    for literal in expected_literals(case, oracle):
        checks.append(
            CheckResult(
                name=f"mentions:{literal}",
                passed=answer_contains(answer, literal),
                detail=f"'{literal}' in answer",
            )
        )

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
        steps=steps,
        promptTokens=prompt_tokens,
        completionTokens=completion_tokens,
        durationMs=duration_ms,
    )
