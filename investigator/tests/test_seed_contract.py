from __future__ import annotations

import json
import re
from pathlib import Path

import pytest

from mw_investigator.agent.replay import load_fixture
from mw_investigator.contracts.case import EvalCase

REPO = Path(__file__).resolve().parents[2]
CASES_DIR = REPO / "investigator" / "cases"
FIXTURES_DIR = REPO / "investigator" / "fixtures"
SEED = json.loads((FIXTURES_DIR / "seed.json").read_text(encoding="utf-8"))

PROPERTIES = {entry["name"]: entry for entry in SEED["properties"]}
METERS = SEED["meters"]
SERIAL = re.compile(r"^[A-Z]-\d+$")


def cases() -> list[EvalCase]:
    return [
        EvalCase.model_validate(json.loads(path.read_text(encoding="utf-8")))
        for path in sorted(CASES_DIR.glob("*.json"))
    ]


def test_the_seed_snapshot_is_internally_consistent() -> None:
    assert SEED["propertyCount"] == len(SEED["properties"])
    assert SEED["meterCount"] == sum(
        property_["meterCount"] for property_ in SEED["properties"]
    )

    serials = {
        serial
        for property_ in SEED["properties"]
        for serial in property_["meters"]
    }
    assert serials == set(METERS)

    for serial, meter in METERS.items():
        assert meter["property"] in PROPERTIES
        assert serial in PROPERTIES[meter["property"]]["meters"]

    for anomaly in SEED["anomalies"]:
        serial = anomaly["serialNumber"]
        assert serial in METERS
        assert METERS[serial]["property"] == anomaly["propertyName"]
        assert METERS[serial]["utilityType"] == anomaly["utilityType"]


def test_every_case_has_a_fixture_and_the_set_is_complete() -> None:
    case_list = cases()

    assert len(case_list) == 30
    assert len({case.id for case in case_list}) == 30

    for case in case_list:
        fixture_path = FIXTURES_DIR / f"{case.id}.json"
        assert fixture_path.exists(), f"missing fixture for {case.id}"
        assert load_fixture(fixture_path).case_id == case.id


def test_case_oracles_reference_the_seed() -> None:
    for case in cases():
        if case.oracle.serial is not None:
            assert case.oracle.serial in METERS, f"{case.id} has an unknown serial"
        if case.oracle.property is not None:
            assert case.oracle.property in PROPERTIES, f"{case.id} has an unknown property"

        for mention in case.expect.mentions:
            if SERIAL.fullmatch(mention):
                assert mention in METERS, f"{case.id} mentions an unknown serial"


def test_fixture_oracles_match_the_seed() -> None:
    for case in cases():
        fixture = load_fixture(FIXTURES_DIR / f"{case.id}.json")
        oracle = fixture.oracle

        if case.oracle.kind == "portfolio":
            assert oracle.property_count == SEED["propertyCount"]
            assert oracle.meter_count == SEED["meterCount"]

        elif case.oracle.kind == "anomalies":
            expected = {
                anomaly["serialNumber"]: anomaly
                for anomaly in SEED["anomalies"]
                if case.oracle.serial is None or anomaly["serialNumber"] == case.oracle.serial
            }
            actual = {anomaly.serial_number: anomaly for anomaly in oracle.anomalies}
            assert set(actual) == set(expected)
            for serial, expected_anomaly in expected.items():
                assert actual[serial].property_name == expected_anomaly["propertyName"]
                assert actual[serial].change_percent == pytest.approx(
                    expected_anomaly["changePercent"], abs=0.01
                )

        elif case.oracle.kind == "meter_reading":
            serial = case.oracle.serial
            assert serial is not None
            assert oracle.latest_value == pytest.approx(METERS[serial]["latestValue"])

        elif case.oracle.kind == "property_meters":
            property_name = case.oracle.property
            assert property_name is not None
            assert oracle.meter_serials == PROPERTIES[property_name]["meters"]
