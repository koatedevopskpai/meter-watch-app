from __future__ import annotations

import json
from pathlib import Path

from mw_investigator.agent.replay import ReplayFixture, load_fixture
from mw_investigator.contracts.case import EvalCase
from mw_investigator.eval.runner import run_replay

REPO = Path(__file__).resolve().parents[2]
CASE_PATH = REPO / "investigator" / "cases" / "portfolio-count.json"
FIXTURE_PATH = REPO / "investigator" / "fixtures" / "portfolio-count.json"


def load() -> tuple[EvalCase, ReplayFixture]:
    case = EvalCase.model_validate(json.loads(CASE_PATH.read_text()))
    return case, load_fixture(FIXTURE_PATH)


async def test_the_committed_fixture_has_request_hashes() -> None:
    _, fixture = load()

    assert fixture.turns
    assert all(turn.request_hash for turn in fixture.turns)


async def test_the_recorded_fixture_replays_and_passes() -> None:
    case, fixture = load()

    run = await run_replay(case, fixture)

    assert run.result.passed, [check for check in run.result.checks if not check.passed]
    assert run.steps == 2
    assert run.result.tool_calls == 1


async def test_a_request_hash_mismatch_fails_the_fixture() -> None:
    case, fixture = load()
    fixture.turns[0].request_hash = "not-the-real-hash"

    run = await run_replay(case, fixture)

    assert not run.result.passed
    assert "request hash" in (run.result.checks[0].detail or "")


async def test_an_arguments_hash_mismatch_fails_the_fixture() -> None:
    case, fixture = load()
    fixture.tool_results[0].arguments_hash = "not-the-real-hash"

    run = await run_replay(case, fixture)

    assert not run.result.passed
    assert "arguments hash" in (run.result.checks[0].detail or "")


async def test_a_tool_error_forces_abstention() -> None:
    case, fixture = load()
    fixture.tool_results[0].is_error = True

    run = await run_replay(case, fixture)

    assert run.stop_reason == "abstained"
    assert not run.result.passed


async def test_a_fabricated_number_fails_grounding() -> None:
    case, fixture = load()
    fixture.turns[1].response["answer"]["answer"] = "The portfolio has 999 properties and 7 meters."

    run = await run_replay(case, fixture)

    assert not run.result.passed
    assert any(
        check.name == "numeric-grounding" and not check.passed
        for check in run.result.checks
    )
