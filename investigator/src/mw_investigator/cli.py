from __future__ import annotations

import argparse
import asyncio
import json
import os
import sys
from collections.abc import Sequence
from datetime import UTC, datetime
from pathlib import Path

import jsonschema
from pydantic import ValidationError

from . import __version__
from .agent.replay import load_fixture
from .config import Settings
from .contracts.case import EvalCase
from .contracts.report import RunReport
from .eval.report import write_report
from .eval.runner import run_replay
from .gateway.client import GatewayClient, GatewayError


def _repo_root() -> Path:
    return Path(__file__).resolve().parents[3]


def _case_schema_path() -> Path:
    override = os.environ.get("METERWATCH_CASE_SCHEMA")
    if override:
        return Path(override)
    return _repo_root() / "evals" / "contracts" / "case.schema.json"


def _validate(paths: Sequence[str]) -> int:
    schema = json.loads(_case_schema_path().read_text(encoding="utf-8"))
    validator = jsonschema.Draft202012Validator(schema)
    failed = False

    for raw_path in paths:
        path = Path(raw_path)
        try:
            payload = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError) as exc:
            print(f"{path}: {exc}", file=sys.stderr)
            failed = True
            continue

        errors = sorted(validator.iter_errors(payload), key=lambda error: list(error.path))
        if errors:
            failed = True
            for error in errors:
                location = ".".join(str(part) for part in error.path) or "<root>"
                print(f"{path}: {location}: {error.message}", file=sys.stderr)
            continue

        try:
            EvalCase.model_validate(payload)
        except ValidationError as exc:
            failed = True
            print(f"{path}: {exc}", file=sys.stderr)
            continue

        print(f"ok {path}")

    return 1 if failed else 0


async def _gateway_tools() -> int:
    settings = Settings()
    async with GatewayClient(
        settings.normalized_base_url,
        service_key=settings.investigator_service_key,
        timeout=settings.request_timeout_seconds,
        max_retries=settings.max_retries,
    ) as client:
        try:
            catalogue = await client.list_tools()
        except GatewayError as exc:
            print(f"gateway error: {exc}", file=sys.stderr)
            return 1

        for tool in catalogue.tools:
            kind = "read-only" if tool.read_only else "write"
            print(f"{tool.name}\t{kind}\t{tool.description}")

    return 0


def _commit() -> str:
    sha = os.getenv("GITHUB_SHA", "")
    return sha[:7] if len(sha) >= 7 else "unknown"


def _eval_replay(args: argparse.Namespace) -> int:
    case_paths = sorted(Path(args.cases).glob("*.json"))
    if not case_paths:
        print(f"no cases in {args.cases}", file=sys.stderr)
        return 2

    fixture_dir = Path(args.fixtures)
    runs = []
    models: set[str] = set()

    for path in case_paths:
        try:
            case = EvalCase.model_validate(json.loads(path.read_text(encoding="utf-8")))
        except (OSError, json.JSONDecodeError, ValidationError) as exc:
            print(f"{path}: {exc}", file=sys.stderr)
            return 2

        fixture_path = fixture_dir / f"{case.id}.json"
        if not fixture_path.exists():
            print(f"missing fixture: {fixture_path}", file=sys.stderr)
            return 2

        fixture = load_fixture(fixture_path)
        if fixture.case_id != case.id:
            print(
                f"{fixture_path}: fixture caseId {fixture.case_id} does not match {case.id}",
                file=sys.stderr,
            )
            return 2

        run = asyncio.run(run_replay(case, fixture))
        runs.append(run)
        models.add(fixture.model)

        print(f"[{'PASS' if run.result.passed else 'FAIL'}] {case.id}")
        for check in run.result.checks:
            if not check.passed:
                print(f"       {check.name}: {check.detail or ''}")

    report = RunReport(
        mode="replay",
        generated_at=datetime.now(UTC),
        commit=_commit(),
        model=", ".join(sorted(models)) or "n/a",
        cost_basis="replay",
        results=[run.result for run in runs],
    )
    json_path, md_path = write_report(Path(args.out), report)

    failed = sum(1 for run in runs if not run.result.passed)
    print(f"\n{len(runs) - failed}/{len(runs)} cases passed.")
    print(f"Report: {json_path}")
    print(f"Report: {md_path}")
    return 0 if failed == 0 else 1


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="mw-investigator")
    parser.add_argument("--version", action="version", version=__version__)
    subparsers = parser.add_subparsers(dest="command", required=True)

    validate = subparsers.add_parser(
        "validate",
        help="validate case files against evals/contracts/case.schema.json",
    )
    validate.add_argument("paths", nargs="+")

    subparsers.add_parser(
        "gateway-tools",
        help="list the read/write tool catalogue from the MCP gateway",
    )

    evaluate = subparsers.add_parser(
        "eval",
        help="run cases against recorded fixtures and write a report",
    )
    evaluate.add_argument("--mode", choices=["replay"], default="replay")
    evaluate.add_argument("--cases", default="cases")
    evaluate.add_argument("--fixtures", default="fixtures")
    evaluate.add_argument("--out", default="artifacts/investigator")

    args = parser.parse_args(argv)
    if args.command == "validate":
        return _validate(args.paths)
    if args.command == "gateway-tools":
        return asyncio.run(_gateway_tools())
    if args.command == "eval":
        return _eval_replay(args)

    parser.error("unknown command")
    return 2
