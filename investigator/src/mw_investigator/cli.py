from __future__ import annotations

import argparse
import asyncio
import json
import os
import sys
from collections.abc import Sequence
from pathlib import Path

import jsonschema
from pydantic import ValidationError

from . import __version__
from .config import Settings
from .contracts.case import EvalCase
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

    args = parser.parse_args(argv)
    if args.command == "validate":
        return _validate(args.paths)
    if args.command == "gateway-tools":
        return asyncio.run(_gateway_tools())

    parser.error("unknown command")
    return 2
