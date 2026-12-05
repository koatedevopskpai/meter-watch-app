from __future__ import annotations

from typing import Any

import httpx
import pytest

from mw_investigator.contracts.case import EvalCase
from mw_investigator.eval.oracle import LiveOracle, LiveOracleError

PROPERTIES = [
    {
        "id": "p-elm",
        "name": "Elm House",
        "addressLine1": "77 Elm Grove",
        "postcode": "BS1 5TT",
        "meterCount": 2,
    },
    {
        "id": "p-north",
        "name": "Northgate Court",
        "addressLine1": "18 Northgate Road",
        "postcode": "LS1 4AB",
        "meterCount": 2,
    },
]

DETAILS = {
    "p-elm": {
        "id": "p-elm",
        "name": "Elm House",
        "addressLine1": "77 Elm Grove",
        "postcode": "BS1 5TT",
        "timeZoneId": "Europe/London",
        "meters": [
            {"id": "m-1", "serialNumber": "E-1003", "latestReading": 1880.0},
            {"id": "m-2", "serialNumber": "G-2003", "latestReading": 640.0},
        ],
    },
    "p-north": {
        "id": "p-north",
        "name": "Northgate Court",
        "addressLine1": "18 Northgate Road",
        "postcode": "LS1 4AB",
        "timeZoneId": "Europe/London",
        "meters": [
            {"id": "m-3", "serialNumber": "E-1001", "latestReading": 5628.0},
            {"id": "m-4", "serialNumber": "W-3001", "latestReading": 210.0},
        ],
    },
}

ANOMALIES = [
    {
        "meterId": "m-3",
        "serialNumber": "E-1001",
        "propertyName": "Northgate Court",
        "changePercent": 30.9,
    },
    {
        "meterId": "m-5",
        "serialNumber": "W-3002",
        "propertyName": "Riverside Wharf",
        "changePercent": 23.1,
    },
]


def handler(request: httpx.Request) -> httpx.Response:
    path = request.url.path
    if path == "/api/properties":
        return httpx.Response(200, json=PROPERTIES)
    if path == "/api/anomalies":
        return httpx.Response(200, json=ANOMALIES)
    if path.startswith("/api/properties/"):
        detail = DETAILS.get(path.rsplit("/", 1)[-1])
        if detail is None:
            return httpx.Response(404)
        return httpx.Response(200, json=detail)
    return httpx.Response(404)


def make_case(oracle: dict[str, Any]) -> EvalCase:
    return EvalCase.model_validate(
        {
            "id": "oracle-case",
            "question": "question",
            "oracle": oracle,
            "expect": {},
        }
    )


async def snapshot(oracle: dict[str, Any]):
    async with LiveOracle("http://api", transport=httpx.MockTransport(handler)) as client:
        return await client.snapshot(make_case(oracle))


async def test_portfolio_counts_come_from_the_rest_endpoints() -> None:
    result = await snapshot({"kind": "portfolio"})

    assert result.property_count == 2
    assert result.meter_count == 4


async def test_anomalies_can_be_filtered_by_serial() -> None:
    result = await snapshot({"kind": "anomalies", "serial": "E-1001"})

    assert len(result.anomalies) == 1
    assert result.anomalies[0].serial_number == "E-1001"
    assert result.anomalies[0].property_name == "Northgate Court"
    assert result.anomalies[0].change_percent == pytest.approx(30.9)


async def test_all_anomalies_are_returned_without_a_serial() -> None:
    result = await snapshot({"kind": "anomalies"})

    assert [anomaly.serial_number for anomaly in result.anomalies] == ["E-1001", "W-3002"]


async def test_a_meter_reading_is_resolved_from_the_serial() -> None:
    result = await snapshot({"kind": "meter_reading", "serial": "E-1003"})

    assert result.latest_value == pytest.approx(1880.0)


async def test_property_meters_are_resolved_by_name() -> None:
    result = await snapshot({"kind": "property_meters", "property": "Elm House"})

    assert result.meter_serials == ["E-1003", "G-2003"]


async def test_none_needs_no_request() -> None:
    def forbidden(request: httpx.Request) -> httpx.Response:
        raise AssertionError("no request expected for oracle.kind=none")

    async with LiveOracle("http://api", transport=httpx.MockTransport(forbidden)) as client:
        result = await client.snapshot(make_case({"kind": "none"}))

    assert result.property_count is None
    assert result.anomalies == []


async def test_an_unknown_meter_is_an_oracle_error() -> None:
    with pytest.raises(LiveOracleError, match="Z-9999"):
        await snapshot({"kind": "meter_reading", "serial": "Z-9999"})
