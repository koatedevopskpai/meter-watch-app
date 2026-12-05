"""Fill request hashes in a replay fixture from one deterministic replay.

The fixture must already contain the tool results (and their argument hashes). Run this only when
recording or refreshing a fixture; it rewrites the file in place.
"""

from __future__ import annotations

import asyncio
import json
import sys
from pathlib import Path

from mw_investigator.agent.models import request_hash
from mw_investigator.agent.replay import load_fixture
from mw_investigator.contracts.case import EvalCase
from mw_investigator.eval.runner import run_replay


async def main(case_path: Path, fixture_path: Path) -> int:
    case = EvalCase.model_validate(json.loads(case_path.read_text(encoding="utf-8")))
    fixture = load_fixture(fixture_path)

    # Hashes are being regenerated, so do not verify stale ones during this run.
    for turn in fixture.turns:
        turn.request_hash = None

    run = await run_replay(case, fixture)
    if not run.result.passed:
        failed = [check for check in run.result.checks if not check.passed]
        for check in failed:
            print(f"{check.name}: {check.detail}", file=sys.stderr)
        return 1

    if len(run.requests) != len(fixture.turns):
        print(
            f"fixture has {len(fixture.turns)} turns "
            f"but the loop made {len(run.requests)} requests",
            file=sys.stderr,
        )
        return 1

    for turn, request in zip(fixture.turns, run.requests, strict=True):
        turn.request_hash = request_hash(request)

    fixture_path.write_text(
        fixture.model_dump_json(by_alias=True, exclude_none=True, indent=2) + "\n",
        encoding="utf-8",
    )
    print(f"updated {fixture_path}")
    return 0


if __name__ == "__main__":
    if len(sys.argv) != 3:
        print("usage: fill_fixture_hashes.py <case.json> <fixture.json>", file=sys.stderr)
        raise SystemExit(2)

    raise SystemExit(asyncio.run(main(Path(sys.argv[1]), Path(sys.argv[2]))))
