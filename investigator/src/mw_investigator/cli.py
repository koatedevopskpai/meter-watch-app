from __future__ import annotations

import argparse
import asyncio
import hashlib
import json
import os
import subprocess
import sys
from collections.abc import Sequence
from datetime import UTC, datetime
from pathlib import Path
from uuid import UUID

import asyncpg
import jsonschema
from pydantic import ValidationError

from . import __version__
from .agent.live import OpenAIModelClient, ToolSpec
from .agent.loop import CaseRun
from .agent.models import READ_TOOL_NAMES
from .agent.pricing import Pricing, PricingError
from .agent.replay import load_fixture
from .config import LlmSettings, Settings
from .contracts.case import EvalCase
from .contracts.report import CaseResult, RunReport
from .eval.oracle import LiveOracle, LiveOracleError
from .eval.report import false_rates, write_report
from .eval.runner import GatewayToolInvoker, run_live, run_replay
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
    if len(sha) < 7:
        try:
            sha = subprocess.check_output(
                ["git", "rev-parse", "HEAD"],
                text=True,
                stderr=subprocess.DEVNULL,
            ).strip()
        except (OSError, subprocess.CalledProcessError):
            sha = ""
    return sha[:7] if len(sha) >= 7 else "unknown"


def _pricing_path() -> Path | None:
    override = os.environ.get("INVESTIGATOR_PRICING")
    if override:
        return Path(override)
    candidate = _repo_root() / "investigator" / "pricing.toml"
    if candidate.exists():
        return candidate
    fallback = Path("pricing.toml")
    return fallback if fallback.exists() else None


def _pricing_hash() -> str | None:
    path = _pricing_path()
    if path is None:
        return None
    return hashlib.sha256(path.read_bytes()).hexdigest()


def _case_paths(args: argparse.Namespace) -> list[Path] | None:
    paths = sorted(Path(args.cases).glob("*.json"))
    by_id = {path.stem: path for path in paths}

    if args.case:
        missing = [case_id for case_id in args.case if case_id not in by_id]
        if missing:
            print(f"unknown case(s): {', '.join(missing)}", file=sys.stderr)
            return None
        paths = [by_id[case_id] for case_id in args.case]

    if args.limit is not None:
        paths = paths[: args.limit]

    if not paths:
        print(f"no cases in {args.cases}", file=sys.stderr)
        return None
    return paths


def _load_case(path: Path) -> EvalCase:
    return EvalCase.model_validate(json.loads(path.read_text(encoding="utf-8")))


def live_cases(cases: list[EvalCase], explicitly_selected: bool) -> list[EvalCase]:
    """Drop replay-only controls from an all-case live run."""
    if explicitly_selected:
        return cases
    return [
        case
        for case in cases
        if not (case.investigator and case.investigator.replay_only)
    ]


def _live_outcome(result: CaseResult) -> str:
    if result.expected_failure:
        return "CONTROL PASS" if result.passed else "CONTROL FAIL"
    return "PASS" if result.passed else "FAIL"


def _write_transcripts(out: Path, runs: list[CaseRun], model: str) -> None:
    directory = out / "transcripts"
    directory.mkdir(parents=True, exist_ok=True)

    for run in runs:
        payload = {
            "caseId": run.case_id,
            "model": model,
            "stopReason": run.stop_reason,
            "failureReason": run.failure_reason,
            "answer": {
                "text": run.answer.text,
                "abstain": run.answer.abstain,
                "reason": run.answer.reason,
                "outcome": run.answer.outcome,
                "subject": run.answer.subject,
            },
            "result": run.result.model_dump(by_alias=True),
            "messages": [message.to_dict() for message in run.messages],
            "requests": [
                {
                    "messages": [message.to_dict() for message in request.messages],
                    "tools": request.tools,
                }
                for request in run.requests
            ],
            "toolResults": [
                {
                    "tool": tool.tool,
                    "isError": tool.is_error,
                    "durationMs": tool.duration_ms,
                    "result": tool.result,
                }
                for tool in run.tool_results
            ],
        }
        (directory / f"{run.case_id}.json").write_text(
            json.dumps(payload, indent=2) + "\n",
            encoding="utf-8",
        )


async def _events(case_id: str, database_url: str) -> int:
    try:
        case_uuid = UUID(case_id)
    except ValueError:
        print(f"invalid case id: {case_id}", file=sys.stderr)
        return 2

    connection = await asyncpg.connect(database_url)
    try:
        rows = await connection.fetch(
            """
            select seq, type, payload, created_at
            from case_events
            where case_id = $1
            order by seq
            """,
            case_uuid,
        )
    finally:
        await connection.close()

    for row in rows:
        print(
            json.dumps(
                {
                    "seq": row["seq"],
                    "type": row["type"],
                    "payload": json.loads(row["payload"]),
                    "createdAt": row["created_at"].isoformat(),
                },
                sort_keys=True,
            )
        )

    if not rows:
        print(f"no events for {case_id}", file=sys.stderr)
    return 0


async def _eval_live_async(args: argparse.Namespace) -> int:
    gateway_settings = Settings()
    llm_settings = LlmSettings()
    model_name = args.model or llm_settings.model

    pricing_path = _pricing_path()
    if pricing_path is None:
        print("pricing.toml was not found; set INVESTIGATOR_PRICING", file=sys.stderr)
        return 2
    try:
        pricing = Pricing.load(pricing_path)
        pricing.require(model_name)
    except (OSError, PricingError) as exc:
        print(f"pricing error: {exc}", file=sys.stderr)
        return 2

    if not llm_settings.api_key:
        print(
            "OPENAI_API_KEY or INVESTIGATOR_LLM_API_KEY is required for live mode",
            file=sys.stderr,
        )
        return 2

    case_paths = _case_paths(args)
    if case_paths is None:
        return 2

    cases: list[EvalCase] = []
    for path in case_paths:
        try:
            cases.append(_load_case(path))
        except (OSError, json.JSONDecodeError, ValidationError) as exc:
            print(f"{path}: {exc}", file=sys.stderr)
            return 2

    cases = live_cases(cases, explicitly_selected=bool(args.case))
    if not cases:
        print("no live-applicable cases selected", file=sys.stderr)
        return 2

    async with GatewayClient(
        gateway_settings.normalized_base_url,
        service_key=gateway_settings.investigator_service_key,
        timeout=gateway_settings.request_timeout_seconds,
        max_retries=gateway_settings.max_retries,
    ) as gateway, LiveOracle(
        gateway_settings.normalized_base_url,
        timeout=gateway_settings.request_timeout_seconds,
    ) as oracle_client:
        try:
            catalogue = await gateway.list_tools()
        except GatewayError as exc:
            print(f"gateway error: {exc}", file=sys.stderr)
            return 2

        read_tools = {
            tool.name: tool
            for tool in catalogue.tools
            if tool.read_only and tool.name in READ_TOOL_NAMES
        }
        missing = [name for name in READ_TOOL_NAMES if name not in read_tools]
        if missing:
            print(f"gateway is missing read tools: {', '.join(missing)}", file=sys.stderr)
            return 2

        specs = {
            name: ToolSpec(
                description=read_tools[name].description,
                parameters=read_tools[name].input_schema
                or {"type": "object", "properties": {}},
            )
            for name in READ_TOOL_NAMES
        }

        async with OpenAIModelClient(
            base_url=llm_settings.normalized_base_url,
            api_key=llm_settings.api_key,
            model=model_name,
            tools=specs,
            temperature=llm_settings.temperature,
            timeout=llm_settings.timeout_seconds,
            max_retries=llm_settings.max_retries,
            structured_output=llm_settings.structured_output,
        ) as model:
            oracles = {}
            for case in cases:
                try:
                    oracles[case.id] = await oracle_client.snapshot(case)
                except LiveOracleError as exc:
                    print(f"oracle error: {exc}", file=sys.stderr)
                    return 2

            runs = []
            total_cost = 0.0
            for case in cases:
                remaining = args.max_cost_usd - total_cost
                if remaining <= 0:
                    print("run cost cap reached; stopping before the next case", file=sys.stderr)
                    break

                run = await run_live(
                    case,
                    model,
                    GatewayToolInvoker(gateway),
                    oracles[case.id],
                    model_name=model_name,
                    pricing=pricing,
                    max_cost_usd=remaining,
                )
                runs.append(run)
                total_cost += run.result.cost_usd

                print(
                    f"[{_live_outcome(run.result)}] {case.id}  "
                    f"{run.result.duration_ms}ms  {run.result.tool_calls} tools  "
                    f"{run.result.prompt_tokens}/{run.result.completion_tokens} tok  "
                    f"${run.result.cost_usd:.6f}  {run.stop_reason}"
                )
                for check in run.result.checks:
                    if not check.passed:
                        print(f"       {check.name}: {check.detail or ''}")

    if not runs:
        print("no cases were run", file=sys.stderr)
        return 2

    results = [run.result for run in runs]
    false_abstentions, _, false_answers, _ = false_rates(results)
    report = RunReport(
        mode="live",
        generated_at=datetime.now(UTC),
        commit=_commit(),
        model=model_name,
        cost_basis="live",
        pricing_hash=_pricing_hash(),
        total_cost_usd=total_cost,
        false_abstentions=false_abstentions,
        false_answers=false_answers,
        results=results,
    )
    json_path, md_path = write_report(Path(args.out), report)
    _write_transcripts(Path(args.out), runs, model_name)

    should_pass = [run for run in runs if not run.result.expected_failure]
    should_pass_failed = sum(1 for run in should_pass if not run.result.passed)
    controls = [run for run in runs if run.result.expected_failure]
    controls_passed = sum(1 for run in controls if run.result.passed)

    print(
        f"\n{len(should_pass) - should_pass_failed}/{len(should_pass)} should-pass cases passed; "
        f"{controls_passed} controls passed, {len(controls) - controls_passed} controls failed. "
        f"Cost: ${total_cost:.6f}"
    )
    print(f"Report: {json_path}")
    print(f"Report: {md_path}")
    print(f"Transcripts: {Path(args.out) / 'transcripts'}")
    return 0 if should_pass_failed == 0 else 1


def _eval_live(args: argparse.Namespace) -> int:
    return asyncio.run(_eval_live_async(args))


def _eval_replay(args: argparse.Namespace) -> int:
    case_paths = _case_paths(args)
    if case_paths is None:
        return 2

    fixture_dir = Path(args.fixtures)
    runs = []
    models: set[str] = set()

    for path in case_paths:
        try:
            case = _load_case(path)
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

        if run.result.expected_failure:
            outcome = "EXPECTED FAIL" if not run.result.passed else "UNEXPECTED PASS"
        else:
            outcome = "PASS" if run.result.passed else "FAIL"
        print(f"[{outcome}] {case.id}")
        for check in run.result.checks:
            if not check.passed:
                print(f"       {check.name}: {check.detail or ''}")

    results = [run.result for run in runs]
    false_abstentions, _, false_answers, _ = false_rates(results)
    report = RunReport(
        mode="replay",
        generated_at=datetime.now(UTC),
        commit=_commit(),
        model=", ".join(sorted(models)) or "n/a",
        cost_basis="replay",
        pricing_hash=_pricing_hash(),
        total_cost_usd=0.0,
        false_abstentions=false_abstentions,
        false_answers=false_answers,
        results=results,
    )
    json_path, md_path = write_report(Path(args.out), report)

    unexpected = sum(
        1 for run in runs if run.result.passed == run.result.expected_failure
    )
    expected_failures = sum(1 for run in runs if run.result.expected_failure)
    print(
        f"\n{len(runs) - unexpected}/{len(runs)} cases as expected "
        f"({expected_failures} expected failures)."
    )
    print(f"Report: {json_path}")
    print(f"Report: {md_path}")
    return 0 if unexpected == 0 else 1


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
        help="run cases against recorded fixtures or live tools and write a report",
    )
    evaluate.add_argument("--mode", choices=["replay", "live"], default="replay")
    evaluate.add_argument("--cases", default="cases")
    evaluate.add_argument("--fixtures", default="fixtures")
    evaluate.add_argument("--out", default="artifacts/investigator")
    evaluate.add_argument(
        "--case",
        action="append",
        default=[],
        metavar="ID",
        help="run only this case id; repeat to select several",
    )
    evaluate.add_argument("--limit", type=int, default=None, help="run at most N cases")
    evaluate.add_argument(
        "--model",
        default=None,
        help="model name for live mode (default: OPENAI_MODEL or gpt-4o-mini)",
    )
    evaluate.add_argument(
        "--max-cost-usd",
        type=float,
        default=1.0,
        dest="max_cost_usd",
        help="run-level live cost cap in USD (default: 1.00)",
    )

    events = subparsers.add_parser(
        "events",
        help="print the ordered events for a stored case",
    )
    events.add_argument("--case", required=True)
    events.add_argument(
        "--database-url",
        default=os.environ.get("INVESTIGATOR_DATABASE_URL", ""),
    )

    args = parser.parse_args(argv)
    if args.command == "validate":
        return _validate(args.paths)
    if args.command == "gateway-tools":
        return asyncio.run(_gateway_tools())
    if args.command == "eval":
        if args.mode == "live":
            return _eval_live(args)
        return _eval_replay(args)
    if args.command == "events":
        if not args.database_url:
            parser.error("--database-url or INVESTIGATOR_DATABASE_URL is required")
        return asyncio.run(_events(args.case, args.database_url))

    parser.error("unknown command")
    return 2
