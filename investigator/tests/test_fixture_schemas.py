from __future__ import annotations

import json
from pathlib import Path

from jsonschema import Draft202012Validator

from mw_investigator.agent.replay import load_fixture

REPO = Path(__file__).resolve().parents[2]
FIXTURES_DIR = REPO / "investigator" / "fixtures"
TOOL_SCHEMAS = json.loads((FIXTURES_DIR / "tool-schemas.json").read_text(encoding="utf-8"))


def fixture_paths() -> list[Path]:
    return sorted(
        path
        for path in FIXTURES_DIR.glob("*.json")
        if path.name not in {"seed.json", "tool-schemas.json"}
    )


def test_the_schema_snapshot_covers_every_recorded_tool() -> None:
    tools = {
        record.tool
        for path in fixture_paths()
        for record in load_fixture(path).tool_results
    }

    assert tools
    assert tools <= set(TOOL_SCHEMAS)
    assert all(TOOL_SCHEMAS[tool]["readOnly"] for tool in tools)


def test_every_captured_result_matches_the_gateway_output_schema() -> None:
    for path in fixture_paths():
        fixture = load_fixture(path)
        for record in fixture.tool_results:
            if record.is_error:
                continue

            schema = TOOL_SCHEMAS[record.tool]["outputSchema"]
            assert schema is not None, f"{record.tool} has no outputSchema"
            Draft202012Validator(schema).validate(record.result)


def test_fixtures_store_payloads_not_transport_envelopes() -> None:
    for path in fixture_paths():
        fixture = load_fixture(path)
        for record in fixture.tool_results:
            if not isinstance(record.result, dict):
                continue
            assert "structuredContent" not in record.result, path.name
            assert "content" not in record.result, path.name
